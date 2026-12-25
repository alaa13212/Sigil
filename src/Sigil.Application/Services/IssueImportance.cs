using Sigil.Domain.Enums;

namespace Sigil.Application.Services;

/// <summary>Ranks open issues by how much they matter, without anybody having to judge them.</summary>
public static class IssueImportance
{
    private const double UserWeight = 1.5;
    private const double RegressionBonus = 1.5;

    /// <summary>
    /// The higher, the more important. Severity scales the rest, so that a flood of information does not outrank a crash.
    /// Events and users count by their magnitude, and a user counts more than an event, as one user can cause many.
    /// </summary>
    /// <param name="recentEvents">Events of the last days.</param>
    /// <param name="affectedUsers">Distinct users in those events.</param>
    /// <param name="regressed">Whether the issue came back after it was resolved.</param>
    public static double Score(Severity level, int recentEvents, int affectedUsers, bool regressed) =>
        SeverityWeight(level) *
        (1 + Math.Log10(1 + recentEvents) + UserWeight * Math.Log10(1 + affectedUsers) + (regressed ? RegressionBonus : 0));

    private static double SeverityWeight(Severity level) => level switch
    {
        Severity.Fatal => 2,
        Severity.Error => 1.5,
        Severity.Warning => 0.75,
        Severity.Info => 0.3,
        _ => 0.1,
    };
}
