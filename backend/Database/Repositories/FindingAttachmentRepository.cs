using Database.Audit;
using Database.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Service.Audit;
using Service.Dto;
using Service.Interfaces;

namespace Database.Repositories;

public sealed class FindingAttachmentRepository(
    AppDbContext database, TimeProvider timeProvider, ILogger<FindingAttachmentRepository>? logger = null)
    : IFindingAttachmentRepository
{
    public async Task<IReadOnlyList<FindingAttachmentSummary>?> ListAsync(
        int findingId, CancellationToken cancellationToken)
    {
        if (!await database.Findings.AnyAsync(f => f.Id == findingId, cancellationToken))
            return null;

        // Projected, so the file bytes are never read for a list.
        return await database.FindingAttachments.AsNoTracking()
            .Where(a => a.FindingId == findingId)
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
            .Select(a => new FindingAttachmentSummary(a.Id, a.FileName, a.ContentType, a.SizeBytes, a.Sha256,
                a.UploadedByUser == null ? null : a.UploadedByUser.DisplayName, a.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<AttachmentAddResult> AddAsync(int findingId, NewFindingAttachment attachment,
        AuditActor uploader, int maxAttachmentsPerFinding, CancellationToken cancellationToken)
    {
        var uploadedByUserId = uploader.UserId
            ?? throw new ArgumentException("Only signed-in users can attach evidence.", nameof(uploader));

        await using var transaction = await AuditTrail.BeginAuditedTransactionAsync(database, cancellationToken);

        // Lock the finding row until commit: concurrent uploads to the same finding queue here, so the count
        // below is exact. A row lock does not change xmin, so the finding's version is untouched.
        // Not composed further, so EF sends this SQL as written (a locking clause cannot sit in a subquery).
        var locked = await database.Findings
            .FromSql($"SELECT *, xmin FROM findings WHERE id = {findingId} FOR UPDATE")
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (locked.Count == 0)
            return AttachmentAddResult.NotFound;

        var existing = await database.FindingAttachments.CountAsync(a => a.FindingId == findingId, cancellationToken);
        if (existing >= maxAttachmentsPerFinding)
            return AttachmentAddResult.LimitReached;

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var entity = new FindingAttachment
        {
            FindingId = findingId,
            FileName = attachment.FileName,
            ContentType = attachment.ContentType,
            Content = attachment.Content,
            SizeBytes = attachment.Content.LongLength,
            Sha256 = attachment.Sha256,
            UploadedByUserId = uploadedByUserId,
            CreatedAt = now
        };
        database.FindingAttachments.Add(entity);
        await database.SaveChangesAsync(cancellationToken);

        // Saved second, inside the same transaction, so the event can name the stored attachment's id.
        var auditEvent = AuditTrail.Record(database, findingId, uploader, AuditActions.AttachmentAdded,
            new AuditDetails(Attachment: new AuditAttachment(entity.Id, entity.FileName, entity.SizeBytes, entity.Sha256)),
            now);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        AuditTrail.LogRecorded(logger, [auditEvent]);

        // Read from the users table, like ListAsync, so the response always matches what the list shows.
        var uploaderName = await database.Users.AsNoTracking()
            .Where(u => u.Id == uploadedByUserId).Select(u => u.DisplayName)
            .SingleOrDefaultAsync(cancellationToken);
        return AttachmentAddResult.Added(new FindingAttachmentSummary(entity.Id, entity.FileName, entity.ContentType,
            entity.SizeBytes, entity.Sha256, uploaderName, entity.CreatedAt));
    }

    public Task<AttachmentFile?> GetFileAsync(int findingId, int attachmentId, CancellationToken cancellationToken) =>
        database.FindingAttachments.AsNoTracking()
            .Where(a => a.Id == attachmentId && a.FindingId == findingId)
            .Select(a => new AttachmentFile(a.FileName, a.ContentType, a.Content))
            .SingleOrDefaultAsync(cancellationToken);
}
