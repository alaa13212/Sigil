using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Sigil.Domain.Entities;
using Sigil.Domain.Interfaces;

namespace Sigil.Application.Services;

public class MessageNormalizer : IMessageNormalizer
{
    private static readonly ConcurrentDictionary<string, Regex> CompiledPatternsCache = [];
    
    public string NormalizeMessage(IReadOnlyCollection<TextNormalizationRule> rules, string message)
    {
        return rules.Where(rule => rule.Enabled).Aggregate(message, (current, rule) => GetCompiledPattern(rule).Replace(current, rule.Replacement));
    }

    private static Regex GetCompiledPattern(TextNormalizationRule rule) =>
        CompiledPatternsCache.GetOrAdd(rule.Pattern, pattern => new Regex(pattern, RegexOptions.Compiled));
}
