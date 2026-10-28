namespace Database.Entities;

public class Finding
{
    public int Id { get; set; }

    public required string Title { get; set; }

    public required string Description { get; set; }

    public required string AffectedAsset { get; set; }

    public required string Severity { get; set; }

    public required string Status { get; set; }

    public DateTime DiscoveryDate { get; set; }

    public DateTime? DueDate { get; set; }

    public string? AssignedTo { get; set; }

    public string? ContactEmail { get; set; }
}
