using System.ComponentModel.DataAnnotations;

namespace Service.Attachments;

/// <summary>Configured upload limits (appsettings section "Attachments"), validated when the API starts.</summary>
public sealed class AttachmentOptions
{
    public const string SectionName = "Attachments";

    /// <summary>Largest accepted file. Files are kept in PostgreSQL, so this stays in the low megabytes.</summary>
    [Range(1, 50 * 1024 * 1024)]
    public long MaxFileSizeBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>Most files one finding may hold, so a single finding cannot fill the database.</summary>
    [Range(1, 200)]
    public int MaxAttachmentsPerFinding { get; set; } = 20;
}
