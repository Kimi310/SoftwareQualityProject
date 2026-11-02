namespace Api.Entities;

public class User
{
    public int Id { get; set; }
    public required string OidcIssuer { get; set; }
    public required string OidcSubject { get; set; }
    public required string DisplayName { get; set; }
    public required string Role { get; set; }
    public bool? IsActive { get; set; }

    public ICollection<Finding> ReportedFindings { get; set; } = new List<Finding>();
    public ICollection<Finding> AssignedFindings { get; set; } = new List<Finding>();
    public ICollection<FindingAttachment> UploadedAttachments { get; set; } = new List<FindingAttachment>();
    public ICollection<FindingLink> CreatedLinks { get; set; } = new List<FindingLink>();
    public ICollection<FindingAuditEvent> AuditEvents { get; set; } = new List<FindingAuditEvent>();
}
