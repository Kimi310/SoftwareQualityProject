using Service.Audit;
using Service.Dto;

namespace Service.Interfaces;

public interface IFindingRepository
{
    /// <summary>
    /// Creates the finding and its finding_created (or finding_reported, for the public form) audit event in one
    /// transaction. A signed-in actor becomes the reporter; a public reporter leaves only the email on the finding.
    /// </summary>
    Task<FindingSummary> CreateAsync(
        NewFinding finding, AuditActor actor, string? reporterEmail, CancellationToken cancellationToken);

    Task<IReadOnlyList<FindingSummary>> ListAsync(int page, FindingFilter filter, CancellationToken cancellationToken);

    /// <summary>Users who currently own at least one finding, by display name (names the list already shows).</summary>
    Task<IReadOnlyList<FindingAssignee>> ListAssigneesAsync(CancellationToken cancellationToken);

    Task<FindingSummaryStats> GetSummaryStatsAsync(CancellationToken cancellationToken);

    Task<FindingDetail?> GetAsync(int id, CancellationToken cancellationToken);

    /// <summary>
    /// Changes owner and/or due date in one transaction: the assignee is re-checked (active, assignable role)
    /// under a row lock, the finding version must match, and one audit event is written per changed field.
    /// </summary>
    Task<FindingAssignmentResult> UpdateAssignmentAsync(
        int id, FindingAssignmentUpdate update, AuditActor actor, CancellationToken cancellationToken);
}
