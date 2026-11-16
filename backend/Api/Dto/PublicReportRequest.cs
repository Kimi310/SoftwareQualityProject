using System.ComponentModel.DataAnnotations;

namespace Api.Dto;

public sealed class PublicReportRequest
{
    [Required, StringLength(200)]
    public string Title { get; init; } = "";

    [Required, StringLength(10000)]
    public string Description { get; init; } = "";

    [Required, StringLength(200)]
    public string AffectedAsset { get; init; } = "";

    [Required, RegularExpression("^(critical|high|medium|low)$",
        ErrorMessage = "Choose critical, high, medium, or low.")]
    public string Severity { get; init; } = "";

    [Required, StringLength(254), EmailAddress]
    public string ReporterEmail { get; init; } = "";
}
