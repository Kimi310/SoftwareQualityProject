namespace Service.Dto;

public sealed record FindingSummary(
    int Id, string Title, string AffectedAsset, string Severity, DateOnly DiscoveryDate, string Status, string Source,
    int? AssignedToUserId, DateTime? DueAt, bool IsOverdue);
