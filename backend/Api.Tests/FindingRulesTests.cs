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
