using Service.Rules;

namespace Api.Tests;

public sealed class FindingRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(FindingStatuses.New, -1, true)]
    [InlineData(FindingStatuses.Triaged, -1, true)]
    [InlineData(FindingStatuses.InProgress, -1, true)]
    [InlineData(FindingStatuses.Remediated, -1, false)]
    [InlineData(FindingStatuses.AcceptedRisk, -1, false)]
    [InlineData(FindingStatuses.New, 1, false)]
    [InlineData(FindingStatuses.New, 0, false)]
    public void OverdueMeansPastDueAndStillOpen(string status, int dueOffsetMinutes, bool expected) =>
        Assert.Equal(expected, FindingRules.IsOverdue(Now.AddMinutes(dueOffsetMinutes), status, Now));

    [Fact]
    public void NoDueDateIsNeverOverdue() =>
        Assert.False(FindingRules.IsOverdue(null, FindingStatuses.New, Now));

    [Theory]
    [InlineData("accepted_risk")]
    [InlineData("Remediated")]
    [InlineData("done")]
    public void UnknownSpellingsAreNotValidStatuses(string status) =>
        Assert.False(FindingStatuses.IsValid(status));

    [Fact]
    public void ClosedStatusesAreValidStatuses() =>
        Assert.All(FindingStatuses.Closed, status => Assert.True(FindingStatuses.IsValid(status)));
}
