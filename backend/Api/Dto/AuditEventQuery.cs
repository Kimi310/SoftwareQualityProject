using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Service.Audit;

namespace Api.Dto;

/// <summary>Filters for GET /audit-events. Unknown actions and an inverted date range are rejected with a 400.</summary>
public sealed class AuditEventQuery : IValidatableObject
{
    [FromQuery(Name = "page")]
    [Range(1, 1_000_000)]
    public int Page { get; init; } = 1;

    [FromQuery(Name = "findingId")]
    [Range(1, int.MaxValue)]
    public int? FindingId { get; init; }

    [FromQuery(Name = "action")]
    [StringLength(64)]
    public string? Action { get; init; }

    [FromQuery(Name = "actorUserId")]
    [Range(1, int.MaxValue)]
    public int? ActorUserId { get; init; }

    [FromQuery(Name = "from")]
    public DateTimeOffset? From { get; init; }

    [FromQuery(Name = "to")]
    public DateTimeOffset? To { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Action is not null && !AuditActions.All.Contains(Action))
            yield return new ValidationResult($"Action must be one of: {string.Join(", ", AuditActions.All)}.",
                [nameof(Action)]);
        if (From is { } from && To is { } to && from > to)
            yield return new ValidationResult("From must not be after To.", [nameof(From), nameof(To)]);
    }

    public AuditQuery ToQuery() =>
        new(FindingId, Action, ActorUserId, From?.UtcDateTime, To?.UtcDateTime);
}
