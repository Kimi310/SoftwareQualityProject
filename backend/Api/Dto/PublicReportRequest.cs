using System.ComponentModel.DataAnnotations;

namespace Api.Dto;

public sealed class PublicReportRequest : CreateFindingRequest
{
    [Required, StringLength(254), EmailAddress]
    public string ReporterEmail { get; init; } = "";
}
