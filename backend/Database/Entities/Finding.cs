using System;
using System.Collections.Generic;

namespace Database.Entities;

public partial class Finding
{
    public int Id { get; set; }

    public string Title { get; set; } = null!;

    public string Description { get; set; } = null!;

    public int AssetId { get; set; }

    public string Severity { get; set; } = null!;

    public DateOnly DiscoveryDate { get; set; }

    public string Status { get; set; } = null!;

    public string Source { get; set; } = null!;

    public int? ReportedByUserId { get; set; }

    public string? ReporterEmail { get; set; }

    public int? AssignedToUserId { get; set; }

    public DateTime? DueAt { get; set; }

    public DateTime? CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }

    /// <summary>PostgreSQL's xmin system column, used as an optimistic concurrency token.</summary>
    public uint Version { get; set; }

    public virtual Asset Asset { get; set; } = null!;

    public virtual User? AssignedToUser { get; set; }

    public virtual ICollection<FindingAttachment> FindingAttachments { get; set; } = new List<FindingAttachment>();

    public virtual ICollection<FindingAuditEvent> FindingAuditEvents { get; set; } = new List<FindingAuditEvent>();

    public virtual ICollection<FindingLink> FindingLinkFindings { get; set; } = new List<FindingLink>();

    public virtual ICollection<FindingLink> FindingLinkRelatedFindings { get; set; } = new List<FindingLink>();

    public virtual User? ReportedByUser { get; set; }
}
