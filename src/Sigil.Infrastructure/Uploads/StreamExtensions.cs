using System.Buffers;

namespace Sigil.Infrastructure.Uploads;

internal static class StreamExtensions
{
    /// <summary>Copies a stream of unknown size, such as a compressed one, and stops when it is too large.</summary>
    /// <returns>False if there was more than <paramref name="maxBytes"/>.</returns>
    public static async Task<bool> TryCopyToAsync(this Stream source, Stream destination, long maxBytes, CancellationToken ct)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            long copied = 0;
            while (await source.ReadAsync(buffer, ct) is var read and > 0)
            {
                copied += read;
                if (copied > maxBytes) return false;
                await destination.WriteAsync(buffer.AsMemory(0, read), ct);
            }

            return true;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
