using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Options;
using ratisparapi.Core.Constants;
using ratisparapi.Infrastructure.Identity;

namespace ratisparapi.Web;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApiAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((o, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                o.MapInboundClaims = false;
                o.RequireHttpsMetadata = true;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = TokenService.CreateSigningKey(jwt.SigningKey),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    ClockSkew = TimeSpan.FromSeconds(jwt.ClockSkewSeconds),
                    NameClaimType = ClaimTypesEx.UserId,
                    RoleClaimType = ClaimTypesEx.Role
                };
                o.Events = new JwtBearerEvents
                {
                    // Browsers cannot set headers on WebSocket requests, so SignalR sends the token as a query parameter.
                    OnMessageReceived = ctx =>
                    {
                        var token = ctx.Request.Query["access_token"].ToString();
                        if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                            ctx.Token = token;
                        return Task.CompletedTask;
                    },
                    OnTokenValidated = async ctx =>
                    {
                        var sid = ctx.Principal?.FindFirst(ClaimTypesEx.SessionId)?.Value;
                        var validator = ctx.HttpContext.RequestServices.GetRequiredService<ISessionValidator>();
                        if (!Guid.TryParse(sid, out var sessionId) || !await validator.IsSessionActiveAsync(sessionId, ctx.HttpContext.RequestAborted))
                            ctx.Fail("The session has been revoked.");
                    }
                };
            });

        var requireStaffMfa = configuration.GetValue($"{AuthOptions.Section}:{nameof(AuthOptions.RequireStaffMfa)}", true);
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(Policies.Staff, p =>
            {
                p.RequireAuthenticatedUser().RequireRole(RoleNames.Staff);
                if (requireStaffMfa) p.RequireClaim(ClaimTypesEx.AuthMethod, ClaimTypesEx.MfaMethod);
            })
            .AddPolicy(Policies.Admin, p =>
            {
                p.RequireAuthenticatedUser().RequireRole(RoleNames.Admin, RoleNames.SuperAdmin);
                if (requireStaffMfa) p.RequireClaim(ClaimTypesEx.AuthMethod, ClaimTypesEx.MfaMethod);
            })
            .AddPolicy(Policies.SuperAdmin, p =>
            {
                p.RequireAuthenticatedUser().RequireRole(RoleNames.SuperAdmin);
                if (requireStaffMfa) p.RequireClaim(ClaimTypesEx.AuthMethod, ClaimTypesEx.MfaMethod);
            });
        return services;
    }

    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var o = configuration.GetSection(RateLimitingOptions.Section).Get<RateLimitingOptions>() ?? new RateLimitingOptions();
        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.OnRejected = async (ctx, ct) =>
            {
                if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    ctx.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();
                var pds = ctx.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
                var problem = new ProblemDetails { Status = 429, Title = "Too Many Requests", Detail = "Too many requests. Slow down and try again later." };
                problem.Extensions["code"] = ErrorCodes.RateLimited;
                await pds.WriteAsync(new ProblemDetailsContext { HttpContext = ctx.HttpContext, ProblemDetails = problem });
            };

            if (!o.Enabled) return;

            limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                RateLimitPartition.GetTokenBucketLimiter(PartitionKey(http), _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = o.GlobalPerMinute,
                    TokensPerPeriod = o.GlobalPerMinute,
                    ReplenishmentPeriod = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));

            limiter.AddPolicy(RateLimitPolicies.Auth, http => RateLimitPartition.GetFixedWindowLimiter(
                "ip:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = o.AuthPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            limiter.AddPolicy(RateLimitPolicies.Messages, http => SlidingPerUser(http, o.MessagesPerMinute, TimeSpan.FromMinutes(1)));
            limiter.AddPolicy(RateLimitPolicies.Likes, http => SlidingPerUser(http, o.LikesPerMinute, TimeSpan.FromMinutes(1)));
            limiter.AddPolicy(RateLimitPolicies.Uploads, http => SlidingPerUser(http, o.UploadsPerHour, TimeSpan.FromHours(1)));
            limiter.AddPolicy(RateLimitPolicies.Reports, http => SlidingPerUser(http, o.ReportsPerHour, TimeSpan.FromHours(1)));
        });
        return services;
    }

    private static RateLimitPartition<string> SlidingPerUser(HttpContext http, int limit, TimeSpan window) =>
        RateLimitPartition.GetSlidingWindowLimiter(PartitionKey(http), _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = limit, Window = window, SegmentsPerWindow = 6, QueueLimit = 0
        });

    private static string PartitionKey(HttpContext http)
    {
        var userId = http.User.FindFirstValue(ClaimTypesEx.UserId);
        return userId is not null ? "user:" + userId : "ip:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown");
    }

    public static IServiceCollection AddApiControllers(this IServiceCollection services)
    {
        services.AddControllers(o => o.Filters.Add<ValidationFilter>())
            .AddJsonOptions(o =>
            {
                o.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
                o.JsonSerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never;
            })
            .ConfigureApiBehaviorOptions(o =>
            {
                o.InvalidModelStateResponseFactory = ctx =>
                {
                    var problem = new ValidationProblemDetails(ctx.ModelState) { Status = 400, Title = "Validation failed" };
                    problem.Extensions["code"] = ErrorCodes.ValidationFailed;
                    problem.Extensions["traceId"] = ctx.HttpContext.TraceIdentifier;
                    return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
                };
            });
        services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
        {
            ctx.ProblemDetails.Type ??= "about:blank";
            ctx.ProblemDetails.Extensions["traceId"] = ctx.HttpContext.Items[CorrelationIdMiddleware.ItemKey] as string ?? ctx.HttpContext.TraceIdentifier;
            if (!ctx.ProblemDetails.Extensions.ContainsKey("code"))
                ctx.ProblemDetails.Extensions["code"] = ctx.ProblemDetails.Status switch
                {
                    401 => ErrorCodes.Unauthorized, 403 => ErrorCodes.AccessDenied, 404 => ErrorCodes.NotFound,
                    429 => ErrorCodes.RateLimited, _ => ErrorCodes.InternalError
                };
        });
        services.AddExceptionHandler<GlobalExceptionHandler>();
        return services;
    }
}
