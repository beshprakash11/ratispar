using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Exceptions;

namespace ratisparapi.Web;

/// <summary>Maps exceptions to RFC 9457 Problem Details. Internal details never reach clients outside Development.</summary>
public sealed class GlobalExceptionHandler(IProblemDetailsService problemDetails, IHostEnvironment env, ILogger<GlobalExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            httpContext.Response.StatusCode = 499;
            return true;
        }

        ProblemDetails problem;
        switch (exception)
        {
            case RequestValidationException v:
                problem = new ValidationProblemDetails(v.Errors.ToDictionary(k => k.Key, k => k.Value))
                {
                    Status = 400, Title = "Validation failed", Detail = v.Message
                };
                problem.Extensions["code"] = v.Code;
                break;
            case AppException app:
                problem = new ProblemDetails { Status = app.StatusCode, Title = TitleFor(app.StatusCode), Detail = app.Message };
                problem.Extensions["code"] = app.Code;
                break;
            case DbUpdateConcurrencyException:
                problem = new ProblemDetails { Status = 409, Title = "Conflict", Detail = "The resource was modified by another request. Reload and try again." };
                problem.Extensions["code"] = ErrorCodes.Conflict;
                break;
            case BadHttpRequestException bad:
                problem = new ProblemDetails { Status = bad.StatusCode, Title = TitleFor(bad.StatusCode), Detail = "The request could not be processed." };
                problem.Extensions["code"] = bad.StatusCode == 413 ? ErrorCodes.MediaTooLarge : ErrorCodes.ValidationFailed;
                break;
            case JsonException:
                problem = new ProblemDetails { Status = 400, Title = "Bad Request", Detail = "The request body is not valid JSON." };
                problem.Extensions["code"] = ErrorCodes.ValidationFailed;
                break;
            default:
                logger.LogError(exception, "Unhandled exception for {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
                problem = new ProblemDetails
                {
                    Status = 500, Title = "Internal Server Error",
                    Detail = env.IsDevelopment() ? exception.ToString() : "An unexpected error occurred."
                };
                problem.Extensions["code"] = ErrorCodes.InternalError;
                break;
        }

        if (problem.Status is >= 400 and < 500 && exception is AppException { StatusCode: 401 or 403 })
            logger.LogInformation("Access denied ({Code}) for {Path}", ((AppException)exception).Code, httpContext.Request.Path);

        httpContext.Response.StatusCode = problem.Status ?? 500;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem, Exception = exception });
    }

    public static string TitleFor(int status) => status switch
    {
        400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found", 409 => "Conflict",
        413 => "Payload Too Large", 415 => "Unsupported Media Type", 422 => "Unprocessable Content",
        429 => "Too Many Requests", 503 => "Service Unavailable", _ => "Error"
    };
}
