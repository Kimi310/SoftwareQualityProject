namespace Service.Attachments;

public enum AttachmentRejection
{
    None,
    Empty,
    TooLarge,
    UnsupportedType,
    ContentMismatch
}

public sealed record AttachmentValidation(AttachmentRejection Rejection, string FileName, string? ContentType)
{
    public bool IsValid => Rejection == AttachmentRejection.None;
}

public static class AttachmentValidator
{
    /// <summary>
    /// Decides whether an upload is accepted: size first, then the extension against the allowlist, then the
    /// bytes against that type (ASVS 12.1.1, 12.2.1). The returned name is the cleaned display name.
    /// </summary>
    public static AttachmentValidation Validate(string? fileName, ReadOnlySpan<byte> content, long maxFileSizeBytes)
    {
        var cleanName = FileNames.Clean(fileName);

        if (content.IsEmpty)
            return new AttachmentValidation(AttachmentRejection.Empty, cleanName, null);

        if (content.Length > maxFileSizeBytes)
            return new AttachmentValidation(AttachmentRejection.TooLarge, cleanName, null);

        if (AttachmentTypes.ForExtension(Path.GetExtension(cleanName)) is not { } type)
            return new AttachmentValidation(AttachmentRejection.UnsupportedType, cleanName, null);

        return type.Matches(content)
            ? new AttachmentValidation(AttachmentRejection.None, cleanName, type.ContentType)
            : new AttachmentValidation(AttachmentRejection.ContentMismatch, cleanName, null);
    }
}
