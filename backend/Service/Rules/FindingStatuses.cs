namespace Service.Rules;

/// <summary>
/// The only status values a finding may hold (spec: New, Triaged, In Progress, Remediated, Accepted Risk).
/// The database enforces the same list with the findings_status_check constraint, and the frontend
/// (DashboardPage.tsx) relies on these exact spellings, so change all three together.
/// </summary>
public static class FindingStatuses
{
    public const string New = "new";
    public const string Triaged = "triaged";
    public const string InProgress = "in progress";
    public const string Remediated = "remediated";
    public const string AcceptedRisk = "accepted risk";

    public static readonly string[] All = [New, Triaged, InProgress, Remediated, AcceptedRisk];

    /// <summary>Closed findings are never open and never overdue.</summary>
    public static readonly string[] Closed = [Remediated, AcceptedRisk];

    public static bool IsValid(string status) => All.Contains(status, StringComparer.Ordinal);

    public static bool IsClosed(string status) => Closed.Contains(status, StringComparer.Ordinal);
}
