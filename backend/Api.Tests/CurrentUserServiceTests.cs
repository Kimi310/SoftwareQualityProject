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
        var principal = Principal(
            new Claim("preferred_username", "test"),
            new Claim("name", "Test User"),
            new Claim("email", "test@example.invalid"));
        var expected = new AuthenticatedUser(
            "https://identity.example.test", "subject", "test", "Test User",
            "test@example.invalid", 1, "Test User", "pending");

        var user = await _service.GetCurrentUserAsync(principal, CancellationToken.None);

        Assert.Equal(expected, user);
    }

    [Fact]
    public async Task OptionalProfileClaimsAreNotRequired()
    {
        var principal = Principal();

        var user = await _service.GetCurrentUserAsync(principal, CancellationToken.None);

        Assert.Null(user.Username);
        Assert.Null(user.Name);
        Assert.Null(user.Email);
        Assert.Equal("subject", user.DisplayName);
    }

    [Theory]
    [InlineData(null, "test", "test")]
    [InlineData("", "test", "test")]
    [InlineData("   ", "test", "test")]
    [InlineData(null, "", "subject")]
    [InlineData(null, "   ", "subject")]
    public async Task DisplayNameFallsBackWhenProfileTextIsMissingOrBlank(
        string? name, string username, string expectedDisplayName)
    {
        var claims = new List<Claim> { new("preferred_username", username) };
        if (name is not null)
        {
            claims.Add(new Claim("name", name));
        }
        var principal = Principal(claims.ToArray());

        var user = await _service.GetCurrentUserAsync(principal, CancellationToken.None);

        Assert.Equal(expectedDisplayName, user.DisplayName);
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

        Func<Task> act = () => _service.GetCurrentUserAsync(principal, CancellationToken.None);

        await Assert.ThrowsAsync<InvalidSessionException>(act);
    }

    [Fact]
    public async Task RejectsAnonymousPrincipalsEvenWithIdentityClaims()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("iss", "https://identity.example.test"),
            new Claim("sub", "subject")
        ]));

        Func<Task> act = () => _service.GetCurrentUserAsync(principal, CancellationToken.None);

        await Assert.ThrowsAsync<InvalidSessionException>(act);
    }

    [Fact]
    public async Task RejectsPrincipalsWithoutAnIdentity()
    {
        var principal = new ClaimsPrincipal();

        Func<Task> act = () => _service.GetCurrentUserAsync(principal, CancellationToken.None);

        await Assert.ThrowsAsync<InvalidSessionException>(act);
    }

    [Fact]
    public async Task RepeatedSignInKeepsTheSameApplicationId()
    {
        var principal = Principal();
        var first = await _service.GetCurrentUserAsync(principal, CancellationToken.None);

        var second = await _service.GetCurrentUserAsync(principal, CancellationToken.None);

        Assert.Equal(first.Id, second.Id);
    }

    [Fact]
    public async Task RoleRemovalUpdatesTheSameApplicationUser()
    {
        var principal = Principal(new Claim(ApplicationRoles.ClaimType, ApplicationRoles.Analyst));
        var first = await _service.GetCurrentUserAsync(principal, CancellationToken.None);
        var identity = principal.Identities.Single();
        identity.RemoveClaim(identity.FindFirst(ApplicationRoles.ClaimType)!);

        var second = await _service.GetCurrentUserAsync(principal, CancellationToken.None);

        Assert.Equal(ApplicationRoles.Analyst, first.Role);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(ApplicationRoles.Pending, second.Role);
    }

    [Fact]
    public async Task ConflictingRecognizedRolesAreRejected()
    {
        var principal = Principal(
            new Claim(ApplicationRoles.ClaimType, ApplicationRoles.Analyst),
            new Claim(ApplicationRoles.ClaimType, ApplicationRoles.Pm));

        Func<Task> act = () => _service.GetCurrentUserAsync(principal, CancellationToken.None);

        await Assert.ThrowsAsync<InvalidRoleAssignmentException>(act);
    }

    [Fact]
    public async Task InactiveUsersAreDenied()
    {
        var service = new CurrentUserService(new TestUserRepository { Active = false });
        var principal = Principal();

        Func<Task> act = () => service.GetCurrentUserAsync(principal, CancellationToken.None);

        await Assert.ThrowsAsync<InactiveUserException>(act);
    }

    private static ClaimsPrincipal Principal(params Claim[] additionalClaims) =>
        new(new ClaimsIdentity(
        [
            new Claim("iss", "https://identity.example.test"),
            new Claim("sub", "subject"),
            .. additionalClaims
        ], "oidc"));
}
