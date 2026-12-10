using System.ComponentModel.DataAnnotations;

namespace Api.Dto;

/// <summary>
/// PATCH body for a finding's details. A missing field means "leave unchanged"; at least one is needed. The limits
/// are the same as for creating a finding (CreateFindingRequest).
/// </summary>
public class UpdateFindingDetailsRequest : IValidatableObject
{
    [StringLength(200)]
    public string? Title { get; init; }

    [StringLength(10000)]
    public string? Description { get; init; }

    [StringLength(200)]
    public string? AffectedAsset { get; init; }

    [RegularExpression("^(critical|high|medium|low)$", ErrorMessage = "Choose critical, high, medium, or low.")]
    public string? Severity { get; init; }

    /// <summary>The finding's version from the last read; a stale value is rejected with 409.</summary>
    [Required]
    public uint? Version { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Title is null && Description is null && AffectedAsset is null && Severity is null)
            yield return new ValidationResult("Change at least one of title, description, affectedAsset or severity.",
                [nameof(Title), nameof(Description), nameof(AffectedAsset), nameof(Severity)]);

        // A field that is sent must not be blank: it would erase the value rather than leave it unchanged.
        if (Title is not null && string.IsNullOrWhiteSpace(Title))
            yield return new ValidationResult("The title can't be empty.", [nameof(Title)]);
        if (Description is not null && string.IsNullOrWhiteSpace(Description))
            yield return new ValidationResult("The description can't be empty.", [nameof(Description)]);
        if (AffectedAsset is not null && string.IsNullOrWhiteSpace(AffectedAsset))
            yield return new ValidationResult("The affected asset can't be empty.", [nameof(AffectedAsset)]);
    }
}
