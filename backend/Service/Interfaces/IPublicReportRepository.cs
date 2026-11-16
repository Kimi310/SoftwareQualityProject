using Service.Dto;

namespace Service.Interfaces;

public interface IPublicReportRepository
{
    Task SubmitAsync(PublicVulnerabilityReport report, CancellationToken cancellationToken);
}
