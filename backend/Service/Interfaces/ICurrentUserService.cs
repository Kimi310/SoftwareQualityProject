using System.Security.Claims;
using Service.Dto;

namespace Service.Interfaces;

public interface ICurrentUserService
{
    AuthenticatedUser GetCurrentUser(ClaimsPrincipal principal);
}
