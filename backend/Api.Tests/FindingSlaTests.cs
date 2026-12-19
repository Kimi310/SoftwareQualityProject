using Database;
using Database.Repositories;
using Microsoft.EntityFrameworkCore;
using Service.Audit;
using Service.Dto;
using Service.Rules;

namespace Api.Tests;

/// <summary>
/// The dashboard's SLA figures and the overdue filter against a real PostgreSQL database. The database is shared
/// with other tests (run one at a time in this collection), so counts are compared before and after adding this
/// test's findings, and lists are narrowed to this test's title token.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class FindingSlaTests(PostgresFixture postgres)
{
    private static readonly DateTime Now = new(2027, 1, 10, 9, 0, 0, DateTimeKind.Utc);
    private readonly string _token = "s" + Guid.NewGuid().ToString("N")[..10];

    [Fact]
    public async Task SummaryCountsEveryStateAndAddsUp()
    {
        var before = await SummaryAsync();

        await AddFindingAsync("critical", FindingStatuses.New, Now.AddDays(-3));          // overdue
        await AddFindingAsync("high", FindingStatuses.InProgress, Now.AddDays(-1));       // overdue
        await AddFindingAsync("high", FindingStatuses.Triaged, Now.AddDays(5));           // on track
        await AddFindingAsync("medium", FindingStatuses.New, Now);                        // on track: due right now
        await AddFindingAsync("low", FindingStatuses.New, null);                          // no due date
        await AddFindingAsync("high", FindingStatuses.Remediated, Now.AddDays(-30));      // closed, past due
        await AddFindingAsync("low", FindingStatuses.AcceptedRisk, Now.AddDays(-30));     // closed, past due
        await AddFindingAsync("medium", FindingStatuses.Remediated, null);                // closed, no due date

        var after = await SummaryAsync();

        Assert.Equal(8, after.Total - before.Total);
        Assert.Equal(5, after.TotalOpen - before.TotalOpen);
        Assert.Equal(2, after.Sla.Overdue - before.Sla.Overdue);
        Assert.Equal(2, after.Sla.OnTrack - before.Sla.OnTrack);
        Assert.Equal(1, after.Sla.NoDueDate - before.Sla.NoDueDate);
        Assert.Equal(3, Count(after.ByStatus, FindingStatuses.New) - Count(before.ByStatus, FindingStatuses.New));
        Assert.DoesNotContain(FindingStatuses.Remediated, after.ByStatus.Keys);
        Assert.DoesNotContain(FindingStatuses.AcceptedRisk, after.ByStatus.Keys);
        Assert.Equal(2, Count(after.AllByStatus, FindingStatuses.Remediated) - Count(before.AllByStatus, FindingStatuses.Remediated));
        Assert.Equal(1, Count(after.AllByStatus, FindingStatuses.AcceptedRisk) - Count(before.AllByStatus, FindingStatuses.AcceptedRisk));
        Assert.Equal(1, Count(after.OverdueBySeverity, "critical") - Count(before.OverdueBySeverity, "critical"));
        Assert.Equal(1, Count(after.BySeverity, "critical") - Count(before.BySeverity, "critical"));

        // The parts always add up to the totals, whatever else is in the database.
        foreach (var stats in new[] { before, after })
        {
            Assert.Equal(stats.Total, stats.AllByStatus.Values.Sum());
            Assert.Equal(stats.TotalOpen, stats.ByStatus.Values.Sum());
            Assert.Equal(stats.Sla.Overdue, stats.OverdueCount);
            Assert.Equal(stats.TotalOpen, stats.BySeverity.Values.Sum());
            Assert.Equal(stats.TotalOpen, stats.Sla.OnTrack + stats.Sla.Overdue + stats.Sla.NoDueDate);
            Assert.Equal(stats.Sla.Overdue, stats.OverdueBySeverity.Values.Sum());
            Assert.Equal(FindingRules.CompliancePercent(stats.Sla.OnTrack, stats.Sla.Overdue), stats.Sla.CompliancePercent);
        }
    }

    [Fact]
    public async Task OverdueFilterAgreesWithTheRule()
    {
        foreach (var status in FindingStatuses.All)
            foreach (DateTime? due in new DateTime?[] { null, Now.AddDays(-2), Now.AddTicks(-10), Now, Now.AddDays(2) })
                await AddFindingAsync("high", status, due);

        await using var database = postgres.CreateContext();
        var all = await Repository(database).ListAsync(1, new FindingFilter(TitleSearch: _token), default);
        var overdue = await Repository(database).ListAsync(1, new FindingFilter(TitleSearch: _token, OverdueOnly: true), default);

        Assert.Equal(25, all.Count);
        Assert.Equal(all.Where(f => f.IsOverdue).Select(f => f.Id).Order(), overdue.Select(f => f.Id).Order());
        Assert.Equal(6, overdue.Count); // new, triaged and in progress, each due two days and a moment ago
        Assert.All(overdue, finding => Assert.False(FindingStatuses.IsClosed(finding.Status)));
    }

    [Fact]
    public async Task OverdueCombinesWithOtherFilters()
    {
        var match = await AddFindingAsync("critical", FindingStatuses.New, Now.AddDays(-1));
        await AddFindingAsync("low", FindingStatuses.New, Now.AddDays(-1));
        await AddFindingAsync("critical", FindingStatuses.New, Now.AddDays(1));

        await using var database = postgres.CreateContext();
        var found = await Repository(database).ListAsync(1,
            new FindingFilter(Severity: "critical", TitleSearch: _token, OverdueOnly: true), default);
        Assert.Equal(match, Assert.Single(found).Id);
    }

    [Fact]
    public async Task MostOverdueListsTheOldestFiveOpenOnes()
    {
        // Due dates long before anything else in the shared database, so this test's findings come first.
        var start = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await AddFindingAsync("high", FindingStatuses.Remediated, start.AddDays(-1));
        await AddFindingAsync("high", FindingStatuses.AcceptedRisk, start.AddDays(-2));
        var open = new List<int>();
        for (var day = 5; day >= 0; day--)
            open.Add(await AddFindingAsync("medium", FindingStatuses.InProgress, start.AddDays(day)));

        var stats = await SummaryAsync();

        Assert.Equal(open.AsEnumerable().Reverse().Take(5), stats.MostOverdue.Select(f => f.Id));
        Assert.Equal(stats.MostOverdue.Select(f => f.DueAt).Order(), stats.MostOverdue.Select(f => f.DueAt));
    }

    private static int Count(IReadOnlyDictionary<string, int> counts, string key) => counts.GetValueOrDefault(key);

    private async Task<FindingSummaryStats> SummaryAsync()
    {
        await using var database = postgres.CreateContext();
        return await Repository(database).GetSummaryStatsAsync(default);
    }

    private static FindingRepository Repository(AppDbContext database) => new(database, new FixedClock());

    private async Task<int> AddFindingAsync(string severity, string status, DateTime? dueAt)
    {
        await using var database = postgres.CreateContext();
        var created = await Repository(database).CreateAsync(
            new NewFinding($"{_token} finding", "Description", "Website", severity), AuditActor.PublicReporter, null, default);
        await database.Database.ExecuteSqlAsync(
            $"UPDATE findings SET status = {status}, due_at = {dueAt} WHERE id = {created.Id}");
        return created.Id;
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Now);
    }
}
