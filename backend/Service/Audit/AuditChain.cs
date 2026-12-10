using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Service.Audit;

/// <summary>One audit row as the hash chain sees it. Details is the stored JSON text exactly as the database returns it.</summary>
public sealed record AuditChainRow(
    long ChainSeq, string? PrevHash, string RowHash, int FindingId, string ActorType, int? ActorUserId,
    string? ActorName, string? ActorRole, string Action, string? Details, DateTime OccurredAt, string? TraceId);

public sealed record AuditIntegrityReport(
    bool Intact, long EventCount, string? HeadHash, long? FirstBrokenSeq, string? Problem);

/// <summary>
/// Recomputes the audit hash chain in application code, independently of the database function that wrote it,
/// so replacing that function can't make a tampered trail look intact.
/// </summary>
/// <remarks>
/// The format must match finding_audit_row_hash() in the StructuredAuditTrail migration exactly: each field is
/// written as "&lt;UTF-8 byte length&gt;:&lt;value&gt;" (or "-" for null) and joined with "|", then SHA-256 hex.
/// The length prefix means no value can be crafted to shift into the next field.
/// </remarks>
public static class AuditChain
{
    public static string Hash(AuditChainRow row)
    {
        string?[] fields =
        [
            row.PrevHash,
            row.ChainSeq.ToString(CultureInfo.InvariantCulture),
            row.FindingId.ToString(CultureInfo.InvariantCulture),
            row.ActorType,
            row.ActorUserId?.ToString(CultureInfo.InvariantCulture),
            row.ActorName,
            row.ActorRole,
            row.Action,
            row.Details,
            DateTime.SpecifyKind(row.OccurredAt, DateTimeKind.Utc).ToUniversalTime()
                .ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture),
            row.TraceId
        ];

        var text = string.Join('|', fields.Select(Field));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static string Field(string? value) =>
        value is null ? "-" : $"{Encoding.UTF8.GetByteCount(value).ToString(CultureInfo.InvariantCulture)}:{value}";

    /// <summary>
    /// Walks the rows in chain order: sequence numbers must run 1, 2, 3 without gaps, each row must point at the
    /// previous row's hash, and each stored hash must match what its own content hashes to.
    /// </summary>
    public static async Task<AuditIntegrityReport> VerifyAsync(
        IAsyncEnumerable<AuditChainRow> rows, CancellationToken cancellationToken)
    {
        long expectedSeq = 1;
        string? previousHash = null;

        await foreach (var row in rows.WithCancellation(cancellationToken))
        {
            if (row.ChainSeq != expectedSeq)
                return Broken(expectedSeq - 1, previousHash, row.ChainSeq,
                    $"Expected event {expectedSeq} but found {row.ChainSeq}: events are missing or reordered.");
            if (!string.Equals(row.PrevHash, previousHash, StringComparison.Ordinal))
                return Broken(expectedSeq - 1, previousHash, row.ChainSeq,
                    "The event does not point at the previous event's hash.");
            if (!string.Equals(Hash(row), row.RowHash, StringComparison.Ordinal))
                return Broken(expectedSeq - 1, previousHash, row.ChainSeq,
                    "The event's content does not match its stored hash: it was changed after it was written.");

            previousHash = row.RowHash;
            expectedSeq++;
        }

        return new AuditIntegrityReport(true, expectedSeq - 1, previousHash, null, null);
    }

    private static AuditIntegrityReport Broken(long verified, string? head, long seq, string problem) =>
        new(false, verified, head, seq, problem);
}
