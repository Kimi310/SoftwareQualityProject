using Api.Dto;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Service.Dto;
using Service.Interfaces;

namespace Api.Controllers;

[ApiController]
[Route("public/reports")]
[AllowAnonymous]
[EnableRateLimiting("public-reports")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PublicReportsController(IPublicReportRepository reports) : ControllerBase
{
    [HttpPost(Name = "SubmitPublicReport")]
    [RequestSizeLimit(64 * 1024)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Submit([FromBody] PublicReportRequest request, CancellationToken cancellationToken)
    {
        await reports.SubmitAsync(new PublicVulnerabilityReport(
            request.Title.Trim(), request.Description.Trim(), request.AffectedAsset.Trim(),
            request.Severity, request.ReporterEmail.Trim()), cancellationToken);

        return NoContent();
    }
}
