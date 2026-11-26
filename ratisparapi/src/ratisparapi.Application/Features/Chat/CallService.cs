using System.Security.Cryptography;
using System.Text;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.NotificationCenter;
using ratisparapi.Application.Options;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Chat;

public sealed record StartCallDto(Guid ConversationId, CallType Type);
public sealed record IceServerDto(IReadOnlyList<string> Urls, string? Username, string? Credential);
public sealed record CallTokenDto(Guid CallId, IReadOnlyList<IceServerDto> IceServers, DateTime ExpiresAt);
public sealed record CallDto(Guid Id, Guid ConversationId, Guid CallerId, Guid CalleeId, CallType Type, CallStatus Status, DateTime CreatedAt,
    DateTime? AnsweredAt, DateTime? EndedAt, int? DurationSeconds, string? EndReason);
public sealed record StartCallResultDto(CallDto Call, CallTokenDto Connection);
public sealed record CallSignalDto(Guid CallId, Guid FromUserId, string Type, string Payload);
public sealed record CallHistoryQuery(string? Cursor, int? Limit);

public sealed class StartCallValidator : AbstractValidator<StartCallDto>
{
    public StartCallValidator()
    {
        RuleFor(x => x.ConversationId).NotEmpty();
        RuleFor(x => x.Type).IsInEnum();
    }
}

public interface ICallService
{
    Task<StartCallResultDto> StartAsync(Guid userId, StartCallDto dto, CancellationToken ct);
    Task<CallDto> AcceptAsync(Guid userId, Guid callId, CancellationToken ct);
    Task<CallDto> DeclineAsync(Guid userId, Guid callId, CancellationToken ct);
    Task<CallDto> CancelAsync(Guid userId, Guid callId, CancellationToken ct);
    Task<CallDto> EndAsync(Guid userId, Guid callId, CancellationToken ct);
    Task<CallDto> GetAsync(Guid userId, Guid callId, CancellationToken ct);
    Task<CursorPage<CallDto>> HistoryAsync(Guid userId, CallHistoryQuery query, CancellationToken ct);
    Task<CallTokenDto> GetConnectionAsync(Guid userId, Guid callId, CancellationToken ct);
    /// <summary>Relays WebRTC signalling (offer/answer/ICE) to the other participant. Media never flows through the server.</summary>
    Task RelaySignalAsync(Guid userId, Guid callId, string type, string payload, CancellationToken ct);
    /// <summary>Marks unanswered calls as missed and closes calls exceeding the maximum duration.</summary>
    Task<int> ExpireAsync(CancellationToken ct);
}

/// <summary>
/// Live audio/video calls between matched users using WebRTC. The API handles authorisation, call state and signalling relay;
/// audio/video flows peer-to-peer or through the configured TURN server. Calls are never recorded.
/// </summary>
public sealed class CallService(
    IAppDbContext db,
    IConversationAccess access,
    IRealtimeNotifier realtime,
    INotificationService notifications,
    IUserSummaryReader summaries,
    TimeProvider clock,
    IOptions<WebRtcOptions> options) : ICallService
{
    private static readonly string[] SignalTypes = ["offer", "answer", "ice-candidate", "renegotiate", "hangup"];
    private readonly WebRtcOptions _o = options.Value;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<StartCallResultDto> StartAsync(Guid userId, StartCallDto dto, CancellationToken ct)
    {
        await EnsureEnabledAsync(ct);
        var info = await access.EnsureAsync(userId, dto.ConversationId, requireSendable: true, ct);
        var now = Now;

        var call = await db.ExecuteInTransactionAsync(async token =>
        {
            // Serialise call setup for both users so two simultaneous calls cannot both ring.
            var (a, b) = userId.CompareTo(info.OtherUserId) < 0 ? (userId, info.OtherUserId) : (info.OtherUserId, userId);
            await db.AcquireTransactionLockAsync($"call:{a:N}", token);
            await db.AcquireTransactionLockAsync($"call:{b:N}", token);

            var busy = await db.CallSessions.AnyAsync(c => (c.Status == CallStatus.Ringing || c.Status == CallStatus.Accepted) && c.ExpiresAt > now
                && (c.CallerId == info.OtherUserId || c.CalleeId == info.OtherUserId), token);
            var selfBusy = await db.CallSessions.AnyAsync(c => (c.Status == CallStatus.Ringing || c.Status == CallStatus.Accepted) && c.ExpiresAt > now
                && (c.CallerId == userId || c.CalleeId == userId), token);
            if (selfBusy) throw new ConflictException("You are already in a call.", ErrorCodes.Busy);

            var session = new CallSessions
            {
                ConversationId = dto.ConversationId, CallerId = userId, CalleeId = info.OtherUserId, Type = dto.Type, CreatedAt = now,
                Status = busy ? CallStatus.Busy : CallStatus.Ringing,
                EndedAt = busy ? now : null, EndReason = busy ? "busy" : null,
                ExpiresAt = busy ? now : now.AddSeconds(_o.RingTimeoutSeconds)
            };
            db.CallSessions.Add(session);
            await db.SaveChangesAsync(token);
            return session;
        }, cancellationToken: ct);

        if (call.Status == CallStatus.Busy)
            throw new ConflictException("This member is in another call.", ErrorCodes.Busy);

        var dtoOut = ToDto(call);
        var caller = (await summaries.GetAsync([userId], includePresence: false, ct))[userId];
        await realtime.SendToUserAsync(info.OtherUserId, RealtimeEvents.IncomingCall, new { call = dtoOut, caller }, ct);
        await notifications.NotifyAsync(new NotificationRequest(info.OtherUserId, NotificationType.IncomingCall,
            dto.Type == CallType.Video ? "Incoming video call" : "Incoming call", $"{caller.DisplayName} is calling you",
            new Dictionary<string, string> { ["callId"] = call.Id.ToString(), ["conversationId"] = dto.ConversationId.ToString(), ["callType"] = dto.Type.ToString() },
            ActorUserId: userId, ConversationId: dto.ConversationId, Persist: false), ct);

        return new StartCallResultDto(dtoOut, BuildConnection(call.Id, userId));
    }

    public async Task<CallDto> AcceptAsync(Guid userId, Guid callId, CancellationToken ct)
    {
        var call = await LoadAsync(userId, callId, ct);
        if (call.CalleeId != userId) throw new ForbiddenException("Only the person being called can accept.");
        await access.EnsureAsync(userId, call.ConversationId, requireSendable: true, ct);
        var now = Now;
        if (call.Status != CallStatus.Ringing || call.ExpiresAt <= now) throw new ConflictException("This call is no longer ringing.", ErrorCodes.CallUnavailable);
        call.Status = CallStatus.Accepted;
        call.AnsweredAt = now;
        call.ExpiresAt = now.AddMinutes(_o.MaxCallDurationMinutes);
        await SaveAsync(ct);
        var dto = ToDto(call);
        await realtime.SendToUsersAsync([call.CallerId, call.CalleeId], RealtimeEvents.CallAccepted, dto, ct); // callee's other devices stop ringing
        return dto;
    }

    public async Task<CallDto> DeclineAsync(Guid userId, Guid callId, CancellationToken ct)
    {
        var call = await LoadAsync(userId, callId, ct);
        if (call.CalleeId != userId) throw new ForbiddenException("Only the person being called can decline.");
        if (call.Status != CallStatus.Ringing) throw new ConflictException("This call is no longer ringing.", ErrorCodes.CallUnavailable);
        Finish(call, CallStatus.Declined, userId, "declined");
        await SaveAsync(ct);
        var dto = ToDto(call);
        await realtime.SendToUsersAsync([call.CallerId, call.CalleeId], RealtimeEvents.CallDeclined, dto, ct);
        return dto;
    }

    public async Task<CallDto> CancelAsync(Guid userId, Guid callId, CancellationToken ct)
    {
        var call = await LoadAsync(userId, callId, ct);
        if (call.CallerId != userId) throw new ForbiddenException("Only the caller can cancel.");
        if (call.Status != CallStatus.Ringing) throw new ConflictException("This call is no longer ringing.", ErrorCodes.CallUnavailable);
        Finish(call, CallStatus.Cancelled, userId, "cancelled");
        await SaveAsync(ct);
        var dto = ToDto(call);
        await realtime.SendToUsersAsync([call.CallerId, call.CalleeId], RealtimeEvents.CallCancelled, dto, ct);
        await NotifyMissedAsync(call, ct);
        return dto;
    }

    public async Task<CallDto> EndAsync(Guid userId, Guid callId, CancellationToken ct)
    {
        var call = await LoadAsync(userId, callId, ct);
        if (call.Status == CallStatus.Ringing)
            return call.CallerId == userId ? await CancelAsync(userId, callId, ct) : await DeclineAsync(userId, callId, ct);
        if (call.Status != CallStatus.Accepted) return ToDto(call); // already finished: idempotent
        Finish(call, CallStatus.Ended, userId, "ended");
        await SaveAsync(ct);
        var dto = ToDto(call);
        await realtime.SendToUsersAsync([call.CallerId, call.CalleeId], RealtimeEvents.CallEnded, dto, ct);
        return dto;
    }

    public async Task<CallDto> GetAsync(Guid userId, Guid callId, CancellationToken ct) => ToDto(await LoadAsync(userId, callId, ct, track: false));

    public async Task<CursorPage<CallDto>> HistoryAsync(Guid userId, CallHistoryQuery query, CancellationToken ct)
    {
        var limit = PageSize.Clamp(query.Limit);
        var cursor = TimeCursor.Decode(query.Cursor);
        var q = db.CallSessions.AsNoTracking().Where(c => c.CallerId == userId || c.CalleeId == userId);
        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(c => c.CreatedAt < ts || (c.CreatedAt == ts && !ties.Contains(c.Id)));
        }
        var rows = await q.OrderByDescending(c => c.CreatedAt).ThenBy(c => c.Id).Take(limit + 1).ToListAsync(ct);
        var hasMore = rows.Count > limit;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        return new CursorPage<CallDto>(rows.Select(ToDto).ToList(), TimeCursor.Next(rows, hasMore, r => r.CreatedAt, r => r.Id, cursor), hasMore);
    }

    public async Task<CallTokenDto> GetConnectionAsync(Guid userId, Guid callId, CancellationToken ct)
    {
        var call = await LoadAsync(userId, callId, ct, track: false);
        if (call.Status is not (CallStatus.Ringing or CallStatus.Accepted)) throw new ConflictException("This call has ended.", ErrorCodes.CallUnavailable);
        return BuildConnection(call.Id, userId);
    }

    public async Task RelaySignalAsync(Guid userId, Guid callId, string type, string payload, CancellationToken ct)
    {
        if (!SignalTypes.Contains(type)) throw new RequestValidationException("type", $"Signal type must be one of: {string.Join(", ", SignalTypes)}.");
        if (Encoding.UTF8.GetByteCount(payload) > _o.MaxSignalPayloadBytes)
            throw new PayloadTooLargeException("The signalling payload is too large.", ErrorCodes.ValidationFailed);
        var call = await LoadAsync(userId, callId, ct, track: false);
        if (call.Status is not (CallStatus.Ringing or CallStatus.Accepted)) throw new ConflictException("This call has ended.", ErrorCodes.CallUnavailable);
        await access.EnsureAsync(userId, call.ConversationId, requireSendable: true, ct);
        var other = call.CallerId == userId ? call.CalleeId : call.CallerId;
        await realtime.SendToUserAsync(other, RealtimeEvents.CallSignal, new CallSignalDto(callId, userId, type, payload), ct);
    }

    public async Task<int> ExpireAsync(CancellationToken ct)
    {
        var now = Now;
        var expired = await db.CallSessions
            .Where(c => (c.Status == CallStatus.Ringing || c.Status == CallStatus.Accepted) && c.ExpiresAt <= now)
            .Take(200).ToListAsync(ct);
        foreach (var call in expired)
        {
            if (call.Status == CallStatus.Ringing) Finish(call, CallStatus.Missed, null, "no_answer");
            else Finish(call, CallStatus.Ended, null, "max_duration");
        }
        if (expired.Count == 0) return 0;
        await db.SaveChangesAsync(ct);
        foreach (var call in expired)
        {
            var evt = call.Status == CallStatus.Missed ? RealtimeEvents.CallCancelled : RealtimeEvents.CallEnded;
            await realtime.SendToUsersAsync([call.CallerId, call.CalleeId], evt, ToDto(call), ct);
            if (call.Status == CallStatus.Missed) await NotifyMissedAsync(call, ct);
        }
        return expired.Count;
    }

    // ------------------------------------------------------------------ helpers

    private async Task EnsureEnabledAsync(CancellationToken ct)
    {
        var flag = await db.FeatureFlags.AsNoTracking().Where(f => f.Key == "calls.enabled").Select(f => (bool?)f.IsEnabled).FirstOrDefaultAsync(ct);
        if (!_o.Enabled || flag == false) throw new ForbiddenException("Calling is currently disabled.", ErrorCodes.FeatureDisabled);
    }

    private async Task<CallSessions> LoadAsync(Guid userId, Guid callId, CancellationToken ct, bool track = true)
    {
        var q = track ? db.CallSessions : db.CallSessions.AsNoTracking();
        return await q.FirstOrDefaultAsync(c => c.Id == callId && (c.CallerId == userId || c.CalleeId == userId), ct)
               ?? throw new NotFoundException("Call not found.");
    }

    private void Finish(CallSessions call, CallStatus status, Guid? by, string reason)
    {
        var now = Now;
        call.Status = status;
        call.EndedAt = now;
        call.EndedById = by;
        call.EndReason = reason;
        call.DurationSeconds = call.AnsweredAt is { } answered ? (int)Math.Max(0, (now - answered).TotalSeconds) : 0;
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("The call changed state. Refresh and try again.", ErrorCodes.CallUnavailable); }
    }

    private async Task NotifyMissedAsync(CallSessions call, CancellationToken ct)
    {
        var caller = await db.Users.AsNoTracking().Where(u => u.Id == call.CallerId).Select(u => u.DisplayName).FirstOrDefaultAsync(ct);
        await notifications.NotifyAsync(new NotificationRequest(call.CalleeId, NotificationType.MissedCall, "Missed call",
            $"You missed a {(call.Type == CallType.Video ? "video " : "")}call from {caller ?? "a match"}.",
            new Dictionary<string, string> { ["callId"] = call.Id.ToString(), ["conversationId"] = call.ConversationId.ToString() },
            ActorUserId: call.CallerId, DeduplicationKey: $"missed-call:{call.Id:N}", ConversationId: call.ConversationId), ct);
    }

    /// <summary>STUN servers plus TURN with short-lived credentials (coturn TURN REST API: username = expiry:userId, password = HMAC-SHA1).</summary>
    private CallTokenDto BuildConnection(Guid callId, Guid userId)
    {
        var expires = Now.AddSeconds(_o.TurnCredentialTtlSeconds);
        var servers = new List<IceServerDto>();
        if (_o.StunUrls.Length > 0) servers.Add(new IceServerDto(_o.StunUrls, null, null));
        if (_o.TurnUrls.Length > 0 && !string.IsNullOrWhiteSpace(_o.TurnSharedSecret))
        {
            var username = $"{new DateTimeOffset(expires).ToUnixTimeSeconds()}:{userId:N}";
            var credential = Convert.ToBase64String(HMACSHA1.HashData(Encoding.UTF8.GetBytes(_o.TurnSharedSecret), Encoding.UTF8.GetBytes(username)));
            servers.Add(new IceServerDto(_o.TurnUrls, username, credential));
        }
        return new CallTokenDto(callId, servers, expires);
    }

    private static CallDto ToDto(CallSessions c) => new(c.Id, c.ConversationId, c.CallerId, c.CalleeId, c.Type, c.Status, c.CreatedAt, c.AnsweredAt,
        c.EndedAt, c.DurationSeconds, c.EndReason);
}
