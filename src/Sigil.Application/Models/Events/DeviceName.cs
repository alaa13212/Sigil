namespace Sigil.Application.Models.Events;

/// <summary>Names a device from the "device" context of an SDK, which differs between platforms.</summary>
public static class DeviceName
{
    /// <param name="read">Returns a value of the context by its key, or <c>null</c>.</param>
    /// <returns>Such as "Google Pixel 9" or "iPhone17,1", or <c>null</c> when the SDK did not name the device.</returns>
    public static string? From(Func<string, string?> read)
    {
        // "name" comes last: a phone's owner chooses it, and it can hold their own name
        var model = First(read("model"), read("family"), read("name"));
        if (model is null) return null;

        var brand = First(read("brand"), read("manufacturer"));
        return brand is null || model.StartsWith(brand, StringComparison.OrdinalIgnoreCase) ? model : $"{brand} {model}";
    }

    private static string? First(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
}
