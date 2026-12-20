using System.Text;
using Service.Attachments;

namespace Api.Tests;

public sealed class AttachmentValidatorTests
{
    private const long Limit = 1024;

    internal static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
    internal static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46];
    internal static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n%evidence\n");
    internal static readonly byte[] Text = Encoding.UTF8.GetBytes("Nmap scan report for 10.0.0.5\nPORT 22/tcp open ssh – ok\n");

    public static TheoryData<string, byte[], string> Accepted => new()
    {
        { "screenshot.png", Png, "image/png" },
        { "photo.JPG", Jpeg, "image/jpeg" },
        { "photo.jpeg", Jpeg, "image/jpeg" },
        { "report.pdf", Pdf, "application/pdf" },
        { "scan.txt", Text, "text/plain; charset=utf-8" },
        { "server.log", Text, "text/plain; charset=utf-8" },
        { "hosts.csv", Text, "text/csv; charset=utf-8" },
        { "zap.json", "{\"site\":[]}"u8.ToArray(), "application/json; charset=utf-8" },
        { "semgrep.sarif", "{\"runs\":[]}"u8.ToArray(), "application/json; charset=utf-8" },
        { "scan.xml", "<?xml version=\"1.0\"?><r/>"u8.ToArray(), "application/xml; charset=utf-8" },
        { "policy.nessus", "<NessusClientData_v2/>"u8.ToArray(), "application/xml; charset=utf-8" }
    };

    [Theory]
    [MemberData(nameof(Accepted))]
    public void AllowedTypesWithMatchingContentAreAccepted(string name, byte[] content, string contentType)
    {
        var result = AttachmentValidator.Validate(name, content, Limit);
        Assert.True(result.IsValid);
        Assert.Equal(contentType, result.ContentType);
        Assert.Equal(name, result.FileName);
    }

    [Theory]
    [InlineData("payload.exe")]
    [InlineData("page.html")]
    [InlineData("page.htm")]
    [InlineData("image.svg")]
    [InlineData("evidence.zip")]
    [InlineData("report.docx")]
    [InlineData("script.js")]
    [InlineData("noextension")]
    [InlineData("scan.txt.exe")]
    public void TypesOutsideTheAllowlistAreRejected(string name)
    {
        var result = AttachmentValidator.Validate(name, Text, Limit);
        Assert.Equal(AttachmentRejection.UnsupportedType, result.Rejection);
        Assert.Null(result.ContentType);
    }

    [Fact]
    public void ARenamedFileIsRejectedByItsContent()
    {
        var html = "<html><script>alert(1)</script></html>"u8.ToArray();
        Assert.Equal(AttachmentRejection.ContentMismatch, AttachmentValidator.Validate("cat.png", html, Limit).Rejection);
        Assert.Equal(AttachmentRejection.ContentMismatch, AttachmentValidator.Validate("cat.jpg", Png, Limit).Rejection);
        Assert.Equal(AttachmentRejection.ContentMismatch, AttachmentValidator.Validate("doc.pdf", Text, Limit).Rejection);
    }

    [Fact]
    public void BinaryOrInvalidTextIsRejected()
    {
        Assert.Equal(AttachmentRejection.ContentMismatch, AttachmentValidator.Validate("scan.txt", Png, Limit).Rejection);
        Assert.Equal(AttachmentRejection.ContentMismatch,
            AttachmentValidator.Validate("scan.txt", "abc\0def"u8.ToArray(), Limit).Rejection);
        Assert.Equal(AttachmentRejection.ContentMismatch,
            AttachmentValidator.Validate("scan.csv", [0x61, 0xC3, 0x28], Limit).Rejection);
    }

    [Fact]
    public void SizeLimitsAreExact()
    {
        Assert.Equal(AttachmentRejection.Empty, AttachmentValidator.Validate("scan.txt", [], Limit).Rejection);

        var atLimit = Enumerable.Repeat((byte)'a', (int)Limit).ToArray();
        Assert.True(AttachmentValidator.Validate("scan.txt", atLimit, Limit).IsValid);

        var overLimit = Enumerable.Repeat((byte)'a', (int)Limit + 1).ToArray();
        Assert.Equal(AttachmentRejection.TooLarge, AttachmentValidator.Validate("scan.txt", overLimit, Limit).Rejection);
    }

    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData(@"C:\Users\me\scan.txt", "scan.txt")]
    [InlineData("a\\b.png", "b.png")]
    [InlineData("re\u0000po\u001Frt.txt", "report.txt")]
    [InlineData("invoice\u202Etxt.exe", "invoicetxt.exe")]
    [InlineData("we<ir>d:na*me?.txt", "weirdname.txt")]
    [InlineData("  .hidden.txt.  ", "hidden.txt")]
    [InlineData("", "attachment")]
    [InlineData("..", "attachment")]
    [InlineData(null, "attachment")]
    [InlineData("cafe\u0301.txt", "caf\u00E9.txt")]
    public void FileNamesAreCleaned(string? name, string expected) =>
        Assert.Equal(expected, FileNames.Clean(name));

    [Fact]
    public void LongNamesKeepTheirExtension()
    {
        var cleaned = FileNames.Clean(new string('a', 300) + ".png");
        Assert.Equal(FileNames.MaxLength, cleaned.Length);
        Assert.EndsWith(".png", cleaned);

        var emoji = FileNames.Clean(new string('a', 250) + "😀😀😀😀😀.txt");
        Assert.True(emoji.Length <= FileNames.MaxLength);
        Assert.False(char.IsHighSurrogate(emoji[^5]));
        Assert.EndsWith(".txt", emoji);
    }
}
