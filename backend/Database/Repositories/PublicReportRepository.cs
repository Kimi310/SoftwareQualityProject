using Service.Dto;
using Service.Interfaces;

namespace Database.Repositories;

public sealed class PublicReportRepository(IFindingRepository findings) : IPublicReportRepository
{
    public async Task SubmitAsync(PublicVulnerabilityReport report, CancellationToken cancellationToken)
    {
        await findings.CreateAsync(
            new FindingDetails(report.Title, report.Description, report.AffectedAsset, report.Severity),
            reportedByUserId: null, reporterEmail: report.ReporterEmail, cancellationToken);
    }
}
