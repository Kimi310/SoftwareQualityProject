namespace Api.Entities;

public class FindingAuditEvent
{
    public int Id { get; set; }
    public int FindingId { get; set; }
    public int? ActorUserId { get; set; }
    public required string Action { get; set; }
    public string? Details { get; set; }
    public DateTime? OccurredAt { get; set; }

    public Finding Finding { get; set; } = null!;
    public User? ActorUser { get; set; }
}
