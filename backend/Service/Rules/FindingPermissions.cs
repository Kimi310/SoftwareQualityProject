using Service.Authorization;

namespace Service.Rules;

/// <summary>
/// Who may change an existing finding. The route policy (UpdateFinding) lets analysts, developers and PMs in; these
/// rules then decide per finding, inside the transaction that makes the change (OWASP A01, ASVS 4.2.1).
/// The frontend mirrors them only to hide controls; the server is the one that decides.
/// </summary>
public static class FindingPermissions
{
    /// <summary>
    /// Analysts and PMs may change any finding. Developers only the ones assigned to them (least privilege).
    /// Auditors, pending users and anyone else may change nothing.
    /// </summary>
    public static bool CanChange(string? role, int? userId, int? assignedToUserId) => role switch
    {
        ApplicationRoles.Analyst or ApplicationRoles.Pm => true,
        ApplicationRoles.Developer => userId is not null && userId == assignedToUserId,
        _ => false
    };

    /// <summary>Accepting a risk closes a finding without fixing it: a management decision, so PMs only.</summary>
    public static bool CanSetStatus(string? role, string status) =>
        status != FindingStatuses.AcceptedRisk || role == ApplicationRoles.Pm;
}
