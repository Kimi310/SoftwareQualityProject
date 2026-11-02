namespace Api.Entities;

public class Finding
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public required string Description { get; set; }
    public int AssetId { get; set; }
    public required string Severity { get; set; }
    public DateOnly DiscoveryDate { get; set; }
    public string Status { get; set; } = "new";
    public required string Source { get; set; }
    public int? ReportedByUserId { get; set; }
    public string? ReporterEmail { get; set; }
    public int? AssignedToUserId { get; set; }
    public DateTime? DueAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public Asset Asset { get; set; } = null!;
    public User? ReportedByUser { get; set; }
    public User? AssignedToUser { get; set; }
    public ICollection<FindingAttachment> Attachments { get; set; } = new List<FindingAttachment>();
    public ICollection<FindingLink> Links { get; set; } = new List<FindingLink>();
    public ICollection<FindingLink> RelatedLinks { get; set; } = new List<FindingLink>();
    public ICollection<FindingAuditEvent> AuditEvents { get; set; } = new List<FindingAuditEvent>();
}
