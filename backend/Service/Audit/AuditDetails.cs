using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Service.Audit;

/// <summary>
/// The context of an audit event. Only these fixed shapes exist, with no free-form object, so passwords, tokens,
/// cookies, reporter emails, finding descriptions and file contents have nowhere to go (ASVS 7.1.1, 7.1.2).
/// Reason is the justification a user gave for a status change (validated by StatusChangeRules).
/// </summary>
public sealed record AuditDetails(
    IReadOnlyList<AuditChange>? Changes = null,
    AuditAttachment? Attachment = null,
    AuditFindingSnapshot? Finding = null,
    string? Reason = null)
{
    public static AuditDetails Change(string field, string? from, string? to) => new(Changes: [new(field, from, to)]);
}

/// <summary>One changed field, with both values as text so every change reads the same way.</summary>
public sealed record AuditChange(string Field, string? From, string? To);

public sealed record AuditAttachment(int Id, string FileName, long SizeBytes, string Sha256);

/// <summary>What a new finding looked like when it was created. The description is left out on purpose.</summary>
public sealed record AuditFindingSnapshot(string Title, string Severity, string Asset);

public static class AuditFields
{
    public const string AssignedToUserId = "assignedToUserId";
    public const string DueAt = "dueAt";
    public const string Status = "status";
    public const string Title = "title";
    public const string Severity = "severity";
    public const string Asset = "asset";

    /// <summary>Recorded only as <see cref="AuditJson.Digest"/> values, never as text.</summary>
    public const string Description = "description";
}

public static class AuditJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string Serialize(AuditDetails details) => JsonSerializer.Serialize(details, Options);

    public static string? Value(int? value) => value?.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// "sha256:" and the lowercase hex SHA-256 of the UTF-8 text. Proves which text it was without storing it, for
    /// fields too sensitive to copy into the append-only trail, such as a finding's description.
    /// </summary>
    public static string Digest(string text) =>
        "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>UTC in ISO 8601, without trailing zero fractions: 2027-02-01T10:00:00Z.</summary>
    public static string? Value(DateTime? value) =>
        value?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);
}
