using Database.Entities;
using Service.Dto;
using Service.Interfaces;

namespace Database.Repositories;

public sealed class PublicReportRepository(AppDbContext database) : IPublicReportRepository
{
    public async Task SubmitAsync(PublicVulnerabilityReport report, CancellationToken cancellationToken)
    {
        database.Findings.Add(new Finding
        {
            Title = report.Title,
            Description = report.Description,
            Asset = new Asset { Name = report.AffectedAsset },
            Severity = report.Severity,
            ReporterEmail = report.ReporterEmail,
            DiscoveryDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Status = "new",
            Source = "external"
        });

        await database.SaveChangesAsync(cancellationToken);
    }
}
