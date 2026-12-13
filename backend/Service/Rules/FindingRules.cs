namespace Service.Rules;

/// <summary>Where an open finding stands against its due date (its SLA target).</summary>
public enum SlaState
{
    /// <summary>Remediated or accepted risk: finished work is never overdue, whatever its due date.</summary>
    Closed,
    /// <summary>Open with no due date: there is no SLA target to meet or miss.</summary>
    NoDueDate,
    /// <summary>Open and the due date has passed.</summary>
    Overdue,
    /// <summary>Open and the due date has not passed yet.</summary>
    OnTrack
}

public static class FindingRules
{
    /// <summary>
    /// The one SLA rule. The findings list, a finding's detail and the dashboard all use it (and
    /// FindingRepository's SQL filter mirrors it), so they always agree on what is overdue.
    /// </summary>
    public static SlaState GetSlaState(DateTime? dueAt, string status, DateTime nowUtc) =>
        FindingStatuses.IsClosed(status) ? SlaState.Closed
        : dueAt is not { } due ? SlaState.NoDueDate
        : due < nowUtc ? SlaState.Overdue
        : SlaState.OnTrack;

    public static bool IsOverdue(DateTime? dueAt, string status, DateTime nowUtc) =>
        GetSlaState(dueAt, status, nowUtc) == SlaState.Overdue;

    /// <summary>
    /// The share of open findings with a due date that are on track, rounded down so it never reads 100% while
    /// something is overdue. Null when no open finding has a due date: there is nothing to measure.
    /// </summary>
    public static int? CompliancePercent(int onTrack, int overdue) =>
        onTrack + overdue == 0 ? null : (int)(100L * onTrack / (onTrack + overdue));

    /// <summary>A new due date must lie in the future and not before the day the finding was discovered.</summary>
    public static bool IsValidDueDate(DateTime dueAtUtc, DateOnly discoveryDate, DateTime nowUtc) =>
        dueAtUtc > nowUtc && dueAtUtc >= discoveryDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
}
