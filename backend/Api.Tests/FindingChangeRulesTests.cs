using Service.Audit;
using Service.Rules;

namespace Api.Tests;

/// <summary>Who may change a finding, and what a status-change reason must look like.</summary>
public sealed class FindingChangeRulesTests
{
    [Theory]
    [InlineData("analyst", 1, null, true)]
    [InlineData("analyst", 1, 2, true)]
    [InlineData("pm", 1, 2, true)]
    [InlineData("developer", 1, 1, true)]
    [InlineData("developer", 1, 2, false)]
    [InlineData("developer", 1, null, false)]
    [InlineData("developer", null, null, false)]
    [InlineData("auditor", 1, 1, false)]
    [InlineData("pending", 1, 1, false)]
    [InlineData(null, 1, 1, false)]
    public void WhoMayChangeAFinding(string? role, int? userId, int? assignee, bool allowed) =>
        Assert.Equal(allowed, FindingPermissions.CanChange(role, userId, assignee));

    [Fact]
    public void OnlyPmsMayAcceptARisk()
    {
        foreach (var status in FindingStatuses.All)
        foreach (var role in new[] { "analyst", "developer", "pm" })
        {
            var expected = status != FindingStatuses.AcceptedRisk || role == "pm";
            Assert.Equal(expected, FindingPermissions.CanSetStatus(role, status));
        }
    }

    [Theory]
    [InlineData("remediated", null, false)]
    [InlineData("accepted risk", null, false)]
    [InlineData("remediated", "Fixed in 2.4.1.", true)]
    [InlineData("triaged", null, true)]
    [InlineData("in progress", "Picked up.", true)]
    [InlineData("remediated", "Line one\nline two\ttabbed", true)]
    [InlineData("remediated", "Fake \u001b[31mred\u001b[0m", false)]
    [InlineData("remediated", "Null\0byte", false)]
    public void ReasonRules(string status, string? reason, bool ok) =>
        Assert.Equal(ok, StatusChangeRules.ReasonProblem(status, reason) is null);

    [Fact]
    public void ReasonsHaveALimit()
    {
        Assert.Null(StatusChangeRules.ReasonProblem("remediated", new string('a', 500)));
        Assert.NotNull(StatusChangeRules.ReasonProblem("remediated", new string('a', 501)));
    }

    [Fact]
    public void AReasonIsAuditedAlongsideTheChange() =>
        Assert.Equal("""{"changes":[{"field":"status","from":"new","to":"remediated"}],"reason":"Patched."}""",
            AuditJson.Serialize(new AuditDetails(
                Changes: [new AuditChange(AuditFields.Status, "new", "remediated")], Reason: "Patched.")));

    [Fact]
    public void DigestsAreSha256OfTheUtf8Text() =>
        Assert.Equal("sha256:2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824",
            AuditJson.Digest("hello"));
}
