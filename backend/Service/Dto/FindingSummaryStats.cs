namespace Service.Dto;

public sealed record FindingSummaryStats(
    IReadOnlyDictionary<string, int> BySeverity,
    IReadOnlyDictionary<string, int> ByStatus,
    int OverdueCount,
    int TotalOpen
);