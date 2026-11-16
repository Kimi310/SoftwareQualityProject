using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Service.Exceptions;

namespace Api.Errors;

public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
  public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
  {
    var (status, title) = exception switch
    {
      InvalidSessionException => (StatusCodes.Status401Unauthorized, "Invalid session. Please sign in again."),
      InactiveUserException => (StatusCodes.Status403Forbidden, "Your application account is inactive."),
      InvalidRoleAssignmentException => (StatusCodes.Status403Forbidden, exception.Message),
      BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } =>
        (StatusCodes.Status413PayloadTooLarge, "Request body is too large."),
      _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred.")
    };

    if (status == StatusCodes.Status500InternalServerError)
      logger.LogError(exception, "Unhandled exception on {Method} {Path}",
          context.Request.Method, context.Request.Path);
    else
      logger.LogWarning(exception, "Request rejected on {Method} {Path}",
          context.Request.Method, context.Request.Path);

    context.Response.StatusCode = status;
    if (exception is InvalidSessionException or InactiveUserException or InvalidRoleAssignmentException
        or BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge })
      context.Response.Headers.CacheControl = "no-store";
    await context.Response.WriteAsJsonAsync(new ProblemDetails
    {
      Status = status,
      Title = title,
      Instance = context.Request.Path
    }, options: null, contentType: "application/problem+json", cancellationToken: ct);

    return true;
  }
}
