using System.Net;

namespace Sigil.Server.Client.Services;

/// <summary>Counts the changes the server refused for lack of permission, so a failure can be explained as one.</summary>
public sealed class RefusalLog
{
    public int Count { get; private set; }

    /// <summary>Reports refused changes to the log. Reads are left out: pages explain those themselves.</summary>
    public sealed class Handler(RefusalLog log) : DelegatingHandler(new HttpClientHandler())
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Forbidden && request.Method != HttpMethod.Get)
                log.Count++;
            return response;
        }
    }
}
