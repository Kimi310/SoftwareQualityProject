using Database.Entities;
using Microsoft.EntityFrameworkCore;
using Service.Dto;
using Service.Interfaces;

namespace Database.Repositories;

public sealed class FindingRepository(AppDbContext database) : IFindingRepository
{
    public async Task<FindingSummary> CreateAsync(
        FindingDetails details, int? reportedByUserId, string? reporterEmail, CancellationToken cancellationToken)
    {
        var finding = new Finding
        {
            Title = details.Title,
            Description = details.Description,
            Asset = new Asset { Name = details.AffectedAsset },
            Severity = details.Severity,
            ReportedByUserId = reportedByUserId,
            ReporterEmail = reporterEmail,
            DiscoveryDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Status = "new",
            Source = reportedByUserId.HasValue ? "internal" : "external"
        };
        database.Findings.Add(finding);
        await database.SaveChangesAsync(cancellationToken);

        return new FindingSummary(finding.Id, finding.Title, finding.Asset.Name, finding.Severity,
            finding.DiscoveryDate, finding.Status, finding.Source);
    }

    public async Task<IReadOnlyList<FindingSummary>> ListAsync(int page, CancellationToken cancellationToken) =>
        await database.Findings.AsNoTracking()
            .OrderByDescending(finding => finding.Id)
            .Skip((page - 1) * 50)
            .Take(50)
            .Select(finding => new FindingSummary(finding.Id, finding.Title, finding.Asset.Name,
                finding.Severity, finding.DiscoveryDate, finding.Status, finding.Source))
            .ToListAsync(cancellationToken);
}
