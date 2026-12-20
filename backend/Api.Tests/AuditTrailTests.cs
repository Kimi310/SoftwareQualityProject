using System.Text.Json;
using Database;
using Database.Entities;
using Database.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Service.Audit;
using Service.Dto;

namespace Api.Tests;

/// <summary>
/// The audit trail against a real PostgreSQL database: what each action records, that failed changes record
/// nothing, that the API's least-privilege role and even the owner can't rewrite history, and that the hash chain
/// exposes any change made behind the application's back.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class AuditTrailTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2027, 3, 1, 8, 30, 0, TimeSpan.Zero);
    private const string AppLogin = "audit_test_api";
    private const string AppPassword = "integration-test-only";

    [Fact]
    public async Task PopulatedAuditDetailsSurviveUpgradeAndReupgrade()
    {
        const string previous = "20261209165642_FindingAttachmentMetadata";
        const string structured = "20261210155057_StructuredAuditTrail";
        // Downgrade only a separate database in the shared test container.
        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = "audit_migration" };
        await using var database = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connection.ConnectionString).Options);
        await database.Database.MigrateAsync(previous);
        await using var seed = new NpgsqlConnection(connection.ConnectionString);
        await seed.OpenAsync();
        await Execute(seed, """
            INSERT INTO assets (id, name) VALUES (1, 'Storage');
            INSERT INTO findings (id, title, description, asset_id, severity, discovery_date, source)
            VALUES (1, 'Bucket', 'Description', 1, 'high', CURRENT_DATE, 'internal');
            INSERT INTO finding_audit_events (finding_id, action, details) VALUES
                (1, 'assignee_changed', 'Reassigned "manually"'),
                (1, 'details_edited', '{unfinished'),
                (1, 'finding_created', NULL),
                (1, 'assignee_changed', '{"oldValue":null,"newValue":42}'),
                (1, 'due_date_changed', '{"oldValue":"2026-12-01","newValue":null}'),
                (1, 'attachment_added', '{"oldValue":null,"newValue":{"FileName":"a.txt","SizeBytes":7,"Sha256":"abc"}}'),
                (1, 'attachment_added', '{"attachment":{"id":9,"fileName":"b.txt","sizeBytes":3,"sha256":"def"}}'),
                (1, 'assignee_changed', '{"changes":[{"field":"assignedToUserId","from":null,"to":"5"}]}');
            """);

        await database.Database.MigrateAsync(structured);
        var details = await ReadDetailsAsync();
        Assert.Equal("Reassigned \"manually\"", JsonSerializer.Deserialize<string>(details[0]!));
        Assert.Equal("{unfinished", JsonSerializer.Deserialize<string>(details[1]!));
        Assert.Null(details[2]);
        Assert.Equal(new AuditChange("assignedToUserId", null, "42"), Assert.Single(Parse(3).Changes!));
        Assert.Equal(new AuditChange("dueAt", "2026-12-01", null), Assert.Single(Parse(4).Changes!));
        Assert.Equal(new AuditAttachment(0, "a.txt", 7, "abc"), Parse(5).Attachment);
        Assert.Equal(new AuditAttachment(9, "b.txt", 3, "def"), Parse(6).Attachment);
        Assert.Equal(new AuditChange("assignedToUserId", null, "5"), Assert.Single(Parse(7).Changes!));
        Assert.Contains("\"from\": null", details[7]);

        await database.Database.MigrateAsync(previous);
        Assert.Equal("Reassigned \"manually\"", await database.Database
            .SqlQueryRaw<string>("SELECT details AS \"Value\" FROM finding_audit_events WHERE id = 1").SingleAsync());
        await database.Database.MigrateAsync(structured);
        Assert.Equal(details, await ReadDetailsAsync());
        var report = await AuditChain.VerifyAsync(new AuditRepository(database).ReadChainAsync(default), default);
        Assert.True(report.Intact, report.Problem);

        Task<string?[]> ReadDetailsAsync() => database.FindingAuditEvents.OrderBy(e => e.Id)
            .Select(e => e.Details).ToArrayAsync();
        AuditDetails Parse(int index) => JsonSerializer.Deserialize<AuditDetails>(details[index]!, AuditJson.Options)!;
    }

    [Fact]
    public async Task CreatingAFindingRecordsWhoCreatedItWithoutTheDescription()
    {
        var (userId, actor) = await AddUserAsync("pm", "Pat Manager");
        await using var database = postgres.CreateContext();
        var created = await Findings(database).CreateAsync(
            new NewFinding("Open S3 bucket", "Secret reproduction steps", "Storage", "high"), actor, null, default);

        var auditEvent = Assert.Single(await EventsAsync(database, created.Id));
        Assert.Equal(AuditActions.FindingCreated, auditEvent.Action);
        Assert.Equal((AuditActorTypes.User, userId, "Pat Manager", "pm"),
            (auditEvent.ActorType, auditEvent.ActorUserId, auditEvent.ActorName, auditEvent.ActorRole));
        Assert.Equal(Now.UtcDateTime, auditEvent.OccurredAt);
        using var details = JsonDocument.Parse(auditEvent.Details!);
        Assert.Equal("Open S3 bucket", details.RootElement.GetProperty("finding").GetProperty("title").GetString());
        Assert.DoesNotContain("Secret reproduction steps", auditEvent.Details);
        Assert.NotNull(auditEvent.RowHash);
        Assert.True(auditEvent.ChainSeq > 0);
    }

    [Fact]
    public async Task PublicReportsAreAttributedWithoutStoringTheReporter()
    {
        await using var database = postgres.CreateContext();
        await new PublicReportRepository(Findings(database)).SubmitAsync(
            new PublicVulnerabilityReport("Reflected XSS", "Steps", "Website", "medium", "reporter@example.test"),
            default);

        var findingId = await database.Findings.Where(f => f.ReporterEmail == "reporter@example.test")
            .OrderByDescending(f => f.Id).Select(f => f.Id).FirstAsync();
        var auditEvent = Assert.Single(await EventsAsync(database, findingId));
        Assert.Equal(AuditActions.FindingReported, auditEvent.Action);
        Assert.Equal(AuditActorTypes.PublicReporter, auditEvent.ActorType);
        Assert.Null(auditEvent.ActorUserId);
        Assert.Null(auditEvent.ActorName);
        Assert.DoesNotContain("reporter@example.test",
            string.Join('|', auditEvent.ActorName, auditEvent.ActorRole, auditEvent.Details, auditEvent.TraceId));
    }

    [Fact]
    public async Task AFailedChangeRecordsNothing()
    {
        var (_, actor) = await AddUserAsync("pm", "Pat Manager");
        var (_, assignee) = await AddUserAsync("developer", "Dana Developer");
        var findingId = await CreateFindingAsync(actor);

        await using var database = postgres.CreateContext();
        var stale = await Findings(database).UpdateAssignmentAsync(findingId,
            new FindingAssignmentUpdate(assignee.UserId, null, ExpectedVersion: 1), actor, default);

        Assert.Equal(FindingAssignmentOutcome.Conflict, stale.Outcome);
        Assert.DoesNotContain(await EventsAsync(database, findingId), e => e.Action == AuditActions.AssigneeChanged);
    }

    [Fact]
    public async Task IfTheAuditEventCannotBeWrittenTheChangeDoesNotHappen()
    {
        var (_, actor) = await AddUserAsync("pm", "Pat Manager");
        var (_, assignee) = await AddUserAsync("developer", "Dana Developer");
        var findingId = await CreateFindingAsync(actor);
        var version = await VersionAsync(findingId);

        await using (var database = postgres.CreateContext())
        {
            // The database refuses this actor type, so the audit insert fails inside the transaction.
            await Assert.ThrowsAsync<DbUpdateException>(() => Findings(database).UpdateAssignmentAsync(findingId,
                new FindingAssignmentUpdate(assignee.UserId, null, version), AuditActor.Invalid("intruder"), default));
        }

        await using (var check = postgres.CreateContext())
        {
            var finding = await check.Findings.AsNoTracking().SingleAsync(f => f.Id == findingId);
            Assert.Null(finding.AssignedToUserId);
            Assert.Equal(version, finding.Version);
        }
    }

    [Fact]
    public async Task UnknownActionsAreRejectedByTheDatabase()
    {
        var (_, actor) = await AddUserAsync("pm", "Pat Manager");
        var findingId = await CreateFindingAsync(actor);
        await using var database = postgres.CreateContext();
        database.FindingAuditEvents.Add(new FindingAuditEvent
        {
            FindingId = findingId, ActorType = AuditActorTypes.System, Action = "deleted_quietly",
            OccurredAt = Now.UtcDateTime
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => database.SaveChangesAsync());
    }

    [Theory]
    [InlineData("UPDATE finding_audit_events SET action = 'finding_created'")]
    [InlineData("DELETE FROM finding_audit_events")]
    [InlineData("TRUNCATE finding_audit_events")]
    public async Task TheApiDatabaseAccountCannotChangeTheTrail(string sql)
    {
        await EnsureAppLoginAsync();
        await using var connection = new NpgsqlConnection(AppConnectionString());
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        // Even the maintenance setting is no help: the account lacks the privilege, and it isn't the owner.
        await Execute(connection, "SET LOCAL vms.audit_maintenance = 'on'");

        var error = await Assert.ThrowsAsync<PostgresException>(() => Execute(connection, sql));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task TheApiDatabaseAccountCanStillDoItsJob()
    {
        await EnsureAppLoginAsync();
        var (_, actor) = await AddUserAsync("pm", "Pat Manager");
        var (_, assignee) = await AddUserAsync("developer", "Dana Developer");

        await using var database = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(AppConnectionString()).Options);
        var created = await Findings(database).CreateAsync(
            new NewFinding("Least privilege check", "Description", "Website", "low"), actor, null, default);
        var version = (await Findings(database).GetAsync(created.Id, default))!.Version;
        var result = await Findings(database).UpdateAssignmentAsync(created.Id,
            new FindingAssignmentUpdate(assignee.UserId, null, version), actor, default);

        Assert.Equal(FindingAssignmentOutcome.Updated, result.Outcome);
        Assert.Equal(2, (await EventsAsync(database, created.Id)).Count);
    }

    [Theory]
    [InlineData("UPDATE finding_audit_events SET action = 'finding_created'")]
    [InlineData("DELETE FROM finding_audit_events")]
    [InlineData("TRUNCATE finding_audit_events")]
    public async Task EvenTheOwnerIsStoppedByTheTrigger(string sql)
    {
        var (_, actor) = await AddUserAsync("pm", "Pat Manager");
        await CreateFindingAsync(actor);
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();

        var error = await Assert.ThrowsAsync<PostgresException>(() => Execute(connection, sql));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        Assert.Contains("append-only", error.MessageText);
    }

    [Fact]
    public async Task TheChainIsIntactAndExposesAChangeMadeBehindTheApplicationsBack()
    {
        var (_, actor) = await AddUserAsync("pm", "Pat Manager");
        var findingId = await CreateFindingAsync(actor);
        Assert.True((await VerifyAsync()).Intact);

        long tampered;
        await using (var database = postgres.CreateContext())
            tampered = (await EventsAsync(database, findingId)).Single().ChainSeq;

        try
        {
            // The owner can get past the trigger; the chain still shows what happened.
            await OwnerMaintenanceAsync($$"""
                UPDATE finding_audit_events
                SET details = jsonb_set(details, '{finding,severity}', '"low"')
                WHERE chain_seq = {{tampered}}
                """);

            var report = await VerifyAsync();
            Assert.False(report.Intact);
            Assert.Equal(tampered, report.FirstBrokenSeq);
            Assert.Contains("changed after it was written", report.Problem);
        }
        finally
        {
            await OwnerMaintenanceAsync("SELECT finding_audit_events_rebuild_chain()");
        }

        Assert.True((await VerifyAsync()).Intact);
    }

    [Fact]
    public async Task ARemovedEventBreaksTheChain()
    {
        var (_, actor) = await AddUserAsync("pm", "Pat Manager");
        await CreateFindingAsync(actor);
        var victim = await CreateFindingAsync(actor);
        await CreateFindingAsync(actor);

        try
        {
            await OwnerMaintenanceAsync($"DELETE FROM finding_audit_events WHERE finding_id = {victim}");
            var report = await VerifyAsync();
            Assert.False(report.Intact);
            Assert.Contains("missing or reordered", report.Problem);
        }
        finally
        {
            await OwnerMaintenanceAsync("SELECT finding_audit_events_rebuild_chain()");
        }
    }

    [Fact]
    public async Task ConcurrentChangesStillFormOneUnbrokenChain()
    {
        var (_, actor) = await AddUserAsync("analyst", "Ana Analyst");
        await Task.WhenAll(Enumerable.Range(0, 8).Select(async index =>
        {
            await using var database = postgres.CreateContext();
            await Findings(database).CreateAsync(
                new NewFinding($"Concurrent {index}", "Description", "Website", "low"), actor, null, default);
        }));

        var report = await VerifyAsync();
        Assert.True(report.Intact, report.Problem);
    }

    [Fact]
    public async Task QueriesFilterAndPageNewestFirst()
    {
        var (pmId, pm) = await AddUserAsync("pm", "Pat Manager");
        var (_, other) = await AddUserAsync("analyst", "Ana Analyst");
        var (_, assignee) = await AddUserAsync("developer", "Dana Developer");
        var findingId = await CreateFindingAsync(other);
        await using (var database = postgres.CreateContext())
        {
            var clock = new FixedClock(Now.AddHours(1));
            await new FindingRepository(database, clock).UpdateAssignmentAsync(findingId,
                new FindingAssignmentUpdate(assignee.UserId, Now.AddDays(3), await VersionAsync(findingId)), pm, default);
        }

        await using var read = postgres.CreateContext();
        var audit = new AuditRepository(read);

        var all = await audit.ListAsync(1, new AuditQuery(FindingId: findingId), default);
        Assert.Equal([AuditActions.AssigneeChanged, AuditActions.DueDateChanged, AuditActions.FindingCreated],
            all.Select(e => e.Action).Order().ToArray());
        Assert.Equal(AuditActions.FindingCreated, all[^1].Action);
        Assert.All(all, e => Assert.Equal("Evidence finding", e.FindingTitle));

        var byPm = await audit.ListAsync(1, new AuditQuery(FindingId: findingId, ActorUserId: pmId), default);
        Assert.Equal(2, byPm.Count);
        var assigned = Assert.Single(await audit.ListAsync(1,
            new AuditQuery(FindingId: findingId, Action: AuditActions.AssigneeChanged), default));
        Assert.Equal("assignedToUserId", assigned.Details!.Value.GetProperty("changes")[0].GetProperty("field").GetString());
        Assert.Single(await audit.ListAsync(1,
            new AuditQuery(FindingId: findingId, To: Now.UtcDateTime.AddMinutes(1)), default));
        Assert.Equal(2, (await audit.ListAsync(1,
            new AuditQuery(FindingId: findingId, From: Now.UtcDateTime.AddMinutes(30)), default)).Count);
        Assert.Empty(await audit.ListAsync(2, new AuditQuery(FindingId: findingId), default));
    }

    private async Task<AuditIntegrityReport> VerifyAsync()
    {
        await using var database = postgres.CreateContext();
        var audit = new AuditRepository(database);
        return await AuditChain.VerifyAsync(audit.ReadChainAsync(default), default);
    }

    private async Task OwnerMaintenanceAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await Execute(connection, "SET LOCAL vms.audit_maintenance = 'on'");
        await Execute(connection, sql);
        await transaction.CommitAsync();
    }

    private async Task EnsureAppLoginAsync()
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await Execute(connection, $"""
            DO $$ BEGIN
                IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = '{AppLogin}') THEN
                    CREATE ROLE {AppLogin} LOGIN PASSWORD '{AppPassword}';
                END IF;
            END $$;
            GRANT vms_app TO {AppLogin};
            """);
    }

    private string AppConnectionString() =>
        new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Username = AppLogin, Password = AppPassword, Pooling = false
        }.ConnectionString;

    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static Task<List<FindingAuditEvent>> EventsAsync(AppDbContext database, int findingId) =>
        database.FindingAuditEvents.AsNoTracking().Where(e => e.FindingId == findingId).OrderBy(e => e.ChainSeq)
            .ToListAsync();

    private static FindingRepository Findings(AppDbContext database) => new(database, new FixedClock(Now));

    private async Task<int> CreateFindingAsync(AuditActor actor)
    {
        await using var database = postgres.CreateContext();
        return (await Findings(database).CreateAsync(
            new NewFinding("Evidence finding", "Description", "Website", "high"), actor, null, default)).Id;
    }

    private async Task<uint> VersionAsync(int findingId)
    {
        await using var database = postgres.CreateContext();
        return (await Findings(database).GetAsync(findingId, default))!.Version;
    }

    private async Task<(int Id, AuditActor Actor)> AddUserAsync(string role, string name)
    {
        await using var database = postgres.CreateContext();
        var user = new User
        {
            OidcIssuer = "https://identity.example.test", OidcSubject = Guid.NewGuid().ToString(),
            DisplayName = name, Role = role, IsActive = true
        };
        database.Users.Add(user);
        await database.SaveChangesAsync();
        return (user.Id, AuditActor.ForUser(user.Id, name, role));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
