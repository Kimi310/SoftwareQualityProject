using Service.Dto;

namespace Service.Interfaces;

public interface IFindingRepository
{
    Task<FindingSummary> CreateAsync(
        FindingDetails finding, int? reportedByUserId, string? reporterEmail, CancellationToken cancellationToken);

    Task<IReadOnlyList<FindingSummary>> ListAsync(int page, CancellationToken cancellationToken);

    Task<FindingSummaryStats> GetSummaryStatsAsync(CancellationToken cancellationToken);
}