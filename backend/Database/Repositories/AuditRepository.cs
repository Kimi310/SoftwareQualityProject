using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Service.Audit;

namespace Database.Repositories;

/// <summary>Read-only access to the audit trail. There is deliberately no method that changes or removes events.</summary>
public sealed class AuditRepository(AppDbContext database) : IAuditRepository
{
    public async Task<IReadOnlyList<AuditEventView>> ListAsync(
        int page, AuditQuery query, CancellationToken cancellationToken)
    {
        var events = database.FindingAuditEvents.AsNoTracking();
        if (query.FindingId is { } findingId)
            events = events.Where(e => e.FindingId == findingId);
        if (query.Action is { } action)
            events = events.Where(e => e.Action == action);
        if (query.ActorUserId is { } actorUserId)
            events = events.Where(e => e.ActorUserId == actorUserId);
        if (query.From is { } from)
            events = events.Where(e => e.OccurredAt >= from);
        if (query.To is { } to)
            events = events.Where(e => e.OccurredAt <= to);

        var rows = await events
            .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.ChainSeq)
            .Skip((page - 1) * IAuditRepository.PageSize).Take(IAuditRepository.PageSize)
            .Select(e => new
            {
                e.Id, e.FindingId, FindingTitle = e.Finding.Title, e.ActorType, e.ActorUserId, e.ActorName,
                e.ActorRole, e.Action, e.Details, e.OccurredAt, e.TraceId, e.ChainSeq
            })
            .ToListAsync(cancellationToken);

        return rows.Select(row => new AuditEventView(row.Id, row.FindingId, row.FindingTitle, row.ActorType,
                row.ActorUserId, row.ActorName, row.ActorRole, row.Action, ParseDetails(row.Details), row.OccurredAt,
                row.TraceId, row.ChainSeq))
            .ToList();
    }

    public async IAsyncEnumerable<AuditChainRow> ReadChainAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Details are read as the stored jsonb text, exactly what the database hashed.
        var rows = database.FindingAuditEvents.AsNoTracking()
            .OrderBy(e => e.ChainSeq)
            .Select(e => new AuditChainRow(e.ChainSeq, e.PrevHash, e.RowHash!, e.FindingId, e.ActorType,
                e.ActorUserId, e.ActorName, e.ActorRole, e.Action, e.Details, e.OccurredAt, e.TraceId))
            .AsAsyncEnumerable();

        // Honours the token passed here, whether or not the caller also uses WithCancellation.
        await foreach (var row in rows.WithCancellation(cancellationToken))
            yield return row;
    }

    private static JsonElement? ParseDetails(string? details)
    {
        if (details is null) return null;
        using var document = JsonDocument.Parse(details);
        return document.RootElement.Clone();
    }
}
