using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Attachments;
using Sigil.Application.Services;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence;

/// <summary>Keeps the files of events: their content in the file storage, and what they are in the database.</summary>
internal class AttachmentService(SigilDbContext dbContext, IFileStorage storage, IAttachmentLimits limits, IDateTime dateTime, ILogger<AttachmentService> logger) : IAttachmentService
{
    /// <summary>More files than this on one event are not looked at by anybody.</summary>
    internal const int MaxPerEvent = 50;

    /// <summary>An event is stored soon after its files. Without one after this time, it was filtered out or refused.</summary>
    private static readonly TimeSpan WaitForEvent = TimeSpan.FromDays(1);

    private const int DeleteBatchSize = 500;

    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".gif", ".webp"];

    public async Task<List<AttachmentResponse>> GetAttachmentsAsync(long eventId)
    {
        var attachments = await OfEvent(eventId).OrderBy(a => a.Id).ToListAsync();
        return attachments.Select(a => new AttachmentResponse(a.Id, a.Name, a.ContentType, a.Kind, a.Size, IsImage(a))).ToList();
    }

    public async Task<AttachmentContent?> OpenAsync(long eventId, long attachmentId)
    {
        var attachment = await OfEvent(eventId).FirstOrDefaultAsync(a => a.Id == attachmentId);
        if (attachment is null || await storage.OpenAsync(attachment.StorageKey) is not { } content) return null;

        return new AttachmentContent(attachment.Name, attachment.Size, content);
    }

    /// <summary>Stores a file, and deletes the oldest files of the project when it has no room for it.</summary>
    public async Task StoreAsync(int projectId, AttachmentUpload upload, DateTime receivedAt, CancellationToken ct = default)
    {
        if (!await dbContext.Projects.AnyAsync(p => p.Id == projectId, ct)) return;

        var known = await dbContext.EventAttachments
            .Where(a => a.ProjectId == projectId && a.EventId == upload.EventId)
            .Select(a => new { a.Name, a.Size })
            .ToListAsync(ct);
        // The SDK sends an envelope again when it got no answer
        if (known.Count >= MaxPerEvent || known.Any(a => a.Name == upload.Name && a.Size == upload.Content.Length)) return;

        await MakeRoomAsync(projectId, upload.Content.Length, ct);

        var attachment = new EventAttachment
        {
            ProjectId = projectId,
            EventId = upload.EventId,
            Name = upload.Name,
            ContentType = upload.ContentType,
            Kind = upload.Kind,
            Size = upload.Content.Length,
            StorageKey = $"attachments/{projectId}/{Guid.NewGuid():N}",
            ReceivedAt = receivedAt,
        };

        // The row comes first: a row without a file is cleaned up later, but nobody would find a file without a row
        dbContext.EventAttachments.Add(attachment);
        await dbContext.SaveChangesAsync(ct);
        try
        {
            using var content = new MemoryStream(upload.Content, writable: false);
            await storage.SaveAsync(attachment.StorageKey, content, ct);
        }
        catch
        {
            await dbContext.EventAttachments.Where(a => a.Id == attachment.Id).ExecuteDeleteAsync(CancellationToken.None);
            throw;
        }
    }

    /// <summary>Deletes the files of events that are gone, which includes those of deleted issues and projects.</summary>
    public async Task<int> DeleteOrphansAsync(CancellationToken ct = default)
    {
        var cutoff = dateTime.UtcNow - WaitForEvent;
        return await DeleteAsync(a => !dbContext.Projects.Any(p => p.Id == a.ProjectId)
            || (a.ReceivedAt < cutoff
                && !dbContext.Events.Any(e => e.EventId == a.EventId && e.ProjectId == a.ProjectId)
                // The event may still come from an envelope that waits to be digested again
                && !dbContext.RawEnvelopes.Any(r => r.ProjectId == a.ProjectId && r.ReceivedAt == a.ReceivedAt)), ct);
    }

    private async Task MakeRoomAsync(int projectId, long size, CancellationToken ct)
    {
        long excess = await dbContext.EventAttachments.Where(a => a.ProjectId == projectId).SumAsync(a => a.Size, ct) + size - limits.MaxTotalBytes(projectId);
        while (excess > 0)
        {
            var oldest = await dbContext.EventAttachments
                .Where(a => a.ProjectId == projectId)
                .OrderBy(a => a.ReceivedAt).ThenBy(a => a.Id)
                .Take(DeleteBatchSize)
                .ToListAsync(ct);
            if (oldest.Count == 0) return;

            var deleted = new List<EventAttachment>();
            foreach (var attachment in oldest.TakeWhile(_ => excess > 0))
            {
                deleted.Add(attachment);
                excess -= attachment.Size;
            }

            await DeleteAsync(deleted, ct);
        }
    }

    private async Task<int> DeleteAsync(Expression<Func<EventAttachment, bool>> condition, CancellationToken ct)
    {
        var count = 0;
        while (true)
        {
            var batch = await dbContext.EventAttachments.AsNoTracking().Where(condition).OrderBy(a => a.Id).Take(DeleteBatchSize).ToListAsync(ct);
            if (batch.Count == 0) return count;

            await DeleteAsync(batch, ct);
            count += batch.Count;
        }
    }

    private async Task DeleteAsync(IReadOnlyCollection<EventAttachment> attachments, CancellationToken ct)
    {
        // The files go first, so that a failure leaves the rows that lead to them
        await Parallel.ForEachAsync(attachments, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct },
            async (attachment, token) => await storage.DeleteAsync(attachment.StorageKey, token));

        var ids = attachments.Select(a => a.Id).ToList();
        await dbContext.EventAttachments.Where(a => ids.Contains(a.Id)).ExecuteDeleteAsync(ct);
        logger.LogDebug("Deleted {Count} attachments", ids.Count);
    }

    private IQueryable<EventAttachment> OfEvent(long eventId) =>
        from e in dbContext.Events
        where e.Id == eventId
        join a in dbContext.EventAttachments.AsNoTracking() on new { e.ProjectId, e.EventId } equals new { a.ProjectId, a.EventId }
        select a;

    private static bool IsImage(EventAttachment attachment) =>
        ImageExtensions.Contains(Path.GetExtension(attachment.Name), StringComparer.OrdinalIgnoreCase)
        || attachment.ContentType is "image/png" or "image/jpeg" or "image/gif" or "image/webp";
}
