using System.Text.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Scrubbing;
using Sigil.Application.Services.Scrubbing;
using Sigil.Domain;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence;

internal class ProjectScrubbingService(IProjectConfigEditorService configEditor) : IProjectScrubbingService
{
    private const int MaxEntries = 100;
    private const int MaxLength = 500;

    public async Task<ScrubbingSettings> GetAsync(int projectId) =>
        Parse((await configEditor.GetAllAsync(projectId)).GetValueOrDefault(ProjectConfigKeys.Scrubbing));

    public async Task<ScrubbingSettings> SetAsync(int projectId, ScrubbingSettings settings)
    {
        settings = new ScrubbingSettings(settings.UseDefaults, Clean(settings.Fields), Clean(settings.KeepFields), Clean(settings.Patterns));

        if (settings.Fields.Concat(settings.KeepFields).FirstOrDefault(f => !f.Any(char.IsLetterOrDigit)) is { } field)
            throw new InvalidOperationException($"“{field}” is not the name of a field.");
        if (settings.KeepFields.FirstOrDefault(f => f.Contains('*')) is { } wildcard)
            throw new InvalidOperationException($"“{wildcard}” cannot be kept, as only full names can.");
        foreach (string pattern in settings.Patterns)
        {
            if (!EventScrubber.TryCreatePattern(pattern, out _, out var problem))
                throw new InvalidOperationException($"The pattern “{pattern}” cannot be used: {problem}.");
        }

        string value = JsonSerializer.Serialize(settings, JsonSerializerOptions.Web);
        if (value.Length > ProjectConfig.MaxValueLength)
            throw new InvalidOperationException("The entries are too long together.");

        await configEditor.SetAsync(projectId, ProjectConfigKeys.Scrubbing, value);
        return settings;
    }

    /// <summary>Reads stored settings. Without any, or with some that cannot be read, the defaults apply.</summary>
    public static ScrubbingSettings Parse(string? value)
    {
        if (value is null) return ScrubbingSettings.Default;

        try
        {
            return JsonSerializer.Deserialize<ScrubbingSettings>(value, JsonSerializerOptions.Web) is { Fields: not null, KeepFields: not null, Patterns: not null } settings
                ? settings
                : ScrubbingSettings.Default;
        }
        catch (JsonException)
        {
            return ScrubbingSettings.Default;
        }
    }

    private static List<string> Clean(IReadOnlyList<string>? entries)
    {
        var cleaned = (entries ?? []).Select(e => e.Trim()).Where(e => e.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (cleaned.Count > MaxEntries) throw new InvalidOperationException($"A list can have at most {MaxEntries} entries.");
        if (cleaned.Any(e => e.Length > MaxLength)) throw new InvalidOperationException($"An entry can have at most {MaxLength} characters.");
        return cleaned;
    }
}
