namespace Database.Entities;

/// <summary>
/// One append-only audit event. Rows are only ever inserted through <see cref="Database.Audit.AuditTrail"/>; the
/// database refuses UPDATE, DELETE and TRUNCATE and fills the hash chain columns itself.
/// </summary>
public partial class FindingAuditEvent
{
    public int Id { get; set; }

    public int FindingId { get; set; }

    public string ActorType { get; set; } = null!;

    public int? ActorUserId { get; set; }

    public string? ActorName { get; set; }

    public string? ActorRole { get; set; }

    public string Action { get; set; } = null!;

    /// <summary>Typed JSON (Service.Audit.AuditDetails), stored as jsonb.</summary>
    public string? Details { get; set; }

    public DateTime OccurredAt { get; set; }

    public string? TraceId { get; set; }

    /// <summary>Position in the hash chain; set by the database's insert trigger.</summary>
    public long ChainSeq { get; set; }

    /// <summary>The previous event's <see cref="RowHash"/>; set by the database's insert trigger.</summary>
    public string? PrevHash { get; set; }

    /// <summary>SHA-256 over this event and <see cref="PrevHash"/>; set by the database's insert trigger.</summary>
    public string? RowHash { get; set; }

    public virtual User? ActorUser { get; set; }

    public virtual Finding Finding { get; set; } = null!;
}
