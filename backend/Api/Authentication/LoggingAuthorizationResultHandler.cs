using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace Api.Authentication;

/// <summary>
/// Logs every request refused by an authorization policy, then lets the default handler answer it (ASVS 7.2.2).
/// Probing for endpoints a role may not use, such as the audit trail, then shows up in monitoring.
/// </summary>
public sealed class LoggingAuthorizationResultHandler(ILogger<LoggingAuthorizationResultHandler> logger)
    : IAuthorizationMiddlewareResultHandler
{
    public static readonly EventId DeniedEvent = new(4030, "AuthorizationDenied");

    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public Task HandleAsync(
        RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Forbidden)
        {
            // Only the pseudonymous OIDC subject, the role and the path: no query string, cookies or tokens.
            logger.LogWarning(DeniedEvent,
                "Access denied to {Method} {Path} for subject {Subject} with role {Role}.",
                context.Request.Method, context.Request.Path.Value,
                context.User.FindFirst("sub")?.Value, context.User.FindFirst("role")?.Value);
        }

        return _default.HandleAsync(next, context, policy, authorizeResult);
    }
}
