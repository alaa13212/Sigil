using System.Globalization;

namespace Sigil.Application.Models.Releases;

/// <summary>How the sessions of a release went, since its first one that is still stored.</summary>
/// <param name="UnhandledSessions">Sessions with an unhandled error that the application survived. They do not count as crashed.</param>
/// <param name="Users">Users the SDK named. Servers name none.</param>
/// <param name="Adoption">Share of the sessions of the project in the last 24 hours, or <c>null</c> when it had none.</param>
public record SessionHealth(
    long Sessions,
    long CrashedSessions,
    long UnhandledSessions,
    int Users,
    int CrashedUsers,
    decimal? Adoption)
{
    public decimal? CrashFreeSessions => Rate(CrashedSessions, Sessions);
    public decimal? CrashFreeUsers => Rate(CrashedUsers, Users);

    /// <summary>Share without a crash, between 0 and 1.</summary>
    public static decimal? Rate(long crashed, long total) => total > 0 ? 1 - (decimal)crashed / total : null;

    /// <summary>Writes a crash-free rate. It is rounded down, so that 100% means that nothing crashed.</summary>
    public static string Format(decimal? rate) =>
        rate is { } value ? (Math.Floor(value * 10_000) / 100).ToString("0.##", CultureInfo.InvariantCulture) + "%" : "—";

    public static string FormatAdoption(decimal? adoption) => adoption switch
    {
        null => "—",
        > 0 and < 0.01m => "<1%",
        > 0.99m and < 1 => ">99%",
        { } value => (value * 100).ToString("0", CultureInfo.InvariantCulture) + "%",
    };
}

/// <param name="Environment">Empty when the SDK did not name one.</param>
public record EnvironmentHealth(string Environment, SessionHealth Health);

/// <summary>A release that crashes clearly more often than the one before it, in the same environment.</summary>
/// <param name="Environment">Empty when the SDK did not name one.</param>
public record CrashFreeDrop(
    int ProjectId,
    string ProjectName,
    int ReleaseId,
    string Release,
    string Environment,
    decimal CrashFree,
    string PreviousRelease,
    decimal PreviousCrashFree)
{
    /// <summary>Sessions a release needs before its rate says something.</summary>
    public const int MinSessions = 100;

    private const int MinCrashes = 5;

    /// <summary>Smaller drops are not worth a look, however certain they are.</summary>
    private const double MinDrop = 0.0025;

    /// <summary>Standard errors between the rates from which on chance does not explain the drop.</summary>
    private const double MinDeviation = 3;

    public static bool IsClear(long sessions, long crashed, long previousSessions, long previousCrashed)
    {
        if (sessions < MinSessions || previousSessions < MinSessions || crashed < MinCrashes) return false;

        double rate = (double)crashed / sessions;
        double previousRate = (double)previousCrashed / previousSessions;
        double pooled = (double)(crashed + previousCrashed) / (sessions + previousSessions);
        double error = Math.Sqrt(pooled * (1 - pooled) * (1.0 / sessions + 1.0 / previousSessions));
        return rate - previousRate >= MinDrop && rate - previousRate >= MinDeviation * error;
    }
}
