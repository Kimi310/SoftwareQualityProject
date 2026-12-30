using Service.Rules;

namespace Api.Tests;

public sealed class FindingRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(FindingStatuses.Remediated, -60, SlaState.Closed)]
    [InlineData(FindingStatuses.AcceptedRisk, -60, SlaState.Closed)]
    [InlineData(FindingStatuses.Remediated, null, SlaState.Closed)]
    [InlineData(FindingStatuses.AcceptedRisk, null, SlaState.Closed)]
    [InlineData(FindingStatuses.Remediated, 60, SlaState.Closed)]
    [InlineData(FindingStatuses.AcceptedRisk, 60, SlaState.Closed)]
    [InlineData(FindingStatuses.New, null, SlaState.NoDueDate)]
    [InlineData(FindingStatuses.InProgress, null, SlaState.NoDueDate)]
    [InlineData(FindingStatuses.Triaged, -1, SlaState.Overdue)]
    [InlineData(FindingStatuses.New, 0, SlaState.OnTrack)]
    [InlineData(FindingStatuses.InProgress, 60, SlaState.OnTrack)]
    public void EveryFindingHasOneSlaState(string status, int? dueOffsetMinutes, SlaState expected)
    {
        DateTime? dueAt = dueOffsetMinutes is { } offset ? Now.AddMinutes(offset) : null;

        var result = FindingRules.GetSlaState(dueAt, status, Now);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(-1, SlaState.OnTrack)]
    [InlineData(0, SlaState.OnTrack)]
    [InlineData(1, SlaState.Overdue)]
    public void OverdueStartsOnlyAfterTheDeadline(int ticksAfterDeadline, SlaState expected)
    {
        var dueAt = Now;
        var currentTime = Now.AddTicks(ticksAfterDeadline);

        var result = FindingRules.GetSlaState(dueAt, FindingStatuses.New, currentTime);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(3, 1, 75)]
    [InlineData(199, 1, 99)]
    [InlineData(1, 199, 0)]
    [InlineData(1, 2, 33)]
    [InlineData(2, 1, 66)]
    [InlineData(1, 0, 100)]
    [InlineData(0, 1, 0)]
    public void ComplianceIsRoundedDown(int onTrack, int overdue, int expected)
    {
        var result = FindingRules.CompliancePercent(onTrack, overdue);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void ComplianceIsUnknownWithoutDueDates()
    {
        var result = FindingRules.CompliancePercent(0, 0);

        Assert.Null(result);
    }

    [Theory]
    [InlineData(FindingStatuses.New, -1, true)]
    [InlineData(FindingStatuses.Triaged, -1, true)]
    [InlineData(FindingStatuses.InProgress, -1, true)]
    [InlineData(FindingStatuses.Remediated, -1, false)]
    [InlineData(FindingStatuses.AcceptedRisk, -1, false)]
    [InlineData(FindingStatuses.New, 1, false)]
    [InlineData(FindingStatuses.New, 0, false)]
    public void OverdueMeansPastDueAndStillOpen(string status, int dueOffsetMinutes, bool expected)
    {
        var dueAt = Now.AddMinutes(dueOffsetMinutes);

        var result = FindingRules.IsOverdue(dueAt, status, Now);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void NoDueDateIsNeverOverdue()
    {
        var result = FindingRules.IsOverdue(null, FindingStatuses.New, Now);

        Assert.False(result);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    public void DueDateMustBeInTheFuture(int ticksFromNow, bool expected)
    {
        var dueAt = Now.AddTicks(ticksFromNow);
        var discoveryDate = new DateOnly(2026, 11, 1);

        var result = FindingRules.IsValidDueDate(dueAt, discoveryDate, Now);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public void DueDateMustNotPrecedeDiscovery(int ticksFromDiscovery, bool expected)
    {
        var discoveryDate = new DateOnly(2027, 2, 1);
        var discoveryMidnight = new DateTime(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        var dueAt = discoveryMidnight.AddTicks(ticksFromDiscovery);

        var result = FindingRules.IsValidDueDate(dueAt, discoveryDate, Now);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("accepted_risk")]
    [InlineData("Remediated")]
    [InlineData("done")]
    public void UnknownSpellingsAreNotValidStatuses(string status)
    {
        var result = FindingStatuses.IsValid(status);

        Assert.False(result);
    }

    [Theory]
    [InlineData("remediated")]
    [InlineData("accepted risk")]
    public void ClosedStatusesAreValidStatuses(string status)
    {
        var result = FindingStatuses.IsValid(status);

        Assert.True(result);
    }
}
