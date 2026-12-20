using Database;
using Database.Entities;
using Database.Repositories;
using Microsoft.EntityFrameworkCore;
using Service.Audit;
using Service.Dto;
using Service.Rules;

namespace Api.Tests;

/// <summary>
/// FIND-05 filters against a real PostgreSQL database. Each test makes its own findings whose titles start with a
/// unique token, so the shared database's other rows never leak into the results.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class FindingFilterTests(PostgresFixture postgres)
{
    private readonly string _token = "t" + Guid.NewGuid().ToString("N")[..10];

    [Fact]
    public async Task EachFilterMatchesOnlyItsFindings()
    {
        var (owner, other) = (await AddUserAsync("developer"), await AddUserAsync("analyst"));
        var sql = await AddFindingAsync("SQL injection", "Customer Portal", "critical", FindingStatuses.New, owner);
        var xss = await AddFindingAsync("Stored XSS", "Forum", "high", FindingStatuses.Triaged, null);
        var tls = await AddFindingAsync("Old TLS", "portal load balancer", "medium", FindingStatuses.Remediated, owner);
        var jq = await AddFindingAsync("Old jQuery", "Shop", "low", FindingStatuses.AcceptedRisk, other);

        await AssertMatches(new(), sql, xss, tls, jq);
        await AssertMatches(new(Status: FindingStatuses.Triaged), xss);
        await AssertMatches(new(Severity: "critical"), sql);
        await AssertMatches(new(AssigneeId: owner), sql, tls);
        await AssertMatches(new(UnassignedOnly: true), xss);
        await AssertMatches(new(Asset: "PORTAL"), sql, tls);
        await AssertMatches(new(TitleSearch: "old"), tls, jq);
        await AssertMatches(new(OpenOnly: true), sql, xss);
    }

    [Fact]
    public async Task FiltersCombine()
    {
        var owner = await AddUserAsync("developer");
        var match = await AddFindingAsync("SQL injection", "Customer Portal", "critical", FindingStatuses.New, owner);
        await AddFindingAsync("SQL injection", "Customer Portal", "critical", FindingStatuses.Remediated, owner);
        await AddFindingAsync("SQL injection", "Customer Portal", "high", FindingStatuses.New, owner);
        await AddFindingAsync("SQL injection", "Forum", "critical", FindingStatuses.New, owner);
        await AddFindingAsync("SQL injection", "Customer Portal", "critical", FindingStatuses.New, null);

        await AssertMatches(new(Severity: "critical", AssigneeId: owner, Asset: "portal", OpenOnly: true), match);
        await AssertMatches(new(Status: FindingStatuses.Remediated, OpenOnly: true));
    }

    [Theory]
    [InlineData("100%")]
    [InlineData("a_b")]
    [InlineData(@"C:\temp")]
    public async Task WildcardsInSearchTextAreLiteral(string text)
    {
        var literal = await AddFindingAsync($"Contains {text} here", "Website", "low", FindingStatuses.New, null);
        await AddFindingAsync("Contains 100 percent, axb and C:temp", "Website", "low", FindingStatuses.New, null);
        await AssertMatches(new(TitleSearch: text), literal);
    }

    [Fact]
    public async Task NoMatchesIsAnEmptyList() =>
        await AssertMatches(new(TitleSearch: "nothing has this title"));

    [Fact]
    public async Task OwnerOptionsAreUsersWhoOwnFindingsIncludingInactiveOnes()
    {
        var owner = await AddUserAsync("developer");
        var inactiveOwner = await AddUserAsync("analyst", active: false);
        var idle = await AddUserAsync("pm");
        await AddFindingAsync("Owned", "Website", "low", FindingStatuses.New, owner);
        await AddFindingAsync("Owned by former staff", "Website", "low", FindingStatuses.New, inactiveOwner);

        await using var database = postgres.CreateContext();
        var ids = (await Repository(database).ListAssigneesAsync(default)).Select(user => user.Id).ToList();
        Assert.Contains(owner, ids);
        Assert.Contains(inactiveOwner, ids);
        Assert.DoesNotContain(idle, ids);
    }

    /// <summary>Lists with the filter plus this test's title token, so only this test's findings can match.</summary>
    private async Task AssertMatches(FindingFilter filter, params int[] expected)
    {
        await using var database = postgres.CreateContext();
        var scoped = filter.TitleSearch is null ? filter with { TitleSearch = _token } : filter;
        var ids = (await Repository(database).ListAsync(1, scoped, default))
            .Where(finding => finding.Title.StartsWith(_token)).Select(finding => finding.Id).Order();
        Assert.Equal(expected.Order(), ids);
    }

    private static FindingRepository Repository(AppDbContext database) => new(database, TimeProvider.System);

    private async Task<int> AddUserAsync(string role, bool active = true)
    {
        await using var database = postgres.CreateContext();
        var user = new User
        {
            OidcIssuer = "https://identity.example.test", OidcSubject = Guid.NewGuid().ToString(),
            DisplayName = $"{_token} {role}", Role = role, IsActive = active
        };
        database.Users.Add(user);
        await database.SaveChangesAsync();
        return user.Id;
    }

    private async Task<int> AddFindingAsync(string title, string asset, string severity, string status, int? assignee)
    {
        await using var database = postgres.CreateContext();
        var created = await Repository(database).CreateAsync(
            new NewFinding($"{_token} {title}", "Description", $"{_token} {asset}", severity), AuditActor.PublicReporter, null, default);
        await database.Database.ExecuteSqlAsync(
            $"UPDATE findings SET status = {status}, assigned_to_user_id = {assignee} WHERE id = {created.Id}");
        return created.Id;
    }
}
