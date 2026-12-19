namespace Service.Dto;

/// <summary>
/// The dashboard's figures, all computed against the same moment. Every count comes from the same set of findings,
/// so ByStatus and the three SLA counts each sum to TotalOpen, while AllByStatus sums to Total.
/// </summary>
/// <param name="BySeverity">Open findings per severity.</param>
/// <param name="ByStatus">Open findings per status.</param>
/// <param name="AllByStatus">All findings per status, closed ones included.</param>
/// <param name="OverdueBySeverity">Overdue findings per severity.</param>
/// <param name="MostOverdue">Up to five overdue findings, the longest overdue first.</param>
public sealed record FindingSummaryStats(
    IReadOnlyDictionary<string, int> BySeverity,
    IReadOnlyDictionary<string, int> ByStatus,
    IReadOnlyDictionary<string, int> AllByStatus,
    int Total,
    int TotalOpen,
    SlaSummary Sla,
    IReadOnlyDictionary<string, int> OverdueBySeverity,
    IReadOnlyList<OverdueFinding> MostOverdue)
{
    public int OverdueCount => Sla.Overdue;

    public static readonly FindingSummaryStats Empty = new(
        new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>(), 0, 0, SlaSummary.Empty,
        new Dictionary<string, int>(), []);
}

/// <summary>Open findings against their due dates. Closed findings are not counted.</summary>
/// <param name="CompliancePercent">OnTrack out of OnTrack + Overdue, rounded down; null when neither has any.</param>
public sealed record SlaSummary(int OnTrack, int Overdue, int NoDueDate, int? CompliancePercent)
{
    public static readonly SlaSummary Empty = new(0, 0, 0, null);
}

public sealed record OverdueFinding(int Id, string Title, string Severity, DateTime DueAt, string? AssignedToName);
