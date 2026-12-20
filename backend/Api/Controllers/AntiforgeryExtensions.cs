using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

internal static class AntiforgeryExtensions
{
    /// <summary>
    /// Checks the request's CSRF token. Returns null when it is valid; otherwise logs a warning and returns the
    /// 400 response the action should send back.
    /// </summary>
    public static async Task<ActionResult?> ValidateCsrfAsync(
        this ControllerBase controller, IAntiforgery antiforgery, ILogger logger, string operation)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(controller.HttpContext);
            return null;
        }
        catch (AntiforgeryValidationException exception)
        {
            logger.LogWarning(exception, "{Operation} rejected because CSRF validation failed.", operation);
            return controller.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Invalid CSRF token.");
        }
    }
}
