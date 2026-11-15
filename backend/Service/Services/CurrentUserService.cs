using System.Security.Claims;
using Service.Dto;
using Service.Exceptions;
using Service.Interfaces;

namespace Service.Services;

public sealed class CurrentUserService : ICurrentUserService
{
    public AuthenticatedUser GetCurrentUser(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        var subject = principal.FindFirst("sub")?.Value;
        var issuer = principal.FindFirst("iss")?.Value;
        if (principal.Identity?.IsAuthenticated != true
            || string.IsNullOrEmpty(subject) || string.IsNullOrEmpty(issuer))
        {
            throw new InvalidSessionException();
        }

        return new AuthenticatedUser(
            issuer, subject, principal.FindFirst("preferred_username")?.Value,
            principal.FindFirst("name")?.Value, principal.FindFirst("email")?.Value);
    }
}
