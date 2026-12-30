using Service.Rules;

namespace Api.Tests;

/// <summary>Who may change a finding, and what a status-change reason must look like.</summary>
public sealed class FindingChangeRulesTests
{
    [Theory]
    [InlineData("analyst", 1, null, true)]
    [InlineData("analyst", 1, 2, true)]
    [InlineData("pm", 1, null, true)]
    [InlineData("pm", 1, 2, true)]
    [InlineData("developer", 1, 1, true)]
    [InlineData("developer", 1, 2, false)]
    [InlineData("developer", 1, null, false)]
    [InlineData("developer", null, 1, false)]
    [InlineData("developer", null, null, false)]
    [InlineData("auditor", 1, 1, false)]
    [InlineData("pending", 1, 1, false)]
    [InlineData(null, 1, 1, false)]
    [InlineData("unknown", 1, 1, false)]
    public void WhoMayChangeAFinding(string? role, int? userId, int? assignee, bool expected)
    {
        var result = FindingPermissions.CanChange(role, userId, assignee);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("analyst", false)]
    [InlineData("developer", false)]
    [InlineData("pm", true)]
    public void OnlyPmsMayAcceptARisk(string role, bool expected)
    {
        var result = FindingPermissions.CanSetStatus(role, "accepted risk");

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("analyst", "new")]
    [InlineData("analyst", "triaged")]
    [InlineData("analyst", "in progress")]
    [InlineData("analyst", "remediated")]
    [InlineData("developer", "new")]
    [InlineData("developer", "triaged")]
    [InlineData("developer", "in progress")]
    [InlineData("developer", "remediated")]
    [InlineData("pm", "new")]
    [InlineData("pm", "triaged")]
    [InlineData("pm", "in progress")]
    [InlineData("pm", "remediated")]
    public void OtherStatusesDoNotRequirePmApproval(string role, string status)
    {
        var result = FindingPermissions.CanSetStatus(role, status);

        Assert.True(result);
    }

    [Theory]
    [InlineData("remediated", null, "Give a reason for closing this finding.")]
    [InlineData("accepted risk", null, "Give a reason for closing this finding.")]
    [InlineData("remediated", "Fixed in 2.4.1.", null)]
    [InlineData("triaged", null, null)]
    [InlineData("in progress", "Picked up.", null)]
    [InlineData("remediated", "Line one\nline two\ttabbed", null)]
    [InlineData("remediated", "Fake \u001b[31mred\u001b[0m", "The reason can't contain control characters.")]
    [InlineData("remediated", "Null\0byte", "The reason can't contain control characters.")]
    public void ReasonsAreValidatedForTheRequestedStatus(string status, string? reason, string? expectedProblem)
    {
        var result = StatusChangeRules.ReasonProblem(status, reason);

        Assert.Equal(expectedProblem, result);
    }

    [Theory]
    [InlineData(500, null)]
    [InlineData(501, "The reason can be at most 500 characters.")]
    public void ReasonsHaveALimit(int length, string? expectedProblem)
    {
        var reason = new string('a', length);

        var result = StatusChangeRules.ReasonProblem("remediated", reason);

        Assert.Equal(expectedProblem, result);
    }
}
