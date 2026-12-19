using System.Security.Claims;
using Service.Exceptions;

namespace Service.Authorization;

public static class ApplicationRoles
{
    public const string ClaimType = "role";
    public const string KeycloakClaim = "vms_roles";
    public const string Analyst = "analyst";
    public const string Developer = "developer";
    public const string Pm = "pm";
    public const string Auditor = "auditor";
    public const string Pending = "pending";

    /// <summary>Roles a finding may be assigned to (owners who can work on it). Auditors are read-only.</summary>
    public static readonly string[] Assignable = [Analyst, Developer, Pm];

    public static bool IsRecognized(string role) =>
        role is Analyst or Developer or Pm or Auditor;

    public static string GetRole(ClaimsPrincipal principal)
    {
        var roles = principal.FindAll(ClaimType).Select(claim => claim.Value)
            .Where(IsRecognized).Distinct(StringComparer.Ordinal).ToArray();
        return roles.Length switch
        {
            0 => Pending,
            1 => roles[0],
            _ => throw new InvalidRoleAssignmentException()
        };
    }
}
