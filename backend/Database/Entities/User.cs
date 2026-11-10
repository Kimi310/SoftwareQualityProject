using System;
using System.Collections.Generic;

namespace Database.Entities;

public partial class User
{
    public int Id { get; set; }

    public string OidcIssuer { get; set; } = null!;

    public string OidcSubject { get; set; } = null!;

    public string DisplayName { get; set; } = null!;

    public string Role { get; set; } = null!;

    public bool? IsActive { get; set; }

    public virtual ICollection<Finding> FindingAssignedToUsers { get; set; } = new List<Finding>();

    public virtual ICollection<FindingAttachment> FindingAttachments { get; set; } = new List<FindingAttachment>();

    public virtual ICollection<FindingAuditEvent> FindingAuditEvents { get; set; } = new List<FindingAuditEvent>();

    public virtual ICollection<FindingLink> FindingLinks { get; set; } = new List<FindingLink>();

    public virtual ICollection<Finding> FindingReportedByUsers { get; set; } = new List<Finding>();
}
