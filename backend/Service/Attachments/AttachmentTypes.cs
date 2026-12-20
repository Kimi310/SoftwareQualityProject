using System.Text.Unicode;

namespace Service.Attachments;

/// <summary>Checks that a file's bytes really are the kind of file its extension claims.</summary>
public delegate bool ContentCheck(ReadOnlySpan<byte> content);

/// <param name="ContentType">The type the server stores and serves; what the browser claimed is never used.</param>
public sealed record AttachmentType(string ContentType, ContentCheck Matches);

/// <summary>
/// The allowlist of evidence formats (OWASP File Upload Cheat Sheet: allow, never block). Left out on purpose:
/// SVG and HTML (can run script), Office files (macros), archives (zip bombs, contents unchecked), executables.
/// </summary>
public static class AttachmentTypes
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] PdfSignature = "%PDF-"u8.ToArray();

    private static readonly AttachmentType Png = new("image/png", content => content.StartsWith(PngSignature));
    private static readonly AttachmentType Jpeg = new("image/jpeg", content => content.StartsWith(JpegSignature));
    private static readonly AttachmentType Pdf = new("application/pdf", content => content.StartsWith(PdfSignature));
    private static readonly AttachmentType PlainText = new("text/plain; charset=utf-8", IsText);
    private static readonly AttachmentType Csv = new("text/csv; charset=utf-8", IsText);
    private static readonly AttachmentType Json = new("application/json; charset=utf-8", IsText);
    private static readonly AttachmentType Xml = new("application/xml; charset=utf-8", IsText);

    private static readonly Dictionary<string, AttachmentType> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = Png,
        [".jpg"] = Jpeg,
        [".jpeg"] = Jpeg,
        [".pdf"] = Pdf,
        [".txt"] = PlainText,
        [".log"] = PlainText,
        [".csv"] = Csv,
        [".json"] = Json,
        [".sarif"] = Json,
        [".xml"] = Xml,
        [".nessus"] = Xml
    };

    public static IReadOnlyCollection<string> Extensions => ByExtension.Keys;

    public static AttachmentType? ForExtension(string extension) =>
        ByExtension.GetValueOrDefault(extension);

    /// <summary>Scan output must be UTF-8 text: no NUL bytes (a binary file renamed .txt) and no invalid sequences.</summary>
    private static bool IsText(ReadOnlySpan<byte> content) =>
        !content.Contains((byte)0) && Utf8.IsValid(content);
}
