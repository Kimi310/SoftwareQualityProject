using System;
using System.Collections.Generic;

namespace Database.Entities;

public partial class FindingAuditEvent
{
    public int Id { get; set; }

    public int FindingId { get; set; }

    public int? ActorUserId { get; set; }

    public string Action { get; set; } = null!;

    public string? Details { get; set; }

    public DateTime? OccurredAt { get; set; }

    public virtual User? ActorUser { get; set; }

    public virtual Finding Finding { get; set; } = null!;
}
