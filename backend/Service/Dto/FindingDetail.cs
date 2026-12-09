namespace Service.Dto;

/// <summary>Full view of one finding. Version is the concurrency token a client sends back when it edits.</summary>
public sealed record FindingDetail(
    int Id, string Title, string Description, string AffectedAsset, string Severity, DateOnly DiscoveryDate,
    string Status, string Source, int? AssignedToUserId, string? AssignedToName, DateTime? DueAt, bool IsOverdue,
    DateTime? CreatedAt, DateTime? UpdatedAt, uint Version);
