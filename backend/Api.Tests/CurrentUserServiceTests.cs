using System.Security.Claims;
using Service.Dto;
using Service.Exceptions;
using Service.Interfaces;
using Service.Services;

namespace Api.Tests;

public sealed class CurrentUserServiceTests
{
    private readonly ICurrentUserService _service = new CurrentUserService();

    [Fact]
    public void MapsAuthenticatedOidcIdentity()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("iss", "https://identity.example.test"),
            new Claim("sub", "subject"),
            new Claim("preferred_username", "test"),
            new Claim("name", "Test User"),
            new Claim("email", "test@example.invalid")
        ], "oidc"));

        var user = _service.GetCurrentUser(principal);

        Assert.Equal(new AuthenticatedUser(
            "https://identity.example.test", "subject", "test", "Test User",
            "test@example.invalid"), user);
    }

    [Fact]
    public void OptionalProfileClaimsAreNotRequired()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("iss", "https://identity.example.test"),
            new Claim("sub", "subject")
        ], "oidc"));

        var user = _service.GetCurrentUser(principal);

        Assert.Null(user.Username);
        Assert.Null(user.Name);
        Assert.Null(user.Email);
    }

    [Theory]
    [InlineData(null, "subject")]
    [InlineData("", "subject")]
    [InlineData("https://identity.example.test", null)]
    [InlineData("https://identity.example.test", "")]
    public void RejectsMissingIdentityClaims(string? issuer, string? subject)
    {
        var claims = new List<Claim>();
        if (issuer is not null)
        {
            claims.Add(new Claim("iss", issuer));
        }
        if (subject is not null)
        {
            claims.Add(new Claim("sub", subject));
        }
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "oidc"));

        Assert.Throws<InvalidSessionException>(() => _service.GetCurrentUser(principal));
    }

    [Fact]
    public void RejectsAnonymousPrincipalsEvenWithIdentityClaims()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("iss", "https://identity.example.test"),
            new Claim("sub", "subject")
        ]));

        Assert.Throws<InvalidSessionException>(() => _service.GetCurrentUser(principal));
    }
}
