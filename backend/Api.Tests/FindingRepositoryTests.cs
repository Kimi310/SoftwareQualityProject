using System.Text.Json;
using Database;
using Database.Entities;
using Database.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Service.Dto;
using Testcontainers.PostgreSql;

namespace Api.Tests;

/// <summary>Starts one PostgreSQL container for the repository tests and applies the EF migrations to it.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16").Build();

    public string ConnectionString => _container.GetConnectionString();

    public AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options);

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        await using var database = CreateContext();
        await database.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "Postgres";
}

/// <summary>
/// Runs FindingRepository against a real PostgreSQL database (needs Docker): row locks, xmin concurrency,
/// the status constraint and transactions cannot be checked with the fakes the HTTP tests use.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class FindingRepositoryTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Today = new(2027, 1, 10, 9, 0, 0, TimeSpan.Zero);
    private readonly MutableClock _clock = new(Today);

    [Fact]
    public async Task AssignmentPersistsAndIsAudited()
    {
        var actor = await AddUserAsync("pm", "Pat Manager");
        var assignee = await AddUserAsync("developer", "Dana Developer");
        var (findingId, version) = await CreateFindingAsync(actor);
        var dueAt = new DateTimeOffset(2027, 2, 1, 12, 0, 0, TimeSpan.FromHours(2));

        await using (var database = postgres.CreateContext())
        {
            var result = await Repository(database).UpdateAssignmentAsync(
                findingId, new FindingAssignmentUpdate(assignee, dueAt, version), actor, default);
            Assert.Equal(FindingAssignmentOutcome.Updated, result.Outcome);
            Assert.Equal("Dana Developer", result.Finding!.AssignedToName);
            Assert.NotEqual(version, result.Finding.Version);
        }

        await using (var database = postgres.CreateContext())
        {
            var detail = await Repository(database).GetAsync(findingId, default);
            Assert.NotNull(detail);
            Assert.Equal(assignee, detail.AssignedToUserId);
            Assert.Equal("Dana Developer", detail.AssignedToName);
            Assert.Equal(dueAt.UtcDateTime, detail.DueAt);
            Assert.Equal(DateTimeKind.Utc, detail.DueAt!.Value.Kind);
            Assert.False(detail.IsOverdue);

            var summary = Assert.Single(await Repository(database).ListAsync(
                1, new FindingFilter(AssigneeId: assignee), default));
            Assert.Equal(findingId, summary.Id);
            Assert.Equal("Dana Developer", summary.AssignedToName);
            Assert.Equal(dueAt.UtcDateTime, summary.DueAt);

            var events = await database.FindingAuditEvents.Where(e => e.FindingId == findingId)
                .OrderBy(e => e.Id).ToListAsync();
            Assert.Collection(events,
                e => AssertAudit(e, actor, FindingRepository.AssigneeChangedAction, null, assignee.ToString()),
                e => AssertAudit(e, actor, FindingRepository.DueDateChangedAction, null, "2027-02-01T10:00:00Z"));
        }
    }

    [Fact]
    public async Task OverdueFollowsTheClock()
    {
        var actor = await AddUserAsync("analyst", "Ana Analyst");
        var (findingId, version) = await CreateFindingAsync(actor);
        await using (var database = postgres.CreateContext())
        {
            var result = await Repository(database).UpdateAssignmentAsync(findingId,
                new FindingAssignmentUpdate(null, Today.AddDays(1), version), actor, default);
            Assert.False(result.Finding!.IsOverdue);
        }

        _clock.Now = Today.AddDays(2);
        await using (var database = postgres.CreateContext())
            Assert.True((await Repository(database).GetAsync(findingId, default))!.IsOverdue);
    }

    [Fact]
    public async Task StaleVersionIsAConflictAndWritesNothing()
    {
        var actor = await AddUserAsync("analyst", "Ana Analyst");
        var (findingId, version) = await CreateFindingAsync(actor);
        await using (var database = postgres.CreateContext())
            await database.Database.ExecuteSqlAsync($"UPDATE findings SET title = 'edited' WHERE id = {findingId}");

        await using (var database = postgres.CreateContext())
        {
            var result = await Repository(database).UpdateAssignmentAsync(
                findingId, new FindingAssignmentUpdate(actor, null, version), actor, default);
            Assert.Equal(FindingAssignmentOutcome.Conflict, result.Outcome);
        }

        await AssertUnchangedAsync(findingId);
    }

    [Fact]
    public async Task RowChangedDuringSaveIsDetected()
    {
        var actor = await AddUserAsync("analyst", "Ana Analyst");
        var (findingId, _) = await CreateFindingAsync(actor);

        await using var database = postgres.CreateContext();
        var finding = await database.Findings.SingleAsync(f => f.Id == findingId);
        await using (var other = postgres.CreateContext())
            await other.Database.ExecuteSqlAsync($"UPDATE findings SET title = 'edited' WHERE id = {findingId}");

        finding.AssignedToUserId = actor;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => database.SaveChangesAsync());
    }

    [Theory]
    [InlineData("developer", false)]
    [InlineData("auditor", true)]
    [InlineData("pending", true)]
    public async Task UnassignableUsersAreRejected(string role, bool active)
    {
        var actor = await AddUserAsync("pm", "Pat Manager");
        var assignee = await AddUserAsync(role, "Nobody", active);
        var (findingId, version) = await CreateFindingAsync(actor);

        await using (var database = postgres.CreateContext())
        {
            var result = await Repository(database).UpdateAssignmentAsync(findingId,
                new FindingAssignmentUpdate(assignee, Today.AddDays(5), version), actor, default);
            Assert.Equal(FindingAssignmentOutcome.InvalidAssignee, result.Outcome);
        }

        await AssertUnchangedAsync(findingId);
    }

    [Fact]
    public async Task UnknownAssigneeIsRejected()
    {
        var actor = await AddUserAsync("pm", "Pat Manager");
        var (findingId, version) = await CreateFindingAsync(actor);
        await using var database = postgres.CreateContext();
        var result = await Repository(database).UpdateAssignmentAsync(
            findingId, new FindingAssignmentUpdate(int.MaxValue, null, version), actor, default);
        Assert.Equal(FindingAssignmentOutcome.InvalidAssignee, result.Outcome);
    }

    [Fact]
    public async Task PastDueDateIsRejected()
    {
        var actor = await AddUserAsync("analyst", "Ana Analyst");
        var (findingId, version) = await CreateFindingAsync(actor);
        await using (var database = postgres.CreateContext())
        {
            var result = await Repository(database).UpdateAssignmentAsync(findingId,
                new FindingAssignmentUpdate(actor, Today.AddMinutes(-1), version), actor, default);
            Assert.Equal(FindingAssignmentOutcome.InvalidDueDate, result.Outcome);
        }

        // The valid assignee in the same request is not applied either.
        await AssertUnchangedAsync(findingId);
    }

    [Fact]
    public async Task DueDateBeforeDiscoveryIsRejected()
    {
        var actor = await AddUserAsync("analyst", "Ana Analyst");
        var (findingId, version) = await CreateFindingAsync(actor);
        await using (var database = postgres.CreateContext())
            await database.Database.ExecuteSqlAsync(
                $"UPDATE findings SET discovery_date = DATE '2027-03-01' WHERE id = {findingId}");
        version = await VersionAsync(findingId);

        await using (var database = postgres.CreateContext())
        {
            var result = await Repository(database).UpdateAssignmentAsync(findingId,
                new FindingAssignmentUpdate(null, new DateTimeOffset(2027, 2, 28, 0, 0, 0, TimeSpan.Zero), version),
                actor, default);
            Assert.Equal(FindingAssignmentOutcome.InvalidDueDate, result.Outcome);
        }

        await AssertUnchangedAsync(findingId);
    }

    [Fact]
    public async Task DeactivationInFlightBlocksAssignmentThenWins()
    {
        var actor = await AddUserAsync("pm", "Pat Manager");
        var assignee = await AddUserAsync("developer", "Dana Developer");
        var (findingId, version) = await CreateFindingAsync(actor);

        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using var deactivation = await connection.BeginTransactionAsync();
        await using (var command = new NpgsqlCommand(
                         $"UPDATE users SET is_active = false WHERE id = {assignee}", connection, deactivation))
            await command.ExecuteNonQueryAsync();

        await using var database = postgres.CreateContext();
        var pending = Repository(database).UpdateAssignmentAsync(
            findingId, new FindingAssignmentUpdate(assignee, null, version), actor, default);
        await Task.Delay(500);
        Assert.False(pending.IsCompleted, "The assignment should wait for the user row lock.");

        await deactivation.CommitAsync();
        Assert.Equal(FindingAssignmentOutcome.InvalidAssignee, (await pending).Outcome);
        await AssertUnchangedAsync(findingId);
    }

    [Theory]
    [InlineData("accepted_risk")]
    [InlineData("Remediated")]
    public async Task UnknownStatusesAreRejectedByTheDatabase(string status)
    {
        var actor = await AddUserAsync("analyst", "Ana Analyst");
        var (findingId, _) = await CreateFindingAsync(actor);
        await using var database = postgres.CreateContext();
        var exception = await Assert.ThrowsAsync<PostgresException>(() =>
            database.Database.ExecuteSqlAsync($"UPDATE findings SET status = {status} WHERE id = {findingId}"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
        Assert.Equal("findings_status_check", exception.ConstraintName);
    }

    [Fact]
    public async Task AssignableUsersAreActiveAnalystsDevelopersAndPms()
    {
        var ids = new[]
        {
            await AddUserAsync("analyst", "zz-list Analyst"), await AddUserAsync("developer", "zz-list Developer"),
            await AddUserAsync("pm", "zz-list Pm")
        };
        await AddUserAsync("auditor", "zz-list Auditor");
        await AddUserAsync("pending", "zz-list Pending");
        await AddUserAsync("developer", "zz-list Inactive", active: false);

        await using var database = postgres.CreateContext();
        var listed = (await new UserRepository(database).ListAssignableAsync(default))
            .Where(user => user.DisplayName.StartsWith("zz-list")).ToList();
        Assert.Equal(ids, listed.Select(user => user.Id));
        Assert.Equal(new[] { "zz-list Analyst", "zz-list Developer", "zz-list Pm" },
            listed.Select(user => user.DisplayName));
    }

    private FindingRepository Repository(AppDbContext database) => new(database, _clock);

    private async Task<int> AddUserAsync(string role, string displayName, bool active = true)
    {
        await using var database = postgres.CreateContext();
        var user = new User
        {
            OidcIssuer = "https://identity.example.test", OidcSubject = Guid.NewGuid().ToString(),
            DisplayName = displayName, Role = role, IsActive = active
        };
        database.Users.Add(user);
        await database.SaveChangesAsync();
        return user.Id;
    }

    private async Task<(int Id, uint Version)> CreateFindingAsync(int reporter)
    {
        await using var database = postgres.CreateContext();
        var created = await Repository(database).CreateAsync(
            new NewFinding("Example", "Description", "Website", "high"), reporter, null, default);
        return (created.Id, await VersionAsync(created.Id));
    }

    private async Task<uint> VersionAsync(int findingId)
    {
        await using var database = postgres.CreateContext();
        return (await Repository(database).GetAsync(findingId, default))!.Version;
    }

    private async Task AssertUnchangedAsync(int findingId)
    {
        await using var database = postgres.CreateContext();
        var detail = await Repository(database).GetAsync(findingId, default);
        Assert.Null(detail!.AssignedToUserId);
        Assert.Null(detail.DueAt);
        Assert.False(await database.FindingAuditEvents.AnyAsync(e => e.FindingId == findingId));
    }

    private static void AssertAudit(
        FindingAuditEvent auditEvent, int actor, string action, string? oldValue, string newValue)
    {
        Assert.Equal(actor, auditEvent.ActorUserId);
        Assert.Equal(action, auditEvent.Action);
        Assert.Equal(Today.UtcDateTime, auditEvent.OccurredAt);
        using var details = JsonDocument.Parse(auditEvent.Details!);
        var old = details.RootElement.GetProperty("oldValue");
        Assert.Equal(oldValue, old.ValueKind == JsonValueKind.Null ? null : old.ToString());
        Assert.Equal(newValue, details.RootElement.GetProperty("newValue").ToString());
    }

    private sealed class MutableClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
