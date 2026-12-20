using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Service.Attachments;
using Service.Audit;
using Service.Authorization;
using Service.Dto;
using Service.Interfaces;

namespace Api.Controllers;

/// <summary>Evidence files on a finding. Every action checks the role and the active account first.</summary>
[ApiController]
[Route("findings/{findingId:int}/attachments")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class FindingAttachmentsController(
    IFindingAttachmentRepository attachments, ICurrentUserService currentUserService, IAntiforgery antiforgery,
    IOptions<AttachmentOptions> options, ILogger<FindingAttachmentsController> logger) : ControllerBase
{
    [HttpGet(Name = "ListFindingAttachments")]
    [Authorize(Policy = ApplicationPolicies.ViewFindings)]
    [ProducesResponseType<IReadOnlyList<FindingAttachmentSummary>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<FindingAttachmentSummary>>> List(
        int findingId, CancellationToken cancellationToken)
    {
        await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        var list = await attachments.ListAsync(findingId, cancellationToken);
        return list is null ? FindingNotFound() : Ok(list);
    }

    [HttpPost(Name = "UploadFindingAttachment")]
    [Authorize(Policy = ApplicationPolicies.UpdateFinding)]
    [Consumes("multipart/form-data")]
    [AttachmentUploadLimits]
    [ProducesResponseType<FindingAttachmentSummary>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<FindingAttachmentSummary>> Upload(
        int findingId, IFormFile file, CancellationToken cancellationToken)
    {
        if (await ValidateCsrfAsync() is { } csrfProblem)
            return csrfProblem;

        var user = await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        var limits = options.Value;

        if (Request.Form.Files.Count != 1)
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Upload exactly one file.");

        // Checked before reading, so an oversize file never lands in memory.
        if (file.Length > limits.MaxFileSizeBytes)
            return TooLarge(limits);

        var content = new byte[file.Length];
        await using (var stream = file.OpenReadStream())
            await stream.ReadExactlyAsync(content, cancellationToken);

        var validation = AttachmentValidator.Validate(file.FileName, content, limits.MaxFileSizeBytes);
        switch (validation.Rejection)
        {
            case AttachmentRejection.None:
                break;
            case AttachmentRejection.Empty:
                return Problem(statusCode: StatusCodes.Status400BadRequest, title: "The file is empty.");
            case AttachmentRejection.TooLarge:
                return TooLarge(limits);
            case AttachmentRejection.UnsupportedType:
                logger.LogWarning("User {UserId} tried to attach an unsupported file type to finding {FindingId}.",
                    user.Id, findingId);
                return Problem(statusCode: StatusCodes.Status415UnsupportedMediaType,
                    title: "This file type is not allowed.",
                    detail: "Attach PNG, JPEG, PDF or text scan output (.txt, .log, .csv, .json, .sarif, .xml, .nessus).");
            case AttachmentRejection.ContentMismatch:
                logger.LogWarning("User {UserId} uploaded a file to finding {FindingId} whose content does not match its extension.",
                    user.Id, findingId);
                return Problem(statusCode: StatusCodes.Status415UnsupportedMediaType,
                    title: "The file content does not match its type.",
                    detail: "The file's bytes are not a valid file of the type its name says.");
            default:
                throw new InvalidOperationException($"Unexpected rejection {validation.Rejection}.");
        }

        var sha256 = Convert.ToHexStringLower(SHA256.HashData(content));
        var result = await attachments.AddAsync(findingId,
            new NewFindingAttachment(validation.FileName, validation.ContentType!, content, sha256),
            AuditActor.FromUser(user), limits.MaxAttachmentsPerFinding, cancellationToken);

        return result.Outcome switch
        {
            AttachmentAddOutcome.Added => StatusCode(StatusCodes.Status201Created, result.Attachment),
            AttachmentAddOutcome.NotFound => FindingNotFound(),
            AttachmentAddOutcome.LimitReached => Problem(statusCode: StatusCodes.Status400BadRequest,
                title: $"A finding can hold at most {limits.MaxAttachmentsPerFinding} attachments."),
            _ => throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.")
        };
    }

    [HttpGet("{attachmentId:int}", Name = "DownloadFindingAttachment")]
    [Authorize(Policy = ApplicationPolicies.ViewFindings)]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "application/octet-stream")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Download(int findingId, int attachmentId, CancellationToken cancellationToken)
    {
        var user = await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        var file = await attachments.GetFileAsync(findingId, attachmentId, cancellationToken);
        if (file is null)
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "Attachment not found.");

        logger.LogInformation("User {UserId} downloaded attachment {AttachmentId} of finding {FindingId}.",
            user.Id, attachmentId, findingId);

        // Always a download, never rendered: if the file is opened in a tab anyway, nothing in it may run
        // or be re-interpreted as another type (ASVS 12.5.2, 14.4.2-14.4.4).
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        return File(file.Content, file.ContentType, file.FileName);
    }

    private ObjectResult FindingNotFound() =>
        Problem(statusCode: StatusCodes.Status404NotFound, title: "Finding not found.");

    private ObjectResult TooLarge(AttachmentOptions limits) =>
        Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "The file is too large.",
            detail: $"Files can be at most {limits.MaxFileSizeBytes / (1024 * 1024)} MB.");

    private async Task<ActionResult?> ValidateCsrfAsync()
    {
        try
        {
            await antiforgery.ValidateRequestAsync(HttpContext);
            return null;
        }
        catch (AntiforgeryValidationException exception)
        {
            logger.LogWarning(exception, "Attachment upload rejected because CSRF validation failed.");
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Invalid CSRF token.");
        }
    }
}
