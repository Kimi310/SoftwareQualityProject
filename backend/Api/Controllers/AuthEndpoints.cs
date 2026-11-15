using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Service.Exceptions;
using Service.Interfaces;

namespace Api.Authentication;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/auth").WithTags("Authentication");

        auth.MapGet("/login", (IOptions<OidcSettings> settings) =>
            Results.Challenge(new AuthenticationProperties
            {
                RedirectUri = settings.Value.FrontendUrl
            }, [OpenIdConnectDefaults.AuthenticationScheme]))
            .AllowAnonymous()
            .WithName("Login")
            .Produces(StatusCodes.Status302Found);

        auth.MapGet("/me", (HttpContext context, ICurrentUserService currentUserService,
            ILoggerFactory loggerFactory) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            try
            {
                var user = currentUserService.GetCurrentUser(context.User);
                return Results.Ok(new CurrentUserResponse(
                    user.Issuer, user.Subject, user.Username, user.Name, user.Email));
            }
            catch (InvalidSessionException)
            {
                loggerFactory.CreateLogger("Authentication").LogWarning("Session is missing OIDC identity claims.");
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized,
                    title: "Invalid session. Please sign in again.");
            }
        })
            .RequireAuthorization()
            .WithName("GetCurrentUser")
            .Produces<CurrentUserResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        auth.MapGet("/csrf", (HttpContext context, IAntiforgery antiforgery) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var token = antiforgery.GetAndStoreTokens(context).RequestToken
                        ?? throw new InvalidOperationException("Failed to generate an antiforgery token.");
            return new CsrfTokenResponse(token);
        })
            .RequireAuthorization()
            .WithName("GetCsrfToken")
            .Produces<CsrfTokenResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        auth.MapPost("/logout", async (HttpContext context, IAntiforgery antiforgery,
            IOptions<OidcSettings> settings, ILoggerFactory loggerFactory) =>
        {
            try
            {
                await antiforgery.ValidateRequestAsync(context);
            }
            catch (AntiforgeryValidationException exception)
            {
                loggerFactory.CreateLogger("Authentication")
                    .LogWarning(exception, "Logout rejected because CSRF validation failed.");
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                    title: "Invalid CSRF token.");
            }

            return Results.SignOut(new AuthenticationProperties
            {
                RedirectUri = settings.Value.FrontendUrl
            }, [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]);
        })
            .RequireAuthorization()
            .WithName("Logout")
            .Produces(StatusCodes.Status302Found)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized);
    }
}

public sealed record CurrentUserResponse(
    [property: Required] string Issuer,
    [property: Required] string Subject,
    string? Username,
    string? Name,
    string? Email);

public sealed record CsrfTokenResponse([property: Required] string RequestToken);
