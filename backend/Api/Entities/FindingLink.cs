namespace Api.Entities;

public class FindingLink
{
    public int Id { get; set; }
    public int FindingId { get; set; }
    public int RelatedFindingId { get; set; }
    public required string Relationship { get; set; }
    public int? CreatedByUserId { get; set; }
    public DateTime? CreatedAt { get; set; }

    public Finding Finding { get; set; } = null!;
    public Finding RelatedFinding { get; set; } = null!;
    public User? CreatedByUser { get; set; }
}
