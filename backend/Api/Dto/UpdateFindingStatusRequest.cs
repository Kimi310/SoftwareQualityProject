using System.ComponentModel.DataAnnotations;
using Service.Rules;

namespace Api.Dto;

/// <summary>PATCH body for a finding's status. Closing a finding (remediated, accepted risk) needs a reason.</summary>
public class UpdateFindingStatusRequest : IValidatableObject
{
    [Required]
    public string? Status { get; init; }

    /// <summary>Why the status changed. Up to 500 characters, kept in the audit trail.</summary>
    [StringLength(StatusChangeRules.MaxReasonLength + 100)]
    public string? Reason { get; init; }

    /// <summary>The finding's version from the last read; a stale value is rejected with 409.</summary>
    [Required]
    public uint? Version { get; init; }

    /// <summary>The reason without surrounding whitespace, or null if there is none.</summary>
    public string? TrimmedReason => string.IsNullOrWhiteSpace(Reason) ? null : Reason.Trim();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Status is null)
            yield break;
        if (!FindingStatuses.IsValid(Status))
        {
            yield return new ValidationResult(
                $"Choose one of: {string.Join(", ", FindingStatuses.All)}.", [nameof(Status)]);
            yield break;
        }

        if (StatusChangeRules.ReasonProblem(Status, TrimmedReason) is { } problem)
            yield return new ValidationResult(problem, [nameof(Reason)]);
    }
}
