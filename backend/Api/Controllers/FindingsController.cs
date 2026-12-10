using System.ComponentModel.DataAnnotations;
using Api.Authentication;
using Api.Dto;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Service.Audit;
using Service.Authorization;
using Service.Dto;
using Service.Interfaces;

namespace Api.Controllers;

[ApiController]
[Route("findings")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class FindingsController(
    IFindingRepository findings, ICurrentUserService currentUserService,
    IAntiforgery antiforgery, ILogger<FindingsController> logger) : ControllerBase
{
    [HttpPost(Name = "CreateFinding")]
    [Authorize(Policy = ApplicationPolicies.CreateFinding)]
    [RequestSizeLimit(64 * 1024)]
    [ProducesResponseType<FindingSummary>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<FindingSummary>> Create(
        [FromBody] CreateFindingRequest request, CancellationToken cancellationToken)
    {
        if (await ValidateCsrfAsync("Finding creation") is { } csrfProblem)
            return csrfProblem;

        var user = await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        var finding = await findings.CreateAsync(
            new NewFinding(request.Title.Trim(), request.Description.Trim(),
                request.AffectedAsset.Trim(), request.Severity),
            AuditActor.FromUser(user), reporterEmail: null, cancellationToken);

        return StatusCode(StatusCodes.Status201Created, finding);
    }

    [HttpGet(Name = "ListFindings")]
    [Authorize(Policy = ApplicationPolicies.ViewFindings)]
    [ProducesResponseType<IReadOnlyList<FindingSummary>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<FindingSummary>>> List(
        [FromQuery] FindingListQuery query, CancellationToken cancellationToken)
    {
        // The role check (policy) and the active-account check both run before any filter is applied.
        await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        return Ok(await findings.ListAsync(query.Page, query.ToFilter(), cancellationToken));
    }

    [HttpGet("assignees", Name = "ListFindingAssignees")]
    [Authorize(Policy = ApplicationPolicies.ViewFindings)]
    [ProducesResponseType<IReadOnlyList<FindingAssignee>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<FindingAssignee>>> ListAssignees(CancellationToken cancellationToken)
    {
        await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        return Ok(await findings.ListAssigneesAsync(cancellationToken));
    }

    [HttpGet("summary", Name = "GetFindingSummary")]
    [Authorize(Policy = ApplicationPolicies.ViewFindings)]
    [ProducesResponseType<FindingSummaryStats>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<FindingSummaryStats>> GetSummary(
        CancellationToken cancellationToken)
    {
        await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        return Ok(await findings.GetSummaryStatsAsync(cancellationToken));
    }

    [HttpGet("{id:int}", Name = "GetFinding")]
    [Authorize(Policy = ApplicationPolicies.ViewFindings)]
    [ProducesResponseType<FindingDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<FindingDetail>> Get(int id, CancellationToken cancellationToken)
    {
        await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        var finding = await findings.GetAsync(id, cancellationToken);
        return finding is null ? Problem(statusCode: StatusCodes.Status404NotFound, title: "Finding not found.") : Ok(finding);
    }

    [HttpPatch("{id:int}/assignment", Name = "UpdateFindingAssignment")]
    [Authorize(Policy = ApplicationPolicies.AssignFinding)]
    [RequestSizeLimit(4 * 1024)]
    [ProducesResponseType<FindingDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<FindingDetail>> UpdateAssignment(
        int id, [FromBody] UpdateFindingAssignmentRequest request, CancellationToken cancellationToken)
    {
        if (await ValidateCsrfAsync("Finding assignment") is { } csrfProblem)
            return csrfProblem;

        var user = await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        // The assignee is validated inside the repository's transaction, not here, so a user deactivated
        // between a controller-side check and the write can never become the owner.
        var result = await findings.UpdateAssignmentAsync(id,
            new FindingAssignmentUpdate(request.AssignedToUserId, request.DueAt, request.Version!.Value),
            AuditActor.FromUser(user), cancellationToken);

        if (result.Outcome == FindingAssignmentOutcome.InvalidAssignee)
        {
            ModelState.AddModelError(nameof(UpdateFindingAssignmentRequest.AssignedToUserId),
                "The assignee must be an active analyst, developer or PM.");
            return ValidationProblem(ModelState);
        }

        if (result.Outcome == FindingAssignmentOutcome.InvalidDueDate)
        {
            ModelState.AddModelError(nameof(UpdateFindingAssignmentRequest.DueAt),
                "The due date must be set after the discovery date.");
            return ValidationProblem(ModelState);
        }

        return result.Outcome switch
        {
            FindingAssignmentOutcome.Updated => Ok(result.Finding),
            FindingAssignmentOutcome.NotFound =>
                Problem(statusCode: StatusCodes.Status404NotFound, title: "Finding not found."),
            FindingAssignmentOutcome.Conflict => Problem(statusCode: StatusCodes.Status409Conflict,
                title: "The finding was changed by someone else. Reload it and try again."),
            _ => throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.")
        };
    }

    [HttpPatch("{id:int}/status", Name = "UpdateFindingStatus")]
    [Authorize(Policy = ApplicationPolicies.UpdateFinding)]
    [RequestSizeLimit(4 * 1024)]
    [ProducesResponseType<FindingDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<FindingDetail>> UpdateStatus(
        int id, [FromBody] UpdateFindingStatusRequest request, CancellationToken cancellationToken)
    {
        if (await ValidateCsrfAsync("Finding status change") is { } csrfProblem)
            return csrfProblem;

        var user = await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        var result = await findings.UpdateStatusAsync(id,
            new FindingStatusUpdate(request.Status!, request.TrimmedReason, request.Version!.Value),
            AuditActor.FromUser(user), cancellationToken);
        return ChangeResult(result, user);
    }

    [HttpPatch("{id:int}", Name = "UpdateFindingDetails")]
    [Authorize(Policy = ApplicationPolicies.UpdateFinding)]
    [RequestSizeLimit(64 * 1024)]
    [ProducesResponseType<FindingDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<FindingDetail>> UpdateDetails(
        int id, [FromBody] UpdateFindingDetailsRequest request, CancellationToken cancellationToken)
    {
        if (await ValidateCsrfAsync("Finding edit") is { } csrfProblem)
            return csrfProblem;

        var user = await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        var result = await findings.UpdateDetailsAsync(id,
            new FindingDetailsUpdate(request.Title?.Trim(), request.Description?.Trim(), request.AffectedAsset?.Trim(),
                request.Severity, request.Version!.Value),
            AuditActor.FromUser(user), cancellationToken);
        return ChangeResult(result, user);
    }

    private ActionResult<FindingDetail> ChangeResult(FindingChangeResult result, AuthenticatedUser user)
    {
        switch (result.Outcome)
        {
            case FindingChangeOutcome.Updated:
                return Ok(result.Finding);
            case FindingChangeOutcome.Invalid:
                ModelState.AddModelError(result.Field ?? "", result.Message ?? "Invalid value.");
                return ValidationProblem(ModelState);
            case FindingChangeOutcome.Forbidden:
                // A per-finding refusal, logged like the route-level ones (ASVS 7.2.2). Ids and role only.
                logger.LogWarning(LoggingAuthorizationResultHandler.DeniedEvent,
                    "Access denied to {Method} {Path} for user {UserId} with role {Role}: {Reason}.",
                    Request.Method, Request.Path.Value, user.Id, user.Role, result.Message);
                return Problem(statusCode: StatusCodes.Status403Forbidden,
                    title: "You are not allowed to make this change to this finding.");
            case FindingChangeOutcome.NotFound:
                return Problem(statusCode: StatusCodes.Status404NotFound, title: "Finding not found.");
            case FindingChangeOutcome.Conflict:
                return Problem(statusCode: StatusCodes.Status409Conflict,
                    title: "The finding was changed by someone else. Reload it and try again.");
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    private async Task<ActionResult?> ValidateCsrfAsync(string operation)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(HttpContext);
            return null;
        }
        catch (AntiforgeryValidationException exception)
        {
            logger.LogWarning(exception, "{Operation} rejected because CSRF validation failed.", operation);
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Invalid CSRF token.");
        }
    }
}
