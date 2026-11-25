using System.ComponentModel.DataAnnotations;
using Api.Dto;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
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
        try
        {
            await antiforgery.ValidateRequestAsync(HttpContext);
        }
        catch (AntiforgeryValidationException exception)
        {
            logger.LogWarning(exception, "Finding creation rejected because CSRF validation failed.");
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Invalid CSRF token.");
        }

        var user = await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        var finding = await findings.CreateAsync(
            new FindingDetails(request.Title.Trim(), request.Description.Trim(),
                request.AffectedAsset.Trim(), request.Severity),
            user.Id, reporterEmail: null, cancellationToken);

        return StatusCode(StatusCodes.Status201Created, finding);
    }

    [HttpGet(Name = "ListFindings")]
    [Authorize(Policy = ApplicationPolicies.ViewFindings)]
    [ProducesResponseType<IReadOnlyList<FindingSummary>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<FindingSummary>>> List(
        CancellationToken cancellationToken, [FromQuery, Range(1, 1000000)] int page = 1)
    {
        await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        return Ok(await findings.ListAsync(page, cancellationToken));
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
}
