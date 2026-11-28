using System.Security.Claims;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Abstractions;

/// <summary>Information about the HTTP/SignalR request that is not part of the payload.</summary>
public sealed record RequestContext(string? IpAddress, string? UserAgent, string? CorrelationId)
{
    public static readonly RequestContext Empty = new(null, null, null);
}

public interface ICurrentUser
{
    Guid? UserId { get; }
    Guid? SessionId { get; }
    bool IsAuthenticated { get; }
    bool IsInRole(string role);
    RequestContext Request { get; }
    /// <summary>Returns the authenticated user id from validated claims or throws 401.</summary>
    Guid RequireUserId();
}

public sealed record IssuedTokens(string AccessToken, DateTime AccessTokenExpiresAt, string RefreshToken, DateTime RefreshTokenExpiresAt);

public interface ITokenService
{
    (string Token, DateTime ExpiresAt) CreateAccessToken(Users user, IEnumerable<string> roles, Guid sessionId, bool mfaAuthenticated);
    /// <summary>Returns a high-entropy opaque token and its storage hash.</summary>
    (string Token, string Hash) CreateRefreshToken();
    string HashToken(string token);
}

public interface ISessionValidator
{
    Task<bool> IsSessionActiveAsync(Guid sessionId, CancellationToken ct = default);
    void Invalidate(Guid sessionId);
}

public interface IEmailSender
{
    bool IsConfigured { get; }
    Task SendAsync(string toAddress, string subject, string htmlBody, string textBody, CancellationToken ct = default);
}

public sealed record ExternalIdentity(string Provider, string Subject, string? Email, bool EmailVerified, string? GivenName, string? FamilyName);

public interface IExternalIdentityValidator
{
    /// <summary>Validates a Google or Apple ID token (signature, issuer, audience, lifetime, optional nonce).</summary>
    Task<ExternalIdentity> ValidateAsync(string provider, string idToken, string? nonce, CancellationToken ct = default);
}

public interface IAuditLogger
{
    /// <summary>Adds an audit row to the current unit of work (saved with the caller's SaveChanges).</summary>
    void Add(Guid? actorUserId, string action, string? entityType = null, string? entityId = null, object? details = null);
    /// <summary>Writes an audit row immediately.</summary>
    Task WriteAsync(Guid? actorUserId, string action, string? entityType = null, string? entityId = null, object? details = null, CancellationToken ct = default);
}

public static class ClaimTypesEx
{
    public const string SessionId = "sid";
    public const string AuthMethod = "amr";
    public const string MfaMethod = "mfa";
    public const string UserId = "sub";
    public const string Role = "role";
}

public interface ISmsSender
{
    bool IsConfigured { get; }
    Task SendAsync(string toE164, string text, CancellationToken ct = default);
}

/// <summary>Persistent background jobs (Hangfire). Jobs must be idempotent; failures are retried automatically.</summary>
public interface IJobScheduler
{
    string Enqueue<T>(System.Linq.Expressions.Expression<Func<T, Task>> job) where T : notnull;
}
