namespace Api.Entities;

public class Asset
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public string? Component { get; set; }
    public string? Description { get; set; }

    public ICollection<Finding> Findings { get; set; } = new List<Finding>();
}
