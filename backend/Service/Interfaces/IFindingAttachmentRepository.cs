using Service.Audit;
using Service.Dto;

namespace Service.Interfaces;

public interface IFindingAttachmentRepository
{
    /// <summary>The finding's attachments, newest first, or null when the finding does not exist.</summary>
    Task<IReadOnlyList<FindingAttachmentSummary>?> ListAsync(int findingId, CancellationToken cancellationToken);

    /// <summary>
    /// Stores the file and its audit event in one transaction, under a lock on the finding so two uploads
    /// cannot both slip under the per-finding limit.
    /// </summary>
    Task<AttachmentAddResult> AddAsync(int findingId, NewFindingAttachment attachment, AuditActor uploader,
        int maxAttachmentsPerFinding, CancellationToken cancellationToken);

    /// <summary>The file only if it belongs to that finding, so one finding's URL cannot reach another's files.</summary>
    Task<AttachmentFile?> GetFileAsync(int findingId, int attachmentId, CancellationToken cancellationToken);
}
