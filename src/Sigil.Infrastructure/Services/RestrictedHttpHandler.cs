using System.Net;
using System.Net.Sockets;

namespace Sigil.Infrastructure.Services;

/// <summary>
/// Creates handlers for identity provider requests. Addresses are checked when connecting, so
/// neither a DNS change nor an endpoint advertised by a provider can reach a blocked address.
/// </summary>
internal static class RestrictedHttpHandler
{
    public static SocketsHttpHandler Create() => new()
    {
        // Redirects could forward a client secret to another host.
        AllowAutoRedirect = false,
        ConnectCallback = ConnectAsync
    };

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);

        if (addresses.Length == 0 || addresses.Any(IdentityProviderDocumentDownloader.IsBlocked))
            throw new HttpRequestException($"The identity provider host '{context.DnsEndPoint.Host}' does not resolve to an allowed address.");

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };

        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
