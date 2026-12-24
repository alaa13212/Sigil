using System.Text.Json;
using Sigil.Application.Models.Projects;

namespace Sigil.Server.Client.Services;

/// <summary>Reports a sample error to a project the way an SDK would, through its public ingestion endpoint.</summary>
public sealed class TestEventSender(HttpClient http)
{
    /// <exception cref="HttpRequestException">The server did not accept the event.</exception>
    public async Task SendAsync(ProjectDetailResponse project)
    {
        var eventId = Guid.NewGuid().ToString("N");
        var payload = new Dictionary<string, object>
        {
            ["event_id"] = eventId,
            ["timestamp"] = DateTime.UtcNow,
            ["platform"] = "other",
            ["level"] = "error",
            ["environment"] = "test",
            ["tags"] = new Dictionary<string, string> { ["source"] = "sigil-test-event" },
            ["exception"] = new
            {
                values = new[] { new { type = "SigilTestError", value = "This is a test event. You can resolve or ignore it." } },
            },
        };

        // An envelope is a header, an item header and the item, one JSON document per line
        var envelope = string.Join('\n',
            JsonSerializer.Serialize(new { event_id = eventId }),
            JsonSerializer.Serialize(new { type = "event" }),
            JsonSerializer.Serialize(payload));

        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/{project.Id}/envelope");
        request.Content = new StringContent(envelope, System.Text.Encoding.UTF8, "application/x-sentry-envelope");
        request.Headers.TryAddWithoutValidation("X-Sentry-Auth", $"Sentry sentry_key={project.ApiKey}, sentry_version=7");

        using var response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }
}
