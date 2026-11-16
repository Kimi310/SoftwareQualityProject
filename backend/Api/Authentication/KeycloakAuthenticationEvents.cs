using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Service.Authorization;
using Service.Exceptions;
using Service.Interfaces;

namespace Api.Authentication;

public sealed class KeycloakAuthenticationEvents(
    ICurrentUserService currentUserService,
    ILogger<KeycloakAuthenticationEvents> logger) : OpenIdConnectEvents
{
    public override async Task TicketReceived(TicketReceivedContext context)
    {
        var principal = context.Principal ?? throw new InvalidSessionException();
        MapApplicationRoles(principal);

        try
        {
            await currentUserService.GetCurrentUserAsync(principal, context.HttpContext.RequestAborted);
        }
        catch (InvalidRoleAssignmentException exception)
        {
            logger.LogWarning(exception, "Conflicting application roles denied sign-in.");
            context.HandleResponse();
            await Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                title: exception.Message).ExecuteAsync(context.HttpContext);
            return;
        }
        catch (InactiveUserException)
        {
            logger.LogWarning("Inactive application account denied sign-in.");
            context.HandleResponse();
            await Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                title: "Your application account is inactive.").ExecuteAsync(context.HttpContext);
            return;
        }

        // This app only needs the ID token for Keycloak's logout hint, not API/refresh tokens.
        if (context.Properties is { } properties)
        {
            properties.StoreTokens(properties.GetTokens().Where(token => token.Name == "id_token").ToArray());
        }
    }

    public override Task RemoteFailure(RemoteFailureContext context)
    {
        logger.LogWarning(context.Failure, "OIDC sign-in failed.");
        context.HandleResponse();
        return Results.Problem(statusCode: StatusCodes.Status400BadRequest,
            title: "Sign-in failed. Please start the login process again.").ExecuteAsync(context.HttpContext);
    }

    public override Task AccessDenied(AccessDeniedContext context)
    {
        logger.LogWarning("OIDC sign-in was denied.");
        context.HandleResponse();
        return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
            title: "Sign-in was denied.").ExecuteAsync(context.HttpContext);
    }

    private static void MapApplicationRoles(ClaimsPrincipal principal)
    {
        foreach (var identity in principal.Identities)
        {
            foreach (var claim in identity.FindAll(ApplicationRoles.ClaimType).ToArray())
                identity.RemoveClaim(claim);

            var roles = identity.FindAll(ApplicationRoles.KeycloakClaim)
                .Select(claim => claim.Value)
                .Where(ApplicationRoles.IsRecognized)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            foreach (var role in roles)
                identity.AddClaim(new Claim(ApplicationRoles.ClaimType, role));
        }
    }
}
