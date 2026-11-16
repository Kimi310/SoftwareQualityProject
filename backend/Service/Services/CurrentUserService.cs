using System.Security.Claims;
using Service.Dto;
using Service.Exceptions;
using Service.Interfaces;
using Service.Authorization;

namespace Service.Services;

public sealed class CurrentUserService(IUserRepository users) : ICurrentUserService
{
    public async Task<AuthenticatedUser> GetCurrentUserAsync(
        ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);

        var subject = principal.FindFirst("sub")?.Value;
        var issuer = principal.FindFirst("iss")?.Value;
        if (principal.Identity?.IsAuthenticated != true
            || string.IsNullOrEmpty(subject) || string.IsNullOrEmpty(issuer))
        {
            throw new InvalidSessionException();
        }

        var username = principal.FindFirst("preferred_username")?.Value;
        var name = principal.FindFirst("name")?.Value;
        var displayName = !string.IsNullOrWhiteSpace(name) ? name
            : !string.IsNullOrWhiteSpace(username) ? username : subject;
        var role = ApplicationRoles.GetRole(principal);
        var user = await users.GetOrCreateAsync(issuer, subject, displayName, role, cancellationToken);
        if (!user.IsActive)
        {
            throw new InactiveUserException();
        }

        return new AuthenticatedUser(
            issuer, subject, principal.FindFirst("preferred_username")?.Value,
            name, principal.FindFirst("email")?.Value, user.Id, user.DisplayName, user.Role);
    }
}
