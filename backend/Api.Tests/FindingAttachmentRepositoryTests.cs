using System.Security.Cryptography;
using System.Text.Json;
using Database.Entities;
using Database.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Service.Audit;
using Service.Dto;

namespace Api.Tests;

/// <summary>Attachment storage against a real PostgreSQL database: association, audit, limits and isolation.</summary>
[Collection(PostgresCollection.Name)]
public sealed class FindingAttachmentRepositoryTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task MetadataUpgradePreservesEmptyAndNonemptyEvidence()
    {
        // Use a separate database so the shared fixture never needs to migrate backwards.
        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = $"upgrade_{Guid.NewGuid():N}"
        };
        await using var database = new Database.AppDbContext(new DbContextOptionsBuilder<Database.AppDbContext>()
            .UseNpgsql(connection.ConnectionString).Options);
        await database.Database.MigrateAsync("20261209133333_FindingAssignmentConstraints");
        await database.Database.ExecuteSqlRawAsync("""
            INSERT INTO users (id, oidc_issuer, oidc_subject, display_name, role)
                VALUES (1, 'issuer', 'subject', 'Ada', 'analyst');
            INSERT INTO assets (id, name) VALUES (1, 'Website');
            INSERT INTO findings (id, title, description, asset_id, severity, discovery_date, source)
                VALUES (7, 'Evidence', 'Description', 1, 'high', CURRENT_DATE, 'manual');
            INSERT INTO finding_attachments (id, finding_id, file_name, content_type, content, uploaded_by_user_id, created_at)
                VALUES (11, 7, 'empty.txt', 'text/plain', ''::bytea, 1, '2027-01-10 09:00:00+00'),
                       (12, 7, 'scan.bin', NULL, decode('00ff', 'hex'), NULL, NULL);
            """);

        await database.Database.MigrateAsync("20261209165642_FindingAttachmentMetadata");

        var rows = await database.FindingAttachments.OrderBy(a => a.Id).ToListAsync();
        Assert.Equal(2, rows.Count);
        var empty = rows[0];
        Assert.Equal(11, empty.Id);
        Assert.Equal(7, empty.FindingId);
        Assert.Equal("empty.txt", empty.FileName);
        Assert.Equal("text/plain", empty.ContentType);
        Assert.Equal(1, empty.UploadedByUserId);
        Assert.Equal(Now.UtcDateTime, empty.CreatedAt);
        Assert.Empty(empty.Content);
        Assert.Equal(0, empty.SizeBytes);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Array.Empty<byte>())), empty.Sha256);
        var scan = rows[1];
        Assert.Equal(12, scan.Id);
        Assert.Equal("application/octet-stream", scan.ContentType);
        Assert.NotEqual(default, scan.CreatedAt);
        Assert.Equal(new byte[] { 0, 255 }, scan.Content);
        Assert.Equal(2, scan.SizeBytes);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(scan.Content)), scan.Sha256);
    }

    [Fact]
    public async Task UploadsAreStoredWithTheirFindingHashAndAuditRow()
    {
        var uploader = await AddUserAsync("Ada Analyst");
        var findingId = await AddFindingAsync(uploader);
        var attachment = New("scan.txt", AttachmentValidatorTests.Text);

        AttachmentAddResult result;
        await using (var database = postgres.CreateContext())
            result = await Repository(database).AddAsync(findingId, attachment, Actor(uploader), 20, default);

        Assert.Equal(AttachmentAddOutcome.Added, result.Outcome);
        var summary = result.Attachment!;
        Assert.Equal("scan.txt", summary.FileName);
        Assert.Equal(AttachmentValidatorTests.Text.LongLength, summary.SizeBytes);
        Assert.Equal(attachment.Sha256, summary.Sha256);
        Assert.Equal("Ada Analyst", summary.UploadedByName);

        await using (var database = postgres.CreateContext())
        {
            var listed = Assert.Single((await Repository(database).ListAsync(findingId, default))!);
            Assert.Equal(summary, listed);

            var file = await Repository(database).GetFileAsync(findingId, summary.Id, default);
            Assert.Equal(AttachmentValidatorTests.Text, file!.Content);
            Assert.Equal("text/plain; charset=utf-8", file.ContentType);

            var audit = Assert.Single(await database.FindingAuditEvents.AsNoTracking()
                .Where(e => e.FindingId == findingId && e.Action == AuditActions.AttachmentAdded).ToListAsync());
            Assert.Equal(uploader, audit.ActorUserId);
            Assert.Equal("analyst", audit.ActorRole);
            using var details = JsonDocument.Parse(audit.Details!);
            var logged = details.RootElement.GetProperty("attachment");
            Assert.Equal(summary.Id, logged.GetProperty("id").GetInt32());
            Assert.Equal(attachment.Sha256, logged.GetProperty("sha256").GetString());
            // The file's bytes never go into the trail.
            Assert.False(logged.TryGetProperty("content", out _));
        }
    }

    [Fact]
    public async Task AnAttachmentCannotBeReadThroughAnotherFinding()
    {
        var uploader = await AddUserAsync("Ada Analyst");
        var (first, second) = (await AddFindingAsync(uploader), await AddFindingAsync(uploader));

        await using var database = postgres.CreateContext();
        var added = await Repository(database).AddAsync(first, New("a.png", AttachmentValidatorTests.Png), Actor(uploader), 20, default);

        Assert.NotNull(await Repository(database).GetFileAsync(first, added.Attachment!.Id, default));
        Assert.Null(await Repository(database).GetFileAsync(second, added.Attachment.Id, default));
        Assert.Empty((await Repository(database).ListAsync(second, default))!);
    }

    [Fact]
    public async Task MissingFindingsAreReported()
    {
        var uploader = await AddUserAsync("Ada Analyst");
        await using var database = postgres.CreateContext();

        Assert.Null(await Repository(database).ListAsync(int.MaxValue, default));
        var result = await Repository(database).AddAsync(int.MaxValue, New("a.txt", AttachmentValidatorTests.Text),
            Actor(uploader), 20, default);
        Assert.Equal(AttachmentAddOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task ConcurrentUploadsCannotPassThePerFindingLimit()
    {
        var uploader = await AddUserAsync("Ada Analyst");
        var findingId = await AddFindingAsync(uploader);

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(async index =>
        {
            await using var database = postgres.CreateContext();
            return await Repository(database).AddAsync(findingId,
                New($"scan{index}.txt", AttachmentValidatorTests.Text), Actor(uploader), 4, default);
        }));

        Assert.Equal(4, results.Count(r => r.Outcome == AttachmentAddOutcome.Added));
        Assert.Equal(2, results.Count(r => r.Outcome == AttachmentAddOutcome.LimitReached));
        await using var check = postgres.CreateContext();
        Assert.Equal(4, await check.FindingAttachments.CountAsync(a => a.FindingId == findingId));
    }

    [Fact]
    public async Task TheDatabaseRejectsRowsWithoutValidMetadata()
    {
        var uploader = await AddUserAsync("Ada Analyst");
        var findingId = await AddFindingAsync(uploader);
        await using var database = postgres.CreateContext();
        database.FindingAttachments.Add(new FindingAttachment
        {
            FindingId = findingId, FileName = "x.txt", ContentType = "text/plain", Content = [1],
            SizeBytes = 0, Sha256 = "not-a-hash", CreatedAt = Now.UtcDateTime
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => database.SaveChangesAsync());
    }

    private static NewFindingAttachment New(string name, byte[] content) =>
        new(name, name.EndsWith(".png") ? "image/png" : "text/plain; charset=utf-8", content,
            Convert.ToHexStringLower(SHA256.HashData(content)));

    private static AuditActor Actor(int userId) => AuditActor.ForUser(userId, "Ada Analyst", "analyst");

    private static FindingAttachmentRepository Repository(Database.AppDbContext database) =>
        new(database, new FixedClock(Now));

    private async Task<int> AddUserAsync(string name)
    {
        await using var database = postgres.CreateContext();
        var user = new User
        {
            OidcIssuer = "https://identity.example.test", OidcSubject = Guid.NewGuid().ToString(),
            DisplayName = name, Role = "analyst", IsActive = true
        };
        database.Users.Add(user);
        await database.SaveChangesAsync();
        return user.Id;
    }

    private async Task<int> AddFindingAsync(int reporter)
    {
        await using var database = postgres.CreateContext();
        var created = await new FindingRepository(database, new FixedClock(Now)).CreateAsync(
            new NewFinding("Evidence test", "Description", "Website", "high"), Actor(reporter), null, default);
        return created.Id;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
