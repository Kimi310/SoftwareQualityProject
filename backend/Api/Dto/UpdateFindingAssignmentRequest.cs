using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Api.Serialization;

namespace Api.Dto;

/// <summary>
/// PATCH body for a finding's owner and due date. A null field means "leave unchanged", so there is no
/// way yet to unassign a finding or clear its due date (known gap against FIND-04).
/// </summary>
public class UpdateFindingAssignmentRequest : IValidatableObject
{
    [Range(1, int.MaxValue)]
    public int? AssignedToUserId { get; init; }

    /// <summary>Must carry an explicit offset or "Z"; a bare local time is rejected rather than guessed.</summary>
    [JsonConverter(typeof(RequiredOffsetDateTimeOffsetConverter))]
    public DateTimeOffset? DueAt { get; init; }

    /// <summary>The finding's version from the last read; a stale value is rejected with 409.</summary>
    [Required]
    public uint? Version { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (AssignedToUserId is null && DueAt is null)
            yield return new ValidationResult("Provide assignedToUserId, dueAt, or both.",
                [nameof(AssignedToUserId), nameof(DueAt)]);
    }
}
