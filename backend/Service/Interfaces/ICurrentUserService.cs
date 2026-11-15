using System.Security.Claims;
using Service.Dto;

namespace Service.Interfaces;

public interface ICurrentUserService
{
    Task<AuthenticatedUser> GetCurrentUserAsync(ClaimsPrincipal principal, CancellationToken cancellationToken);
}
