namespace Sigil.Application.Services;

/// <summary>Ids that SDKs give to events: 32 digits, which the native SDK writes with dashes.</summary>
public static class SentryEventId
{
    /// <summary>Removes the dashes, so that one event has one id wherever it is written.</summary>
    public static string Normalize(string id) => Guid.TryParse(id, out var guid) ? guid.ToString("N") : id;
}
