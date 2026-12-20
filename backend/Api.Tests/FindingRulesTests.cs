using Service.Rules;

namespace Api.Tests;

public sealed class FindingRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(FindingStatuses.Remediated, -60, SlaState.Closed)]
    [InlineData(FindingStatuses.AcceptedRisk, -60, SlaState.Closed)]
    [InlineData(FindingStatuses.Remediated, null, SlaState.Closed)]
    [InlineData(FindingStatuses.New, null, SlaState.NoDueDate)]
    [InlineData(FindingStatuses.InProgress, null, SlaState.NoDueDate)]
    [InlineData(FindingStatuses.Triaged, -1, SlaState.Overdue)]
    [InlineData(FindingStatuses.New, 0, SlaState.OnTrack)]
    [InlineData(FindingStatuses.InProgress, 60, SlaState.OnTrack)]
    public void EveryFindingHasOneSlaState(string status, int? dueOffsetMinutes, SlaState expected) =>
        Assert.Equal(expected, FindingRules.GetSlaState(
            dueOffsetMinutes is { } offset ? Now.AddMinutes(offset) : null, status, Now));

    [Fact]
    public void OneTickPastTheDueDateIsOverdue()
    {
        Assert.Equal(SlaState.OnTrack, FindingRules.GetSlaState(Now, FindingStatuses.New, Now));
        Assert.Equal(SlaState.Overdue, FindingRules.GetSlaState(Now, FindingStatuses.New, Now.AddTicks(1)));
    }

    [Theory]
    [InlineData(3, 1, 75)]
    [InlineData(199, 1, 99)]
    [InlineData(1, 2, 33)]
    [InlineData(5, 0, 100)]
    [InlineData(0, 4, 0)]
    public void ComplianceIsRoundedDown(int onTrack, int overdue, int expected) =>
        Assert.Equal(expected, FindingRules.CompliancePercent(onTrack, overdue));

    [Fact]
    public void ComplianceIsUnknownWithoutDueDates() =>
        Assert.Null(FindingRules.CompliancePercent(0, 0));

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
    [InlineData("2026-12-09T12:00:01Z", true)]
    [InlineData("2026-12-09T12:00:00Z", false)]
    [InlineData("2026-12-01T00:00:00Z", false)]
    public void DueDateMustBeInTheFuture(string dueAt, bool expected) =>
        Assert.Equal(expected, FindingRules.IsValidDueDate(
            DateTime.Parse(dueAt, null, System.Globalization.DateTimeStyles.AdjustToUniversal),
            new DateOnly(2026, 11, 1), Now));

    [Theory]
    [InlineData("2027-01-31T23:59:59Z", false)]
    [InlineData("2027-02-01T00:00:00Z", true)]
    public void DueDateMustNotPrecedeDiscovery(string dueAt, bool expected) =>
        Assert.Equal(expected, FindingRules.IsValidDueDate(
            DateTime.Parse(dueAt, null, System.Globalization.DateTimeStyles.AdjustToUniversal),
            new DateOnly(2027, 2, 1), Now));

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
