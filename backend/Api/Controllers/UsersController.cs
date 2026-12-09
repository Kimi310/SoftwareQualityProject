using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Service.Authorization;
using Service.Dto;
using Service.Interfaces;

namespace Api.Controllers;

[ApiController]
[Route("users")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class UsersController(IUserRepository users, ICurrentUserService currentUserService) : ControllerBase
{
    /// <summary>Active analysts, developers and PMs: the people a finding can be assigned to.</summary>
    [HttpGet("assignable", Name = "ListAssignableUsers")]
    [Authorize(Policy = ApplicationPolicies.AssignFinding)]
    [ProducesResponseType<IReadOnlyList<AssignableUser>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<AssignableUser>>> ListAssignable(CancellationToken cancellationToken)
    {
        await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        return Ok(await users.ListAssignableAsync(cancellationToken));
    }
}
