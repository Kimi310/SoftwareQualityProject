using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Service.Dto;
using Service.Rules;

namespace Api.Dto;

/// <summary>Query string of GET /findings. Unknown values are rejected with 400 rather than ignored.</summary>
public sealed class FindingListQuery : IValidatableObject
{
    public const string Unassigned = "unassigned";

    [Range(1, 1000000)]
    [FromQuery(Name = "page")]
    public int Page { get; init; } = 1;

    /// <summary>One of: new, triaged, in progress, remediated, accepted risk.</summary>
    [FromQuery(Name = "status")]
    public string? Status { get; init; }

    /// <summary>One of: critical, high, medium, low.</summary>
    [FromQuery(Name = "severity")]
    public string? Severity { get; init; }

    /// <summary>A user id, or "unassigned".</summary>
    [FromQuery(Name = "assignee")]
    public string? Assignee { get; init; }

    /// <summary>Part of the affected asset's name, ignoring case.</summary>
    [StringLength(200)]
    [FromQuery(Name = "asset")]
    public string? Asset { get; init; }

    /// <summary>Part of the finding's title, ignoring case.</summary>
    [StringLength(200)]
    [FromQuery(Name = "q")]
    public string? Q { get; init; }

    /// <summary>true to leave out remediated and accepted-risk findings.</summary>
    [FromQuery(Name = "open")]
    public bool Open { get; init; }

    /// <summary>true for only open findings whose due date has passed.</summary>
    [FromQuery(Name = "overdue")]
    public bool Overdue { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Status is not null && !FindingStatuses.IsValid(Status))
            yield return new ValidationResult(
                $"Choose one of: {string.Join(", ", FindingStatuses.All)}.", [nameof(Status)]);
        if (Severity is not null && !FindingSeverities.IsValid(Severity))
            yield return new ValidationResult(
                $"Choose one of: {string.Join(", ", FindingSeverities.All)}.", [nameof(Severity)]);
        if (Assignee is not null && Assignee != Unassigned && ParseAssigneeId() is null)
            yield return new ValidationResult("Use a user id or \"unassigned\".", [nameof(Assignee)]);
    }

    public FindingFilter ToFilter() => new(
        Status, Severity, ParseAssigneeId(), Assignee == Unassigned,
        Blank(Asset), Blank(Q), Open, Overdue);

    private int? ParseAssigneeId() =>
        int.TryParse(Assignee, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
