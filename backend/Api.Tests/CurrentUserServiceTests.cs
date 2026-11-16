using System.Security.Claims;
using Service.Dto;
using Service.Exceptions;
using Service.Interfaces;
using Service.Services;
using Service.Authorization;

namespace Api.Tests;

public sealed class CurrentUserServiceTests
{
    private readonly ICurrentUserService _service = new CurrentUserService(new TestUserRepository());

    [Fact]
    public async Task MapsAuthenticatedOidcIdentity()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("iss", "https://identity.example.test"),
            new Claim("sub", "subject"),
            new Claim("preferred_username", "test"),
            new Claim("name", "Test User"),
            new Claim("email", "test@example.invalid")
        ], "oidc"));

        var user = await _service.GetCurrentUserAsync(principal, CancellationToken.None);

        Assert.Equal(new AuthenticatedUser(
            "https://identity.example.test", "subject", "test", "Test User",
            "test@example.invalid", 1, "Test User", "pending"), user);
    }

    [Fact]
    public async Task OptionalProfileClaimsAreNotRequired()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("iss", "https://identity.example.test"),
            new Claim("sub", "subject")
        ], "oidc"));

        var user = await _service.GetCurrentUserAsync(principal, CancellationToken.None);

        Assert.Null(user.Username);
        Assert.Null(user.Name);
        Assert.Null(user.Email);
    }

    [Theory]
    [InlineData(null, "subject")]
    [InlineData("", "subject")]
    [InlineData("https://identity.example.test", null)]
    [InlineData("https://identity.example.test", "")]
    public async Task RejectsMissingIdentityClaims(string? issuer, string? subject)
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

        await Assert.ThrowsAsync<InvalidSessionException>(() =>
            _service.GetCurrentUserAsync(principal, CancellationToken.None));
    }

    [Fact]
    public async Task RejectsAnonymousPrincipalsEvenWithIdentityClaims()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("iss", "https://identity.example.test"),
            new Claim("sub", "subject")
        ]));

        await Assert.ThrowsAsync<InvalidSessionException>(() =>
            _service.GetCurrentUserAsync(principal, CancellationToken.None));
    }

    [Fact]
    public async Task RepeatedSignInKeepsTheSameApplicationId()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("iss", "https://identity.example.test"), new Claim("sub", "subject")], "oidc"));
        var first = await _service.GetCurrentUserAsync(principal, CancellationToken.None);
        var second = await _service.GetCurrentUserAsync(principal, CancellationToken.None);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal("pending", second.Role);
    }

    [Fact]
    public async Task RoleChangesUpdateTheSameApplicationUserIncludingRoleRemoval()
    {
        var identity = new ClaimsIdentity(
            [new Claim("iss", "https://identity.example.test"), new Claim("sub", "subject"),
                new Claim(ApplicationRoles.ClaimType, ApplicationRoles.Analyst)], "oidc");
        var principal = new ClaimsPrincipal(identity);
        var first = await _service.GetCurrentUserAsync(principal, CancellationToken.None);
        Assert.Equal(ApplicationRoles.Analyst, first.Role);
        identity.RemoveClaim(identity.FindFirst(ApplicationRoles.ClaimType)!);
        var second = await _service.GetCurrentUserAsync(principal, CancellationToken.None);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(ApplicationRoles.Pending, second.Role);
    }

    [Fact]
    public async Task ConflictingRecognizedRolesAreRejected()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("iss", "https://identity.example.test"), new Claim("sub", "subject"),
                new Claim(ApplicationRoles.ClaimType, ApplicationRoles.Analyst),
                new Claim(ApplicationRoles.ClaimType, ApplicationRoles.Pm)], "oidc"));
        await Assert.ThrowsAsync<InvalidRoleAssignmentException>(() =>
            _service.GetCurrentUserAsync(principal, CancellationToken.None));
    }

    [Fact]
    public async Task InactiveUsersAreDenied()
    {
        var service = new CurrentUserService(new TestUserRepository { Active = false });
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("iss", "https://identity.example.test"), new Claim("sub", "subject")], "oidc"));
        await Assert.ThrowsAsync<InactiveUserException>(() =>
            service.GetCurrentUserAsync(principal, CancellationToken.None));
    }
}
