using System.Globalization;

namespace Sigil.Application.Models.Issues;

/// <summary>What ends the ignoring of an issue, which then opens again. Exactly one of the values is set.</summary>
/// <param name="Time">The moment it ends (UTC).</param>
/// <param name="Events">How many events have to arrive after it was ignored.</param>
/// <param name="Users">How many different users these events have to affect.</param>
/// <param name="Escalates">Whether it ends when the issue becomes clearly more frequent than before.</param>
public record IgnoreUntil(DateTime? Time = null, int? Events = null, int? Users = null, bool Escalates = false)
{
    public const int MaxCount = 100_000;

    /// <summary>Why this cannot be applied, or <c>null</c> when it can.</summary>
    public string? Problem(DateTime now)
    {
        var conditions = (Time.HasValue ? 1 : 0) + (Events.HasValue ? 1 : 0) + (Users.HasValue ? 1 : 0) + (Escalates ? 1 : 0);
        if (conditions != 1)
            return "Ignore an issue until a time, a number of events, a number of users, or until it escalates.";
        if (Time <= now)
            return "The time until which an issue is ignored must be in the future.";
        if ((Events ?? Users ?? 1) is < 1 or > MaxCount)
            return $"The number must be between 1 and {MaxCount.ToString("N0", CultureInfo.InvariantCulture)}.";
        return null;
    }

    /// <summary>Continues a sentence such as "Ignored".</summary>
    public string Describe()
    {
        if (Time is { } time) return string.Create(CultureInfo.InvariantCulture, $"until {time:d MMM yyyy, HH:mm} UTC");
        if (Events is { } events) return events == 1 ? "until the next event" : string.Create(CultureInfo.InvariantCulture, $"until {events:N0} new events");
        if (Users is { } users) return users == 1 ? "until new events affect a user" : string.Create(CultureInfo.InvariantCulture, $"until new events affect {users:N0} users");
        return "until it escalates";
    }
}
