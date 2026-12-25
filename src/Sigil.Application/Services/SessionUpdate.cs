using System.Globalization;
using System.Text.Json;

namespace Sigil.Application.Services;

/// <summary>What one part of a <c>session</c> or <c>sessions</c> item adds to the totals of a release.</summary>
/// <param name="Environment">Empty when the SDK did not name one.</param>
/// <param name="UserId">Id of the user or the installation, when the SDK knows one.</param>
/// <param name="Started">Sessions that started. An update of a session that was reported before adds none.</param>
/// <param name="Crashed">Sessions that ended with a crash.</param>
/// <param name="Unhandled">Sessions with an unhandled error that the application survived.</param>
public sealed record SessionUpdate(
    string Release,
    string Environment,
    DateTime StartedAt,
    string? UserId,
    long Started,
    long Crashed,
    long Unhandled)
{
    public const int MaxReleaseLength = 200;
    public const int MaxEnvironmentLength = 200;

    /// <summary>Reads what an item reports. Updates that change no total are left out.</summary>
    /// <exception cref="JsonException">The payload is not a session, or it names no usable release.</exception>
    public static IReadOnlyList<SessionUpdate> Read(EnvelopeItem item)
    {
        using var document = JsonDocument.Parse(item.Payload);
        var root = document.RootElement;
        var attributes = root.Property("attrs");

        string release = attributes.Text("release") ?? "";
        if (release.Length is 0 or > MaxReleaseLength)
            throw new JsonException("The sessions name no usable release.");

        string environment = attributes.Text("environment") ?? "";
        if (environment.Length > MaxEnvironmentLength)
            throw new JsonException("The name of the environment is too long.");

        List<SessionUpdate> updates = [];
        if (item.Type == EnvelopeItemTypes.Session)
        {
            string? status = root.Text("status");
            Add(root,
                started: root.Property("init").ValueKind == JsonValueKind.True ? 1 : 0,
                crashed: status == "crashed" ? 1 : 0,
                unhandled: status == "unhandled" ? 1 : 0);
        }
        else if (root.Property("aggregates") is { ValueKind: JsonValueKind.Array } aggregates)
        {
            foreach (var aggregate in aggregates.EnumerateArray())
            {
                long crashed = Count(aggregate, "crashed");
                long unhandled = Count(aggregate, "unhandled");
                Add(aggregate, Count(aggregate, "exited") + Count(aggregate, "errored") + Count(aggregate, "abnormal") + crashed + unhandled, crashed, unhandled);
            }
        }

        return updates;

        void Add(JsonElement session, long started, long crashed, long unhandled)
        {
            if (started + crashed + unhandled > 0)
                updates.Add(new SessionUpdate(release, environment, Time(session, "started"), session.Text("did"), started, crashed, unhandled));
        }
    }

    private static long Count(JsonElement element, string name) =>
        element.Property(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out int count) ? Math.Max(count, 0) : 0;

    private static DateTime Time(JsonElement element, string name)
    {
        var value = element.Property(name);
        if (value.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(value.Decode(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time))
            return time.UtcDateTime;

        // Seconds since 1970, which SDKs may send as well
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double seconds) && seconds is >= 0 and < 253_402_300_800)
            return DateTime.UnixEpoch.AddSeconds(seconds);

        throw new JsonException("A session has no start.");
    }
}
