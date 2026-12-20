using System.Text.Json;
using Service.Audit;

namespace Api.Tests;

/// <summary>The audit event shapes and the hash chain verifier, without a database.</summary>
public sealed class AuditChainTests
{
    [Fact]
    public void DetailsHaveAFixedShape()
    {
        Assert.Equal("""{"changes":[{"field":"assignedToUserId","to":"7"}]}""",
            AuditJson.Serialize(AuditDetails.Change(AuditFields.AssignedToUserId, null, AuditJson.Value(7))));
        Assert.Equal("""{"attachment":{"id":4,"fileName":"scan.txt","sizeBytes":12,"sha256":"ab"}}""",
            AuditJson.Serialize(new AuditDetails(Attachment: new AuditAttachment(4, "scan.txt", 12, "ab"))));
        Assert.Equal("""{"finding":{"title":"XSS","severity":"high","asset":"Web"}}""",
            AuditJson.Serialize(new AuditDetails(Finding: new AuditFindingSnapshot("XSS", "high", "Web"))));
        Assert.Equal("2027-02-01T10:00:00Z", AuditJson.Value(new DateTime(2027, 2, 1, 10, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void NoDetailShapeCanCarrySecrets()
    {
        string[] forbidden = ["email", "password", "token", "cookie", "secret", "description", "content"];
        var names = new[] { typeof(AuditDetails), typeof(AuditChange), typeof(AuditAttachment), typeof(AuditFindingSnapshot) }
            .SelectMany(type => type.GetProperties())
            .Select(property => JsonNamingPolicy.CamelCase.ConvertName(property.Name));
        Assert.DoesNotContain(names, name => forbidden.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void HashesAreDeterministicAndCoverEveryField()
    {
        var row = Chain(1).Single();
        Assert.Equal(row.RowHash, AuditChain.Hash(row));
        Assert.Matches("^[0-9a-f]{64}$", row.RowHash);

        Assert.NotEqual(row.RowHash, AuditChain.Hash(row with { ActorName = "Someone else" }));
        Assert.NotEqual(row.RowHash, AuditChain.Hash(row with { OccurredAt = row.OccurredAt.AddTicks(10) }));
        Assert.NotEqual(row.RowHash, AuditChain.Hash(row with { Details = row.Details + " " }));
        Assert.NotEqual(row.RowHash, AuditChain.Hash(row with { TraceId = null }));
    }

    [Fact]
    public void ValuesCannotBeShiftedBetweenFields()
    {
        // Without length prefixes, moving the separator would give the same text for both rows.
        var row = Chain(1).Single() with { ActorName = "Pat|pm", ActorRole = null };
        Assert.NotEqual(AuditChain.Hash(row), AuditChain.Hash(row with { ActorName = "Pat", ActorRole = "pm" }));
    }

    [Fact]
    public async Task AnIntactChainVerifies()
    {
        var report = await AuditChain.VerifyAsync(Chain(5).ToAsyncEnumerable(), default);
        Assert.True(report.Intact);
        Assert.Equal(5, report.EventCount);
        Assert.Equal(Chain(5).Last().RowHash, report.HeadHash);
    }

    [Fact]
    public async Task EditsGapsAndReorderingAreFound()
    {
        var edited = await AuditChain.VerifyAsync(Chain(4, tamperSeq: 3).ToAsyncEnumerable(), default);
        Assert.Equal((false, 3L, 2L), (edited.Intact, edited.FirstBrokenSeq!.Value, edited.EventCount));

        var gap = await AuditChain.VerifyAsync(Chain(4).Where(r => r.ChainSeq != 2).ToAsyncEnumerable(), default);
        Assert.Equal(3, gap.FirstBrokenSeq);

        var rows = Chain(3).ToList();
        var relinked = rows.Select((r, i) => i == 2 ? r with { PrevHash = rows[0].RowHash } : r);
        Assert.Equal(3, (await AuditChain.VerifyAsync(relinked.ToAsyncEnumerable(), default)).FirstBrokenSeq);
    }

    /// <summary>A valid chain of <paramref name="count"/> events; optionally one is changed after hashing.</summary>
    internal static IEnumerable<AuditChainRow> Chain(int count, long? tamperSeq = null)
    {
        string? previous = null;
        for (var seq = 1; seq <= count; seq++)
        {
            var row = new AuditChainRow(seq, previous, "", 3, AuditActorTypes.User, 9, "Pat Manager", "pm",
                AuditActions.AssigneeChanged, """{"changes": [{"to": "7", "field": "assignedToUserId"}]}""",
                new DateTime(2027, 1, 5, 9, 0, seq, DateTimeKind.Utc).AddTicks(1230), "4bf92f3577b34da6a3ce929d0e0e4736");
            row = row with { RowHash = AuditChain.Hash(row) };
            previous = row.RowHash;
            yield return seq == tamperSeq ? row with { ActorName = "Someone else" } : row;
        }
    }
}
