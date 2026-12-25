using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Sigil.Application.Services;

/// <summary>A file of a crash report.</summary>
/// <param name="Field">Name of the form field it was sent in.</param>
public sealed record MinidumpUploadFile(string Field, string FileName, string? ContentType, ReadOnlyMemory<byte> Content);

/// <summary>
/// Reads the crash reports that Crashpad and Breakpad send as a form: the memory of the process, files, and what the SDK
/// knew about the event. They become an envelope, as if an SDK had sent them.
/// </summary>
public static class MinidumpUpload
{
    public const string MinidumpField = "upload_file_minidump";
    public const string EventField = "sentry";

    private const string EventFile = "__sentry-event";
    private const string BreadcrumbsFile = "__sentry-breadcrumb";
    private const int MaxBreadcrumbs = 100;

    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <param name="files">Files of the form.</param>
    /// <param name="eventJson">Event as JSON, which an application can add itself.</param>
    /// <returns>The envelope, or <c>null</c> when there is no crash in the form.</returns>
    public static Envelope? Read(IReadOnlyList<MinidumpUploadFile> files, string? eventJson, DateTime receivedAt)
    {
        var minidump = files.FirstOrDefault(f => f.Field == MinidumpField);
        if (minidump is null || !minidump.Content.Span.StartsWith("MDMP"u8)) return null;

        var @event = files.Where(f => f.Field == EventFile).SelectMany(f => MessagePackReader.ReadAll(f.Content.Span)).OfType<JsonObject>().FirstOrDefault() ?? [];
        foreach (var (name, value) in ReadObject(eventJson))
            @event[name] = value?.DeepClone();

        string eventId = @event["event_id"] is JsonValue id && Guid.TryParse(id.ToString(), out var guid) ? guid.ToString("N") : Guid.NewGuid().ToString("N");
        @event["event_id"] = eventId;
        @event["timestamp"] ??= receivedAt;
        AddBreadcrumbs(@event, files);

        List<EnvelopeItem> items = [new(EnvelopeItemTypes.Event, ToBytes(@event))];
        items.AddRange(files.Where(f => f.Field != EventFile && !f.Field.StartsWith(BreadcrumbsFile, StringComparison.Ordinal))
            .Select(f => new EnvelopeItem(EnvelopeItemTypes.Attachment, f.Content)
            {
                FileName = f == minidump && !Path.HasExtension(f.FileName) ? "minidump.dmp" : f.FileName,
                ContentType = f.ContentType,
                AttachmentType = f == minidump ? MinidumpEvent.AttachmentType : null,
            }));
        return new Envelope(ToBytes(new JsonObject { ["event_id"] = eventId }), items);
    }

    /// <summary>The SDK writes them to two files in turns, so that one of them is always whole.</summary>
    private static void AddBreadcrumbs(JsonObject @event, IReadOnlyList<MinidumpUploadFile> files)
    {
        var breadcrumbs = files.Where(f => f.Field.StartsWith(BreadcrumbsFile, StringComparison.Ordinal))
            .SelectMany(f => MessagePackReader.ReadAll(f.Content.Span)).OfType<JsonObject>()
            .OrderBy(b => b["timestamp"]?.ToString(), StringComparer.Ordinal).TakeLast(MaxBreadcrumbs).ToList();
        if (breadcrumbs.Count > 0) @event["breadcrumbs"] = new JsonArray([.. breadcrumbs]);
    }

    private static JsonObject ReadObject(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? [] : JsonNode.Parse(json) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            // The crash is worth more than what was said about it
            return [];
        }
    }

    private static byte[] ToBytes(JsonObject node) => Encoding.UTF8.GetBytes(node.ToJsonString(Compact));
}
