using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using Service.Attachments;

namespace Api.Controllers;

/// <summary>
/// Applies the configured upload size before model binding reads the body: a declared oversize request gets a
/// 413 at once, and the server and multipart reader both stop reading past the limit (ASVS 12.1.1).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AttachmentUploadLimitsAttribute : Attribute, IResourceFilter
{
    /// <summary>Room for the multipart boundaries and part headers around the one file.</summary>
    public const long MultipartOverheadBytes = 16 * 1024;

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var options = context.HttpContext.RequestServices.GetRequiredService<IOptions<AttachmentOptions>>().Value;
        var limit = options.MaxFileSizeBytes + MultipartOverheadBytes;
        var request = context.HttpContext.Request;

        if (request.ContentLength > limit)
        {
            context.Result = new ObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status413PayloadTooLarge,
                Title = "The file is too large."
            }) { StatusCode = StatusCodes.Status413PayloadTooLarge };
            return;
        }

        if (context.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodySize)
            bodySize.MaxRequestBodySize = limit;

        context.HttpContext.Features.Set<IFormFeature>(new FormFeature(request, new FormOptions
        {
            MultipartBodyLengthLimit = limit,
            ValueCountLimit = 8,
            MultipartHeadersCountLimit = 8,
            MultipartHeadersLengthLimit = 4 * 1024
        }));
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
