using System;
using System.Collections.Generic;

namespace Database.Entities;

public partial class FindingAttachment
{
    public int Id { get; set; }

    public int FindingId { get; set; }

    public string FileName { get; set; } = null!;

    public string ContentType { get; set; } = null!;

    public byte[] Content { get; set; } = null!;

    public long SizeBytes { get; set; }

    public string Sha256 { get; set; } = null!;

    public int? UploadedByUserId { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual Finding Finding { get; set; } = null!;

    public virtual User? UploadedByUser { get; set; }
}
