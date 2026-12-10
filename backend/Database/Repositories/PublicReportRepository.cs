using Service.Audit;
using Service.Dto;
using Service.Interfaces;

namespace Database.Repositories;

public sealed class PublicReportRepository(IFindingRepository findings) : IPublicReportRepository
{
    public async Task SubmitAsync(PublicVulnerabilityReport report, CancellationToken cancellationToken)
    {
        await findings.CreateAsync(
            new NewFinding(report.Title, report.Description, report.AffectedAsset, report.Severity),
            AuditActor.PublicReporter, reporterEmail: report.ReporterEmail, cancellationToken);
    }
}
