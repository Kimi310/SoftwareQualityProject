using Api.Dto;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Service.Audit;
using Service.Authorization;
using Service.Interfaces;

namespace Api.Controllers;

/// <summary>
/// Read-only access to the audit trail for PMs and auditors. There is no endpoint that creates, changes or deletes
/// audit events: they are written only by the backend, in the same transaction as the change they record.
/// </summary>
[ApiController]
[Route("audit-events")]
[Authorize(Policy = ApplicationPolicies.ReadAuditTrail)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AuditEventsController(
    IAuditRepository audit, ICurrentUserService currentUserService, ILogger<AuditEventsController> logger)
    : ControllerBase
{
    public static readonly EventId TrailReadEvent = new(5101, "AuditTrailRead");

    [HttpGet(Name = "ListAuditEvents")]
    [ProducesResponseType<IReadOnlyList<AuditEventView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<AuditEventView>>> List(
        [FromQuery] AuditEventQuery query, CancellationToken cancellationToken)
    {
        var user = await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        // Reading evidence is itself worth knowing about.
        logger.LogInformation(TrailReadEvent,
            "User {UserId} read the audit trail (finding {FindingId}, action {AuditAction}, actor {ActorUserId}, " +
            "from {From}, to {To}, page {Page}).",
            user.Id, query.FindingId, query.Action, query.ActorUserId, query.From, query.To, query.Page);
        return Ok(await audit.ListAsync(query.Page, query.ToQuery(), cancellationToken));
    }

    /// <summary>
    /// Recomputes the whole hash chain in application code and reports whether any event was changed, removed or
    /// reordered since it was written.
    /// </summary>
    [HttpGet("integrity", Name = "GetAuditIntegrity")]
    [ProducesResponseType<AuditIntegrityReport>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AuditIntegrityReport>> Integrity(CancellationToken cancellationToken)
    {
        var user = await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        var report = await AuditChain.VerifyAsync(audit.ReadChainAsync(cancellationToken), cancellationToken);

        if (report.Intact)
            logger.LogInformation(TrailReadEvent,
                "User {UserId} verified the audit trail: {EventCount} events intact, head {HeadHash}.",
                user.Id, report.EventCount, report.HeadHash);
        else
            logger.LogError(TrailReadEvent,
                "Audit trail integrity check by user {UserId} FAILED at event {ChainSeq}: {Problem}",
                user.Id, report.FirstBrokenSeq, report.Problem);

        return Ok(report);
    }
}
