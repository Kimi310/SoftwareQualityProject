namespace Service.Dto;

/// <summary>What a list shows about an attachment; never the file bytes.</summary>
public sealed record FindingAttachmentSummary(
    int Id, string FileName, string ContentType, long SizeBytes, string Sha256, string? UploadedByName,
    DateTime CreatedAt);

/// <summary>An accepted upload: cleaned name, server-chosen content type, bytes and their SHA-256 (hex).</summary>
public sealed record NewFindingAttachment(string FileName, string ContentType, byte[] Content, string Sha256);

public sealed record AttachmentFile(string FileName, string ContentType, byte[] Content);

public enum AttachmentAddOutcome
{
    Added,
    NotFound,
    LimitReached
}

public sealed record AttachmentAddResult(AttachmentAddOutcome Outcome, FindingAttachmentSummary? Attachment)
{
    public static readonly AttachmentAddResult NotFound = new(AttachmentAddOutcome.NotFound, null);
    public static readonly AttachmentAddResult LimitReached = new(AttachmentAddOutcome.LimitReached, null);

    public static AttachmentAddResult Added(FindingAttachmentSummary attachment) =>
        new(AttachmentAddOutcome.Added, attachment);
}
