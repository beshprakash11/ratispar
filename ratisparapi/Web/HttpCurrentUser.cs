using ratisparapi.Application.Abstractions;
using ratisparapi.Core.Exceptions;

namespace ratisparapi.Web;

/// <summary>Reads identity exclusively from validated JWT claims; client-supplied user ids are never trusted.</summary>
public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private HttpContext? Http => accessor.HttpContext;

    public Guid? UserId => Guid.TryParse(Http?.User.FindFirst(ClaimTypesEx.UserId)?.Value, out var id) ? id : null;
    public Guid? SessionId => Guid.TryParse(Http?.User.FindFirst(ClaimTypesEx.SessionId)?.Value, out var id) ? id : null;
    public bool IsAuthenticated => Http?.User.Identity?.IsAuthenticated == true;
    public bool IsInRole(string role) => Http?.User.IsInRole(role) == true;

    public RequestContext Request => Http is null
        ? RequestContext.Empty
        : new RequestContext(Http.Connection.RemoteIpAddress?.ToString(), Http.Request.Headers.UserAgent.ToString(),
            Http.Items[CorrelationIdMiddleware.ItemKey] as string ?? Http.TraceIdentifier);

    public Guid RequireUserId() => UserId ?? throw new UnauthorizedException();
}
