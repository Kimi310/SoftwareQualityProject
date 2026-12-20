using System.Globalization;
using System.Text;

namespace Service.Attachments;

public static class FileNames
{
    public const int MaxLength = 255;
    public const string Fallback = "attachment";

    private static readonly char[] Forbidden = ['/', '\\', ':', '*', '?', '"', '<', '>', '|'];

    /// <summary>
    /// Turns the name a client sent into a safe display name. It is only ever shown and offered as the download
    /// name, never used as a path: files are addressed by database id (ASVS 12.3.1).
    /// </summary>
    public static string Clean(string? name)
    {
        // Keep only the last path segment, whichever separator the client's OS used.
        var text = (name ?? string.Empty).Replace('\\', '/');
        text = text[(text.LastIndexOf('/') + 1)..].Normalize(NormalizationForm.FormC);

        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            // Control characters break headers and logs; format characters such as the right-to-left override
            // can disguise "report.exe" as "exe.troper"; the rest are reserved by common file systems.
            if (category is UnicodeCategory.Control or UnicodeCategory.Format || Forbidden.Contains(character))
                continue;
            builder.Append(character);
        }

        var cleaned = builder.ToString().Trim().TrimEnd('.').TrimStart('.').Trim();
        if (cleaned.Length == 0)
            return Fallback;

        return cleaned.Length <= MaxLength ? cleaned : Shorten(cleaned);
    }

    /// <summary>Cuts a long name to the limit but keeps its extension, without splitting a surrogate pair.</summary>
    private static string Shorten(string name)
    {
        var extension = Path.GetExtension(name);
        if (extension.Length > 16)
            extension = string.Empty;

        var stemLength = MaxLength - extension.Length;
        if (char.IsHighSurrogate(name[stemLength - 1]))
            stemLength--;
        return name[..stemLength] + extension;
    }
}
