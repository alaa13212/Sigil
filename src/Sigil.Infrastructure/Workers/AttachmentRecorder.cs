using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sigil.Application.Interfaces;
using Sigil.Application.Services;
using Sigil.Infrastructure.Persistence;

namespace Sigil.Infrastructure.Workers;

/// <summary>Stores the files of events one after the other, so that no request waits for the storage.</summary>
internal class AttachmentRecorder(IServiceScopeFactory scopes, IAttachmentLimits limits, ILogger<AttachmentRecorder> logger) : IWorker, IAttachmentRecorder
{
    /// <summary>Files that wait are kept in memory, which has to last while the storage is slow.</summary>
    private const long MaxPendingBytes = 128 * 1024 * 1024;
    private const int Attempts = 3;

    private readonly Channel<(int ProjectId, AttachmentUpload Upload, DateTime ReceivedAt)> _channel =
        Channel.CreateUnbounded<(int, AttachmentUpload, DateTime)>(new UnboundedChannelOptions { SingleReader = true });

    private long _pendingBytes;

    public bool Record(int projectId, AttachmentUpload upload, DateTime receivedAt)
    {
        long size = upload.Content.Length;
        if (size > limits.MaxFileBytes(projectId) || size > limits.MaxTotalBytes(projectId)) return false;

        if (Interlocked.Add(ref _pendingBytes, size) <= MaxPendingBytes)
            return _channel.Writer.TryWrite((projectId, upload, receivedAt));

        Interlocked.Add(ref _pendingBytes, -size);
        logger.LogWarning("Dropped an attachment of project {ProjectId}, as more wait to be stored than fit in memory.", projectId);
        return false;
    }

    public async Task RunAsync(CancellationToken stoppingToken = default)
    {
        await foreach (var (projectId, upload, receivedAt) in _channel.Reader.ReadAllAsync(stoppingToken))
        {
            await StoreAsync(projectId, upload, receivedAt, stoppingToken);
            Interlocked.Add(ref _pendingBytes, -upload.Content.Length);
        }
    }

    private async Task StoreAsync(int projectId, AttachmentUpload upload, DateTime receivedAt, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<AttachmentService>().StoreAsync(projectId, upload, receivedAt, ct);
                return;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "Could not store an attachment of project {ProjectId}, attempt {Attempt}", projectId, attempt);
                if (attempt < Attempts) await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }
    }
}
