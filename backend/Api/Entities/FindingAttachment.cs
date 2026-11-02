namespace Api.Entities;

public class FindingAttachment
{
    public int Id { get; set; }
    public int FindingId { get; set; }
    public required string FileName { get; set; }
    public string? ContentType { get; set; }
    public required byte[] Content { get; set; }
    public int? UploadedByUserId { get; set; }
    public DateTime? CreatedAt { get; set; }

    public Finding Finding { get; set; } = null!;
    public User? UploadedByUser { get; set; }
}
