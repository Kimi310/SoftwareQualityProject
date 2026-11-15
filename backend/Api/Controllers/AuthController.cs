using Api.Authentication;
using Api.Dto;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Service.Interfaces;

namespace Api.Controllers;

[ApiController]
[Authorize]
[Route("auth")]
[Tags("Authentication")]
public sealed class AuthController(
    ICurrentUserService currentUserService,
    IAntiforgery antiforgery,
    IOptions<OidcSettings> settings,
    ILogger<AuthController> logger) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("login", Name = "Login")]
    [ProducesResponseType(StatusCodes.Status302Found)]
    public IActionResult Login() =>
        Challenge(new AuthenticationProperties { RedirectUri = settings.Value.FrontendUrl },
            OpenIdConnectDefaults.AuthenticationScheme);

    [HttpGet("me", Name = "GetCurrentUser")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType<CurrentUserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<CurrentUserResponse>> GetCurrentUser(CancellationToken cancellationToken)
    {
        var user = await currentUserService.GetCurrentUserAsync(User, cancellationToken);
        return Ok(new CurrentUserResponse(
            user.Issuer, user.Subject, user.Username, user.Name, user.Email,
            user.Id, user.DisplayName, user.Role));
    }

    [HttpGet("csrf", Name = "GetCsrfToken")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType<CsrfTokenResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public ActionResult<CsrfTokenResponse> GetCsrfToken()
    {
        var token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken
                    ?? throw new InvalidOperationException("Failed to generate an antiforgery token.");
        return Ok(new CsrfTokenResponse(token));
    }

    [HttpPost("logout", Name = "Logout")]
    [ProducesResponseType(StatusCodes.Status302Found)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Logout()
    {
        try
        {
            await antiforgery.ValidateRequestAsync(HttpContext);
        }
        catch (AntiforgeryValidationException exception)
        {
            logger.LogWarning(exception, "Logout rejected because CSRF validation failed.");
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Invalid CSRF token.");
        }

        return SignOut(new AuthenticationProperties { RedirectUri = settings.Value.FrontendUrl },
            CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme);
    }
}
