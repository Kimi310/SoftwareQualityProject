using System.Text.Json;
using Database.Entities;
using Microsoft.EntityFrameworkCore;
using Service.Authorization;
using Service.Dto;
using Service.Interfaces;
using Service.Rules;

namespace Database.Repositories;

public sealed class FindingRepository(AppDbContext database, TimeProvider timeProvider) : IFindingRepository
{
    public const string AssigneeChangedAction = "assignee_changed";
    public const string DueDateChangedAction = "due_date_changed";
    public const string AttachmentAddedAction = "attachment_added";

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<FindingSummary> CreateAsync(
        NewFinding details, int? reportedByUserId, string? reporterEmail, CancellationToken cancellationToken)
    {
        var finding = new Finding
        {
            Title = details.Title,
            Description = details.Description,
            Asset = new Asset { Name = details.AffectedAsset },
            Severity = details.Severity,
            ReportedByUserId = reportedByUserId,
            ReporterEmail = reporterEmail,
            DiscoveryDate = DateOnly.FromDateTime(UtcNow),
            Status = FindingStatuses.New,
            Source = reportedByUserId.HasValue ? "internal" : "external"
        };
        database.Findings.Add(finding);
        await database.SaveChangesAsync(cancellationToken);

        return new FindingSummary(finding.Id, finding.Title, finding.Asset.Name, finding.Severity,
            finding.DiscoveryDate, finding.Status, finding.Source,
            AssignedToUserId: null, AssignedToName: null, DueAt: null, IsOverdue: false);
    }

    public async Task<IReadOnlyList<FindingSummary>> ListAsync(
        int page, FindingFilter filter, CancellationToken cancellationToken)
    {
        var now = UtcNow;
        var rows = await ApplyFilter(database.Findings.AsNoTracking(), filter)
            .OrderByDescending(finding => finding.Id)
            .Skip((page - 1) * 50)
            .Take(50)
            .Select(finding => new
            {
                finding.Id, finding.Title, AssetName = finding.Asset.Name, finding.Severity,
                finding.DiscoveryDate, finding.Status, finding.Source, finding.AssignedToUserId,
                AssignedToName = finding.AssignedToUser != null ? finding.AssignedToUser.DisplayName : null,
                finding.DueAt
            })
            .ToListAsync(cancellationToken);

        return rows.Select(row => new FindingSummary(row.Id, row.Title, row.AssetName, row.Severity,
                row.DiscoveryDate, row.Status, row.Source, row.AssignedToUserId, row.AssignedToName, row.DueAt,
                FindingRules.IsOverdue(row.DueAt, row.Status, now)))
            .ToList();
    }

    public async Task<IReadOnlyList<FindingAssignee>> ListAssigneesAsync(CancellationToken cancellationToken) =>
        await database.Users.AsNoTracking()
            .Where(user => user.FindingAssignedToUsers.Any())
            .OrderBy(user => user.DisplayName)
            .Select(user => new FindingAssignee(user.Id, user.DisplayName))
            .ToListAsync(cancellationToken);

    /// <summary>Applies every filter that is set (AND). Text filters are case-insensitive substring matches.</summary>
    private static IQueryable<Finding> ApplyFilter(IQueryable<Finding> findings, FindingFilter filter)
    {
        if (filter.Status is { } status)
            findings = findings.Where(f => f.Status == status);
        if (filter.OpenOnly)
        {
            var closed = FindingStatuses.Closed;
            findings = findings.Where(f => !closed.Contains(f.Status));
        }
        if (filter.Severity is { } severity)
            findings = findings.Where(f => f.Severity == severity);
        if (filter.UnassignedOnly)
            findings = findings.Where(f => f.AssignedToUserId == null);
        else if (filter.AssigneeId is { } assigneeId)
            findings = findings.Where(f => f.AssignedToUserId == assigneeId);
        if (filter.Asset is { } asset)
        {
            var pattern = ContainsPattern(asset);
            findings = findings.Where(f => EF.Functions.ILike(f.Asset.Name, pattern, LikeEscape));
        }
        if (filter.TitleSearch is { } title)
        {
            var pattern = ContainsPattern(title);
            findings = findings.Where(f => EF.Functions.ILike(f.Title, pattern, LikeEscape));
        }
        return findings;
    }

    private const string LikeEscape = @"\";

    /// <summary>A LIKE pattern matching the text literally anywhere: %, _ and \ in user input are escaped.</summary>
    private static string ContainsPattern(string text) =>
        "%" + text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";

    public async Task<FindingDetail?> GetAsync(int id, CancellationToken cancellationToken)
    {
        var finding = await database.Findings.AsNoTracking().Include(f => f.Asset).Include(f => f.AssignedToUser)
            .SingleOrDefaultAsync(f => f.Id == id, cancellationToken);
        return finding is null ? null : ToDetail(finding, UtcNow, finding.AssignedToUser?.DisplayName);
    }

    public async Task<FindingAssignmentResult> UpdateAssignmentAsync(
        int id, FindingAssignmentUpdate update, int actorUserId, CancellationToken cancellationToken)
    {
        // One transaction covers the assignee check, the finding update and its audit rows.
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);

        var finding = await database.Findings.Include(f => f.Asset).Include(f => f.AssignedToUser)
            .SingleOrDefaultAsync(f => f.Id == id, cancellationToken);
        if (finding is null)
            return FindingAssignmentResult.NotFound;

        // The client edited the version it last read; anything newer means someone else got there first.
        if (finding.Version != update.ExpectedVersion)
            return FindingAssignmentResult.Conflict;

        var now = UtcNow;
        var changed = false;
        var displayedAssigneeName = finding.AssignedToUser?.DisplayName;

        if (update.AssignedToUserId is { } assignee && assignee != finding.AssignedToUserId)
        {
            var assigneeName = await LockAssignableUserAsync(assignee, cancellationToken);
            if (assigneeName is null)
                return FindingAssignmentResult.InvalidAssignee;

            AddAuditEvent(finding.Id, actorUserId, AssigneeChangedAction, finding.AssignedToUserId, assignee, now);
            finding.AssignedToUserId = assignee;
            displayedAssigneeName = assigneeName;
            changed = true;
        }

        if (update.DueAt is { } requestedDueAt)
        {
            var dueAt = requestedDueAt.UtcDateTime;
            if (dueAt != finding.DueAt)
            {
                if (!FindingRules.IsValidDueDate(dueAt, finding.DiscoveryDate, now))
                    return FindingAssignmentResult.InvalidDueDate;

                AddAuditEvent(finding.Id, actorUserId, DueDateChangedAction, finding.DueAt, dueAt, now);
                finding.DueAt = dueAt;
                changed = true;
            }
        }

        if (changed)
        {
            finding.UpdatedAt = now;
            try
            {
                // The UPDATE is conditioned on xmin, so a write that raced past the version check above
                // affects no rows and throws; disposing the transaction then rolls back the audit rows too.
                await database.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return FindingAssignmentResult.Conflict;
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return FindingAssignmentResult.Updated(ToDetail(finding, now, displayedAssigneeName));
    }

    public async Task<FindingSummaryStats> GetSummaryStatsAsync(CancellationToken cancellationToken)
    {
        var now = UtcNow;
        var closedStatuses = FindingStatuses.Closed;

        var findings = await database.Findings.AsNoTracking()
            .Where(f => !closedStatuses.Contains(f.Status))
            .Select(f => new { f.Severity, f.Status, f.DueAt })
            .ToListAsync(cancellationToken);

        var bySeverity = findings
            .GroupBy(f => f.Severity.ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.Count());

        var byStatus = findings
            .GroupBy(f => f.Status)
            .ToDictionary(g => g.Key, g => g.Count());

        var overdueCount = findings.Count(f => FindingRules.IsOverdue(f.DueAt, f.Status, now));

        return new FindingSummaryStats(bySeverity, byStatus, overdueCount, findings.Count);
    }

    /// <summary>
    /// Checks the assignee while holding a share lock on their user row until the transaction ends, so a
    /// concurrent deactivation or role change waits for this assignment instead of slipping in between.
    /// Returns the assignee's display name, or null if they cannot be assigned.
    /// </summary>
    private async Task<string?> LockAssignableUserAsync(int userId, CancellationToken cancellationToken)
    {
        // Not composed further, so EF sends this SQL as written (a locking clause cannot sit in a subquery).
        var users = await database.Users
            .FromSql($"SELECT * FROM users WHERE id = {userId} FOR SHARE")
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return users is [{ IsActive: true } user] && ApplicationRoles.Assignable.Contains(user.Role)
            ? user.DisplayName
            : null;
    }

    private void AddAuditEvent(
        int findingId, int actorUserId, string action, object? oldValue, object? newValue, DateTime occurredAt) =>
        database.FindingAuditEvents.Add(NewAuditEvent(findingId, actorUserId, action, oldValue, newValue, occurredAt));

    /// <summary>The one shape every finding audit row has: who did what, with old and new values as JSON.</summary>
    internal static FindingAuditEvent NewAuditEvent(
        int findingId, int actorUserId, string action, object? oldValue, object? newValue, DateTime occurredAt) =>
        new()
        {
            FindingId = findingId,
            ActorUserId = actorUserId,
            Action = action,
            Details = JsonSerializer.Serialize(new { oldValue, newValue }),
            OccurredAt = occurredAt
        };

    // FIND-11: once descriptions are encrypted at rest, this is the single place to decrypt them.
    private static FindingDetail ToDetail(Finding finding, DateTime now, string? assignedToName) =>
        new(finding.Id, finding.Title, finding.Description, finding.Asset.Name, finding.Severity,
            finding.DiscoveryDate, finding.Status, finding.Source, finding.AssignedToUserId, assignedToName, finding.DueAt,
            FindingRules.IsOverdue(finding.DueAt, finding.Status, now), finding.CreatedAt, finding.UpdatedAt,
            finding.Version);
}
