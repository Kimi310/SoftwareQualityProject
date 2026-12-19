using Database.Audit;
using Database.Entities;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Service.Audit;
using Service.Authorization;
using Service.Dto;
using Service.Interfaces;
using Service.Rules;

namespace Database.Repositories;

public sealed class FindingRepository(
    AppDbContext database, TimeProvider timeProvider, ILogger<FindingRepository>? logger = null) : IFindingRepository
{
    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<FindingSummary> CreateAsync(
        NewFinding details, AuditActor actor, string? reporterEmail, CancellationToken cancellationToken)
    {
        var internalReport = actor.Type == AuditActorTypes.User;
        var now = UtcNow;
        var finding = new Finding
        {
            Title = details.Title,
            Description = details.Description,
            Asset = new Asset { Name = details.AffectedAsset },
            Severity = details.Severity,
            ReportedByUserId = actor.UserId,
            ReporterEmail = reporterEmail,
            DiscoveryDate = DateOnly.FromDateTime(now),
            Status = FindingStatuses.New,
            Source = internalReport ? "internal" : "external"
        };

        // The finding and its audit event commit together. The snapshot has no description and no reporter
        // email: the trail records that a finding was created, not its sensitive content.
        await using var transaction = await AuditTrail.BeginAuditedTransactionAsync(database, cancellationToken);
        database.Findings.Add(finding);
        await database.SaveChangesAsync(cancellationToken);
        var auditEvent = AuditTrail.Record(database, finding.Id, actor,
            internalReport ? AuditActions.FindingCreated : AuditActions.FindingReported,
            new AuditDetails(Finding: new AuditFindingSnapshot(finding.Title, finding.Severity, details.AffectedAsset)),
            now);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        AuditTrail.LogRecorded(logger, [auditEvent]);

        return new FindingSummary(finding.Id, finding.Title, finding.Asset.Name, finding.Severity,
            finding.DiscoveryDate, finding.Status, finding.Source,
            AssignedToUserId: null, AssignedToName: null, DueAt: null, IsOverdue: false);
    }

    public async Task<IReadOnlyList<FindingSummary>> ListAsync(
        int page, FindingFilter filter, CancellationToken cancellationToken)
    {
        var now = UtcNow;
        var rows = await ApplyFilter(database.Findings.AsNoTracking(), filter, now)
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
    private static IQueryable<Finding> ApplyFilter(IQueryable<Finding> findings, FindingFilter filter, DateTime now)
    {
        if (filter.OverdueOnly)
            findings = findings.Where(OverdueAt(now));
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

    /// <summary>
    /// FindingRules.GetSlaState's Overdue case as SQL, for filtering in the database. It must match the C# rule
    /// exactly; FindingSlaTests checks the two agree on every kind of finding.
    /// </summary>
    private static Expression<Func<Finding, bool>> OverdueAt(DateTime now)
    {
        var closed = FindingStatuses.Closed;
        return finding => finding.DueAt != null && finding.DueAt < now && !closed.Contains(finding.Status);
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
        int id, FindingAssignmentUpdate update, AuditActor actor, CancellationToken cancellationToken)
    {
        // One transaction covers the assignee check, the finding update and its audit rows.
        await using var transaction = await AuditTrail.BeginAuditedTransactionAsync(database, cancellationToken);

        var finding = await database.Findings.Include(f => f.Asset).Include(f => f.AssignedToUser)
            .SingleOrDefaultAsync(f => f.Id == id, cancellationToken);
        if (finding is null)
            return FindingAssignmentResult.NotFound;

        // The client edited the version it last read; anything newer means someone else got there first.
        if (finding.Version != update.ExpectedVersion)
            return FindingAssignmentResult.Conflict;

        var now = UtcNow;
        var auditEvents = new List<FindingAuditEvent>();
        // Tracked separately: the AssignedToUser navigation is not refreshed when only the foreign key changes.
        var displayedAssigneeName = finding.AssignedToUser?.DisplayName;

        if (update.AssignedToUserId is { } assignee && assignee != finding.AssignedToUserId)
        {
            var assigneeName = await LockAssignableUserAsync(assignee, cancellationToken);
            if (assigneeName is null)
                return FindingAssignmentResult.InvalidAssignee;

            auditEvents.Add(AuditTrail.Record(database, finding.Id, actor, AuditActions.AssigneeChanged,
                AuditDetails.Change(AuditFields.AssignedToUserId,
                    AuditJson.Value(finding.AssignedToUserId), AuditJson.Value(assignee)), now));
            finding.AssignedToUserId = assignee;
            displayedAssigneeName = assigneeName;
        }

        if (update.DueAt is { } requestedDueAt)
        {
            var dueAt = requestedDueAt.UtcDateTime;
            if (dueAt != finding.DueAt)
            {
                if (!FindingRules.IsValidDueDate(dueAt, finding.DiscoveryDate, now))
                    return FindingAssignmentResult.InvalidDueDate;

                auditEvents.Add(AuditTrail.Record(database, finding.Id, actor, AuditActions.DueDateChanged,
                    AuditDetails.Change(AuditFields.DueAt, AuditJson.Value(finding.DueAt), AuditJson.Value(dueAt)), now));
                finding.DueAt = dueAt;
            }
        }

        if (auditEvents.Count > 0)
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
        AuditTrail.LogRecorded(logger, auditEvents);
        return FindingAssignmentResult.Updated(ToDetail(finding, now, displayedAssigneeName));
    }

    public async Task<FindingChangeResult> UpdateStatusAsync(
        int id, FindingStatusUpdate update, AuditActor actor, CancellationToken cancellationToken)
    {
        if (!FindingStatuses.IsValid(update.Status))
            return FindingChangeResult.Invalid(nameof(update.Status), "Choose a valid status.");

        await using var transaction = await AuditTrail.BeginAuditedTransactionAsync(database, cancellationToken);
        var (finding, problem) = await LoadForChangeAsync(id, update.ExpectedVersion, actor, cancellationToken);
        if (finding is null)
            return problem!;

        if (!FindingPermissions.CanSetStatus(actor.Role, update.Status))
            return FindingChangeResult.Forbidden($"role {actor.Role} may not set status {update.Status}");

        // Checked here too, not only in the request DTO, so no caller can close a finding without a reason.
        var reason = string.IsNullOrWhiteSpace(update.Reason) ? null : update.Reason.Trim();
        if (StatusChangeRules.ReasonProblem(update.Status, reason) is { } reasonProblem)
            return FindingChangeResult.Invalid(nameof(update.Reason), reasonProblem);

        var now = UtcNow;
        var auditEvents = new List<FindingAuditEvent>();
        if (finding.Status != update.Status)
        {
            auditEvents.Add(AuditTrail.Record(database, finding.Id, actor, AuditActions.StatusChanged,
                new AuditDetails(Changes: [new AuditChange(AuditFields.Status, finding.Status, update.Status)],
                    Reason: reason), now));
            finding.Status = update.Status;
        }

        return await SaveChangeAsync(finding, auditEvents, transaction, now, cancellationToken);
    }

    public async Task<FindingChangeResult> UpdateDetailsAsync(
        int id, FindingDetailsUpdate update, AuditActor actor, CancellationToken cancellationToken)
    {
        if (update.Severity is { } severity && !FindingSeverities.IsValid(severity))
            return FindingChangeResult.Invalid(nameof(update.Severity), "Choose critical, high, medium, or low.");

        await using var transaction = await AuditTrail.BeginAuditedTransactionAsync(database, cancellationToken);
        var (finding, problem) = await LoadForChangeAsync(id, update.ExpectedVersion, actor, cancellationToken);
        if (finding is null)
            return problem!;

        var changes = new List<AuditChange>();
        if (update.Title is { } title && title != finding.Title)
        {
            changes.Add(new AuditChange(AuditFields.Title, finding.Title, title));
            finding.Title = title;
        }

        if (update.Severity is { } newSeverity && newSeverity != finding.Severity)
        {
            changes.Add(new AuditChange(AuditFields.Severity, finding.Severity, newSeverity));
            finding.Severity = newSeverity;
        }

        if (update.AffectedAsset is { } assetName && assetName != finding.Asset.Name)
        {
            changes.Add(new AuditChange(AuditFields.Asset, finding.Asset.Name, assetName));
            // Assets are shared between findings, so point this finding at the asset with that name (or a new one)
            // instead of renaming the shared asset, which would silently change other findings too.
            finding.Asset = await database.Assets.Where(a => a.Name == assetName).OrderBy(a => a.Id)
                .FirstOrDefaultAsync(cancellationToken) ?? new Asset { Name = assetName };
        }

        if (update.Description is { } description && description != finding.Description)
        {
            // Only hashes: the trail proves the text changed without keeping a copy of exploit details (FIND-11).
            changes.Add(new AuditChange(AuditFields.Description,
                AuditJson.Digest(finding.Description), AuditJson.Digest(description)));
            finding.Description = description;
        }

        var now = UtcNow;
        List<FindingAuditEvent> auditEvents = changes.Count == 0
            ? []
            : [AuditTrail.Record(database, finding.Id, actor, AuditActions.DetailsEdited,
                new AuditDetails(Changes: changes), now)];
        return await SaveChangeAsync(finding, auditEvents, transaction, now, cancellationToken);
    }

    /// <summary>
    /// Loads the finding to change and runs the checks every change shares, in this order: it exists, the actor may
    /// change this finding (checked against the row, inside the transaction), and the client's version is current.
    /// Returns the finding, or null and the problem.
    /// </summary>
    private async Task<(Finding? Finding, FindingChangeResult? Problem)> LoadForChangeAsync(
        int id, uint expectedVersion, AuditActor actor, CancellationToken cancellationToken)
    {
        var finding = await database.Findings.Include(f => f.Asset).Include(f => f.AssignedToUser)
            .SingleOrDefaultAsync(f => f.Id == id, cancellationToken);
        if (finding is null)
            return (null, FindingChangeResult.NotFound);
        if (!FindingPermissions.CanChange(actor.Role, actor.UserId, finding.AssignedToUserId))
            return (null, FindingChangeResult.Forbidden($"role {actor.Role} may not change finding {id}"));
        if (finding.Version != expectedVersion)
            return (null, FindingChangeResult.Conflict);
        return (finding, null);
    }

    /// <summary>
    /// Saves a change and its audit events, then commits. With no events nothing changed, and nothing is written.
    /// The UPDATE is conditioned on xmin, so a write that raced past the version check affects no rows and throws;
    /// disposing the transaction then rolls back the audit rows too.
    /// </summary>
    private async Task<FindingChangeResult> SaveChangeAsync(Finding finding, List<FindingAuditEvent> auditEvents,
        IDbContextTransaction transaction, DateTime now, CancellationToken cancellationToken)
    {
        if (auditEvents.Count > 0)
        {
            finding.UpdatedAt = now;
            try
            {
                await database.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return FindingChangeResult.Conflict;
            }
        }

        await transaction.CommitAsync(cancellationToken);
        AuditTrail.LogRecorded(logger, auditEvents);
        return FindingChangeResult.Updated(ToDetail(finding, now, finding.AssignedToUser?.DisplayName));
    }

    /// <summary>How many of the longest-overdue findings the dashboard lists.</summary>
    private const int MostOverdueShown = 5;

    public async Task<FindingSummaryStats> GetSummaryStatsAsync(CancellationToken cancellationToken)
    {
        var now = UtcNow;
        // One snapshot for both queries, so the overdue list and the counts can't disagree mid-change.
        await using var snapshot = await database.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.RepeatableRead, cancellationToken);

        // PostgreSQL returns one row per status/severity pair, regardless of the number of findings.
        var groups = await database.Findings.AsNoTracking()
            .GroupBy(f => new { f.Status, f.Severity })
            .Select(g => new
            {
                g.Key.Status, g.Key.Severity,
                Total = g.Count(),
                Overdue = g.Count(f => f.DueAt < now),
                NoDueDate = g.Count(f => f.DueAt == null)
            })
            .ToListAsync(cancellationToken);

        var mostOverdue = await database.Findings.AsNoTracking()
            .Where(OverdueAt(now))
            .OrderBy(f => f.DueAt).ThenBy(f => f.Id)
            .Take(MostOverdueShown)
            .Select(f => new OverdueFinding(f.Id, f.Title, f.Severity, f.DueAt!.Value,
                f.AssignedToUser != null ? f.AssignedToUser.DisplayName : null))
            .ToListAsync(cancellationToken);
        await snapshot.CommitAsync(cancellationToken);

        var open = groups.Where(g => !FindingStatuses.IsClosed(g.Status)).ToList();
        var totalOpen = open.Sum(g => g.Total);
        var overdue = open.Sum(g => g.Overdue);
        var noDueDate = open.Sum(g => g.NoDueDate);
        var onTrack = totalOpen - overdue - noDueDate;

        return new FindingSummaryStats(
            BySeverity: SumBy(open, g => g.Severity.ToLowerInvariant(), g => g.Total),
            ByStatus: SumBy(open, g => g.Status, g => g.Total),
            AllByStatus: SumBy(groups, g => g.Status, g => g.Total),
            Total: groups.Sum(g => g.Total),
            TotalOpen: totalOpen,
            Sla: new SlaSummary(onTrack, overdue, noDueDate, FindingRules.CompliancePercent(onTrack, overdue)),
            OverdueBySeverity: SumBy(open.Where(g => g.Overdue > 0), g => g.Severity.ToLowerInvariant(), g => g.Overdue),
            MostOverdue: mostOverdue);
    }

    private static Dictionary<string, int> SumBy<T>(IEnumerable<T> items, Func<T, string> key, Func<T, int> count) =>
        items.GroupBy(key).ToDictionary(group => group.Key, group => group.Sum(count));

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

    // FIND-11: once descriptions are encrypted at rest, this is the single place to decrypt them.
    private static FindingDetail ToDetail(Finding finding, DateTime now, string? assignedToName) =>
        new(finding.Id, finding.Title, finding.Description, finding.Asset.Name, finding.Severity,
            finding.DiscoveryDate, finding.Status, finding.Source, finding.AssignedToUserId, assignedToName, finding.DueAt,
            FindingRules.IsOverdue(finding.DueAt, finding.Status, now), finding.CreatedAt, finding.UpdatedAt,
            finding.Version);
}
