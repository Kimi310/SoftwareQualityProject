using System.Text.Json;
using Database;
using Database.Entities;
using Database.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Service.Attachments;
using Service.Audit;
using Service.Dto;
using Service.Rules;

namespace Api.Tests;

/// <summary>
/// FIND-06 against a real PostgreSQL database: status changes and edits, who may make them, the events they write,
/// and the safety net that records changes made outside the API.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class FindingChangeTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2027, 4, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AStatusChangeIsAuditedWithItsReason()
    {
        var (pm, _) = await UserAsync("pm");
        var findingId = await CreateFindingAsync(pm);

        var result = await ChangeStatusAsync(findingId, pm, FindingStatuses.AcceptedRisk, "  Retiring the host in May.  ");

        Assert.Equal(FindingChangeOutcome.Updated, result.Outcome);
        Assert.Equal(FindingStatuses.AcceptedRisk, result.Finding!.Status);
        var auditEvent = Assert.Single(await EventsAsync(findingId, AuditActions.StatusChanged));
        Assert.Equal(pm.UserId, auditEvent.ActorUserId);
        using var details = JsonDocument.Parse(auditEvent.Details!);
        var change = Assert.Single(details.RootElement.GetProperty("changes").EnumerateArray());
        Assert.Equal(("status", "new", "accepted risk"),
            (change.GetProperty("field").GetString(), change.GetProperty("from").GetString(),
                change.GetProperty("to").GetString()));
        Assert.Equal("Retiring the host in May.", details.RootElement.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task ClosingWithoutAReasonChangesNothing()
    {
        var (analyst, _) = await UserAsync("analyst");
        var findingId = await CreateFindingAsync(analyst);

        var result = await ChangeStatusAsync(findingId, analyst, FindingStatuses.Remediated, "   ");

        Assert.Equal(FindingChangeOutcome.Invalid, result.Outcome);
        Assert.Equal(nameof(FindingStatusUpdate.Reason), result.Field);
        await AssertUntouchedAsync(findingId);
    }

    [Theory]
    [InlineData("analyst")]
    [InlineData("developer")]
    public async Task OnlyPmsCanAcceptARisk(string role)
    {
        var (actor, _) = await UserAsync(role);
        var findingId = await CreateFindingAsync(actor, assignee: actor.UserId);

        var result = await ChangeStatusAsync(findingId, actor, FindingStatuses.AcceptedRisk, "Not worth fixing.");

        Assert.Equal(FindingChangeOutcome.Forbidden, result.Outcome);
        await AssertUntouchedAsync(findingId, assigned: true);
    }

    [Fact]
    public async Task DevelopersCanChangeOnlyTheirOwnFindings()
    {
        var (analyst, _) = await UserAsync("analyst");
        var (developer, _) = await UserAsync("developer");
        var (otherDeveloper, _) = await UserAsync("developer");
        var theirs = await CreateFindingAsync(analyst, assignee: developer.UserId);
        var someoneElses = await CreateFindingAsync(analyst, assignee: otherDeveloper.UserId);
        var unassigned = await CreateFindingAsync(analyst);

        Assert.Equal(FindingChangeOutcome.Updated,
            (await ChangeStatusAsync(theirs, developer, FindingStatuses.InProgress)).Outcome);
        Assert.Equal(FindingChangeOutcome.Updated,
            (await EditAsync(theirs, developer, new Edit(Severity: "low"))).Outcome);

        foreach (var findingId in new[] { someoneElses, unassigned })
        {
            Assert.Equal(FindingChangeOutcome.Forbidden,
                (await ChangeStatusAsync(findingId, developer, FindingStatuses.InProgress)).Outcome);
            Assert.Equal(FindingChangeOutcome.Forbidden,
                (await EditAsync(findingId, developer, new Edit(Title: "Mine now"))).Outcome);
            await AssertUntouchedAsync(findingId, assigned: findingId == someoneElses);
        }
    }

    [Fact]
    public async Task AuditorsCannotChangeAnything()
    {
        var (analyst, _) = await UserAsync("analyst");
        var (auditor, _) = await UserAsync("auditor");
        var findingId = await CreateFindingAsync(analyst);

        Assert.Equal(FindingChangeOutcome.Forbidden,
            (await ChangeStatusAsync(findingId, auditor, FindingStatuses.Triaged)).Outcome);
        Assert.Equal(FindingChangeOutcome.Forbidden,
            (await EditAsync(findingId, auditor, new Edit(Severity: "low"))).Outcome);
        await AssertUntouchedAsync(findingId);
    }

    [Fact]
    public async Task AStaleVersionIsAConflictAndWritesNothing()
    {
        var (analyst, _) = await UserAsync("analyst");
        var findingId = await CreateFindingAsync(analyst);
        var version = await VersionAsync(findingId);

        await using var database = postgres.CreateContext();
        var result = await Findings(database).UpdateStatusAsync(findingId,
            new FindingStatusUpdate(FindingStatuses.Triaged, null, version + 1), analyst, default);

        Assert.Equal(FindingChangeOutcome.Conflict, result.Outcome);
        await AssertUntouchedAsync(findingId);
    }

    [Fact]
    public async Task NoChangeWritesNoEvent()
    {
        var (analyst, _) = await UserAsync("analyst");
        var findingId = await CreateFindingAsync(analyst);

        var status = await ChangeStatusAsync(findingId, analyst, FindingStatuses.New);
        var edit = await EditAsync(findingId, analyst, new Edit(Title: "Evidence finding", Severity: "high"));

        Assert.Equal(FindingChangeOutcome.Updated, status.Outcome);
        Assert.Equal(FindingChangeOutcome.Updated, edit.Outcome);
        await AssertUntouchedAsync(findingId);
    }

    [Fact]
    public async Task AnEditRecordsOnlyTheChangedFieldsAndNeverTheDescription()
    {
        var (analyst, _) = await UserAsync("analyst");
        var findingId = await CreateFindingAsync(analyst);
        const string secret = "Use payload ' OR 1=1 -- against /admin";

        var result = await EditAsync(findingId, analyst,
            new Edit(Title: "Evidence finding", Severity: "critical", Description: secret));

        Assert.Equal(FindingChangeOutcome.Updated, result.Outcome);
        Assert.Equal(secret, result.Finding!.Description);
        var auditEvent = Assert.Single(await EventsAsync(findingId, AuditActions.DetailsEdited));
        Assert.DoesNotContain("payload", auditEvent.Details);
        Assert.DoesNotContain("Description of the finding", auditEvent.Details);

        using var details = JsonDocument.Parse(auditEvent.Details!);
        var changes = details.RootElement.GetProperty("changes").EnumerateArray()
            .ToDictionary(c => c.GetProperty("field").GetString()!);
        Assert.Equal(["description", "severity"], changes.Keys.Order().ToArray());
        Assert.Equal(("high", "critical"),
            (changes["severity"].GetProperty("from").GetString(), changes["severity"].GetProperty("to").GetString()));
        Assert.Equal(AuditJson.Digest("Description of the finding"), changes["description"].GetProperty("from").GetString());
        Assert.Equal(AuditJson.Digest(secret), changes["description"].GetProperty("to").GetString());
        Assert.Matches("^sha256:[0-9a-f]{64}$", AuditJson.Digest(secret));
    }

    [Fact]
    public async Task ChangingTheAssetDoesNotRenameTheSharedAsset()
    {
        var (analyst, _) = await UserAsync("analyst");
        var first = await CreateFindingAsync(analyst);
        var second = await CreateFindingAsync(analyst);
        int sharedAssetId;
        await using (var database = postgres.CreateContext())
        {
            sharedAssetId = await database.Findings.Where(f => f.Id == first).Select(f => f.AssetId).SingleAsync();
            await database.Database.ExecuteSqlAsync(
                $"UPDATE findings SET asset_id = {sharedAssetId} WHERE id = {second}");
        }

        var newName = $"Payments API {Guid.NewGuid():N}";
        var result = await EditAsync(second, analyst, new Edit(Asset: newName));

        Assert.Equal(newName, result.Finding!.AffectedAsset);
        await using var check = postgres.CreateContext();
        Assert.Equal("Website", await check.Assets.Where(a => a.Id == sharedAssetId).Select(a => a.Name).SingleAsync());
        Assert.Equal(sharedAssetId, await check.Findings.Where(f => f.Id == first).Select(f => f.AssetId).SingleAsync());
        Assert.NotEqual(sharedAssetId, await check.Findings.Where(f => f.Id == second).Select(f => f.AssetId).SingleAsync());
    }

    [Fact]
    public async Task AChangeMadeOutsideTheApiIsStillRecorded()
    {
        var (analyst, _) = await UserAsync("analyst");
        var findingId = await CreateFindingAsync(analyst);

        await using (var connection = new NpgsqlConnection(postgres.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                $"UPDATE findings SET severity = 'low', description = 'quietly rewritten' WHERE id = {findingId}",
                connection);
            await command.ExecuteNonQueryAsync();
        }

        var auditEvent = Assert.Single(await EventsAsync(findingId, AuditActions.ChangedOutsideApp));
        Assert.Equal(AuditActorTypes.System, auditEvent.ActorType);
        Assert.False(string.IsNullOrEmpty(auditEvent.ActorName));
        Assert.DoesNotContain("quietly rewritten", auditEvent.Details);
        using var details = JsonDocument.Parse(auditEvent.Details!);
        Assert.Equal(["description", "severity"], details.RootElement.GetProperty("changes").EnumerateArray()
            .Select(c => c.GetProperty("field").GetString()!).Order().ToArray());
        Assert.True((await VerifyChainAsync()).Intact);
    }

    [Fact]
    public async Task AFindingInsertedOutsideTheApiIsRecorded()
    {
        var (analyst, _) = await UserAsync("analyst");
        var existing = await CreateFindingAsync(analyst);
        await using var database = postgres.CreateContext();
        var assetId = await database.Findings.Where(f => f.Id == existing).Select(f => f.AssetId).SingleAsync();
        var title = $"Inserted by hand {Guid.NewGuid():N}";
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO findings (title, description, asset_id, severity, discovery_date, status, source)
            VALUES ({title}, 'x', {assetId}, 'low', CURRENT_DATE, 'new', 'internal')
            """);

        var findingId = await database.Findings.Where(f => f.Title == title).Select(f => f.Id).SingleAsync();
        Assert.Single(await EventsAsync(findingId, AuditActions.ChangedOutsideApp));
    }

    [Fact]
    public async Task ChangesThroughTheApiAndMaintenanceAreNotCountedAsOutside()
    {
        var (analyst, _) = await UserAsync("analyst");
        var (developer, _) = await UserAsync("developer");
        var findingId = await CreateFindingAsync(analyst, assignee: developer.UserId);
        await ChangeStatusAsync(findingId, analyst, FindingStatuses.Triaged);
        await EditAsync(findingId, analyst, new Edit(Title: "Renamed"));
        await using (var database = postgres.CreateContext())
        {
            await new FindingAttachmentRepository(database, new FixedClock(Now)).AddAsync(findingId,
                new NewFindingAttachment("scan.txt", "text/plain", "scan"u8.ToArray(), new string('a', 64)),
                analyst, 20, default);
        }

        await using (var connection = new NpgsqlConnection(postgres.ConnectionString))
        {
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await using var command = new NpgsqlCommand($"""
                SET LOCAL vms.audit_maintenance = 'on';
                UPDATE findings SET severity = 'medium' WHERE id = {findingId};
                """, connection, transaction);
            await command.ExecuteNonQueryAsync();
            await transaction.CommitAsync();
        }

        Assert.Empty(await EventsAsync(findingId, AuditActions.ChangedOutsideApp));
    }

    [Fact]
    public async Task EverySuccessfulWriteLeavesAnEvent()
    {
        // A guard against future gaps: each write the repositories offer must add at least one event.
        var (pm, _) = await UserAsync("pm");
        var (developer, _) = await UserAsync("developer");
        var findingId = await CreateFindingAsync(pm);
        var count = await CountAsync(findingId);
        Assert.Equal(1, count);

        async Task Expect(Func<AppDbContext, Task> write)
        {
            await using (var database = postgres.CreateContext())
                await write(database);
            var now = await CountAsync(findingId);
            Assert.True(now > count, "A successful change wrote no audit event.");
            count = now;
        }

        await Expect(async db => await Findings(db).UpdateAssignmentAsync(findingId,
            new FindingAssignmentUpdate(developer.UserId, Now.AddDays(10), await VersionAsync(findingId)), pm, default));
        await Expect(async db => await Findings(db).UpdateStatusAsync(findingId,
            new FindingStatusUpdate(FindingStatuses.Remediated, "Patched.", await VersionAsync(findingId)), pm, default));
        await Expect(async db => await Findings(db).UpdateDetailsAsync(findingId,
            new FindingDetailsUpdate("New title", null, null, null, await VersionAsync(findingId)), pm, default));
        await Expect(db => new FindingAttachmentRepository(db, new FixedClock(Now)).AddAsync(findingId,
            new NewFindingAttachment("a.txt", "text/plain", "a"u8.ToArray(), new string('b', 64)), pm, 20, default));
        Assert.Empty(await EventsAsync(findingId, AuditActions.ChangedOutsideApp));
    }

    private sealed record Edit(string? Title = null, string? Description = null, string? Asset = null,
        string? Severity = null);

    private async Task<FindingChangeResult> ChangeStatusAsync(
        int findingId, AuditActor actor, string status, string? reason = null)
    {
        var version = await VersionAsync(findingId);
        await using var database = postgres.CreateContext();
        return await Findings(database).UpdateStatusAsync(findingId,
            new FindingStatusUpdate(status, reason, version), actor, default);
    }

    private async Task<FindingChangeResult> EditAsync(int findingId, AuditActor actor, Edit edit)
    {
        var version = await VersionAsync(findingId);
        await using var database = postgres.CreateContext();
        return await Findings(database).UpdateDetailsAsync(findingId,
            new FindingDetailsUpdate(edit.Title, edit.Description, edit.Asset, edit.Severity, version), actor, default);
    }

    /// <summary>Still as created: status new, only the creation event (and the assignment, if it had one).</summary>
    private async Task AssertUntouchedAsync(int findingId, bool assigned = false)
    {
        await using var database = postgres.CreateContext();
        var finding = await database.Findings.AsNoTracking().SingleAsync(f => f.Id == findingId);
        Assert.Equal((FindingStatuses.New, "Evidence finding", "high"), (finding.Status, finding.Title, finding.Severity));
        var actions = await database.FindingAuditEvents.Where(e => e.FindingId == findingId)
            .Select(e => e.Action).ToListAsync();
        Assert.Equal(assigned ? 2 : 1, actions.Count);
        Assert.DoesNotContain(AuditActions.StatusChanged, actions);
        Assert.DoesNotContain(AuditActions.DetailsEdited, actions);
    }

    private async Task<List<FindingAuditEvent>> EventsAsync(int findingId, string action)
    {
        await using var database = postgres.CreateContext();
        return await database.FindingAuditEvents.AsNoTracking()
            .Where(e => e.FindingId == findingId && e.Action == action).ToListAsync();
    }

    private async Task<int> CountAsync(int findingId)
    {
        await using var database = postgres.CreateContext();
        return await database.FindingAuditEvents.CountAsync(e => e.FindingId == findingId);
    }

    private async Task<AuditIntegrityReport> VerifyChainAsync()
    {
        await using var database = postgres.CreateContext();
        return await AuditChain.VerifyAsync(new AuditRepository(database).ReadChainAsync(default), default);
    }

    private static FindingRepository Findings(AppDbContext database) => new(database, new FixedClock(Now));

    private async Task<int> CreateFindingAsync(AuditActor actor, int? assignee = null)
    {
        int id;
        await using (var database = postgres.CreateContext())
        {
            id = (await Findings(database).CreateAsync(
                new NewFinding("Evidence finding", "Description of the finding", "Website", "high"), actor, null,
                default)).Id;
        }

        if (assignee is { } userId)
        {
            var (pm, _) = await UserAsync("pm");
            await using var database = postgres.CreateContext();
            var result = await Findings(database).UpdateAssignmentAsync(id,
                new FindingAssignmentUpdate(userId, null, await VersionAsync(id)), pm, default);
            Assert.Equal(FindingAssignmentOutcome.Updated, result.Outcome);
        }

        return id;
    }

    private async Task<uint> VersionAsync(int findingId)
    {
        await using var database = postgres.CreateContext();
        return (await Findings(database).GetAsync(findingId, default))!.Version;
    }

    private async Task<(AuditActor Actor, int Id)> UserAsync(string role)
    {
        await using var database = postgres.CreateContext();
        var user = new User
        {
            OidcIssuer = "https://identity.example.test", OidcSubject = Guid.NewGuid().ToString(),
            DisplayName = $"Test {role}", Role = role, IsActive = true
        };
        database.Users.Add(user);
        await database.SaveChangesAsync();
        return (AuditActor.ForUser(user.Id, user.DisplayName, role), user.Id);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
