using System.Diagnostics;
using Database.Entities;
using Microsoft.Extensions.Logging;
using Service.Audit;

namespace Database.Audit;

/// <summary>
/// The only code that creates audit rows. Rows are added inside the caller's transaction, so a change and its audit
/// event commit together or not at all: a change can't happen unaudited, and a failed change leaves no event.
/// </summary>
public static class AuditTrail
{
    public static readonly EventId RecordedEvent = new(5100, "AuditEventRecorded");

    public static FindingAuditEvent Record(
        AppDbContext database, int findingId, AuditActor actor, string action, AuditDetails? details, DateTime now)
    {
        var auditEvent = new FindingAuditEvent
        {
            FindingId = findingId,
            ActorType = actor.Type,
            ActorUserId = actor.UserId,
            ActorName = actor.Name,
            ActorRole = actor.Role,
            Action = action,
            Details = details is null ? null : AuditJson.Serialize(details),
            OccurredAt = now,
            // The W3C trace id of the request, so the row can be matched to that request's JSON log lines.
            TraceId = Activity.Current?.TraceId.ToHexString()
        };
        database.FindingAuditEvents.Add(auditEvent);
        return auditEvent;
    }

    /// <summary>
    /// Writes each committed event to the structured application log, with its chain hash. Those log lines live
    /// outside the database, so a chain rebuilt inside the database would no longer match them. Call it only after
    /// the transaction has committed.
    /// </summary>
    public static void LogRecorded(ILogger? logger, IEnumerable<FindingAuditEvent> events)
    {
        if (logger is null) return;
        foreach (var auditEvent in events)
        {
            logger.LogInformation(RecordedEvent,
                "Audit event {AuditEventId} {AuditAction} on finding {FindingId} by {ActorType} {ActorUserId} " +
                "(trace {TraceId}, chain {ChainSeq}, hash {RowHash}).",
                auditEvent.Id, auditEvent.Action, auditEvent.FindingId, auditEvent.ActorType, auditEvent.ActorUserId,
                auditEvent.TraceId, auditEvent.ChainSeq, auditEvent.RowHash);
        }
    }
}
