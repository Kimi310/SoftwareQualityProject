using System.Text.Json;

namespace Service.Audit;

public sealed record AuditQuery(
    int? FindingId = null, string? Action = null, int? ActorUserId = null, DateTime? From = null, DateTime? To = null);

public sealed record AuditEventView(
    int Id, int FindingId, string FindingTitle, string ActorType, int? ActorUserId, string? ActorName,
    string? ActorRole, string Action, JsonElement? Details, DateTime OccurredAt, string? TraceId, long ChainSeq);

public interface IAuditRepository
{
    public const int PageSize = 50;

    /// <summary>Matching events, newest first, a page of <see cref="PageSize"/> at a time.</summary>
    Task<IReadOnlyList<AuditEventView>> ListAsync(int page, AuditQuery query, CancellationToken cancellationToken);

    /// <summary>Every event in chain order, streamed, for <see cref="AuditChain.VerifyAsync"/>.</summary>
    IAsyncEnumerable<AuditChainRow> ReadChainAsync(CancellationToken cancellationToken);
}
