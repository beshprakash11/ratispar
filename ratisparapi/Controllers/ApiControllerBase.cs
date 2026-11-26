using Microsoft.AspNetCore.Mvc;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;

namespace ratisparapi.Controllers;

/// <summary>All REST endpoints are versioned under /api/v1.</summary>
[ApiController]
[Produces("application/json")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
public abstract class ApiControllerBase : ControllerBase
{
    public const string RoutePrefix = "api/v1";

    private ICurrentUser? _currentUser;
    protected ICurrentUser CurrentUser => _currentUser ??= HttpContext.RequestServices.GetRequiredService<ICurrentUser>();
    protected Guid UserId => CurrentUser.RequireUserId();

    protected OkObjectResult OkResponse<T>(T data, string message = "Operation completed successfully") => Ok(ApiResponse.Ok(data, message));
    protected OkObjectResult OkMessage(string message = "Operation completed successfully") => Ok(ApiResponse.Ok(message));
}
