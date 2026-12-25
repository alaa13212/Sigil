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
        var attributes = Property(root, "attrs");

        string release = Text(attributes, "release") ?? "";
        if (release.Length is 0 or > MaxReleaseLength)
            throw new JsonException("The sessions name no usable release.");

        string environment = Text(attributes, "environment") ?? "";
        if (environment.Length > MaxEnvironmentLength)
            throw new JsonException("The name of the environment is too long.");

        List<SessionUpdate> updates = [];
        if (item.Type == EnvelopeItemTypes.Session)
        {
            string? status = Text(root, "status");
            Add(root,
                started: Property(root, "init").ValueKind == JsonValueKind.True ? 1 : 0,
                crashed: status == "crashed" ? 1 : 0,
                unhandled: status == "unhandled" ? 1 : 0);
        }
        else if (Property(root, "aggregates") is { ValueKind: JsonValueKind.Array } aggregates)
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
                updates.Add(new SessionUpdate(release, environment, Time(session, "started"), Text(session, "did"), started, crashed, unhandled));
        }
    }

    private static JsonElement Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    /// <summary>Reads text without zero characters, as PostgreSQL refuses them.</summary>
    private static string? Text(JsonElement element, string name)
    {
        var value = Property(element, name);
        string? text = value.ValueKind switch
        {
            JsonValueKind.String => Decode(value).Replace("\0", "").Trim(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static string Decode(JsonElement value)
    {
        try
        {
            return value.GetString()!;
        }
        catch (InvalidOperationException ex)
        {
            throw new JsonException("A text is not valid Unicode.", ex);
        }
    }

    private static long Count(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out int count) ? Math.Max(count, 0) : 0;

    private static DateTime Time(JsonElement element, string name)
    {
        var value = Property(element, name);
        if (value.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(Decode(value), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time))
            return time.UtcDateTime;

        // Seconds since 1970, which SDKs may send as well
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double seconds) && seconds is >= 0 and < 253_402_300_800)
            return DateTime.UnixEpoch.AddSeconds(seconds);

        throw new JsonException("A session has no start.");
    }
}
