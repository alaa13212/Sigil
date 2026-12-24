using System.Security.Cryptography;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Auth;

namespace Sigil.Infrastructure.Services;

/// <summary>Keeps the logins of <c>sigil</c> that wait for a decision. A restart ends them, and the user starts again.</summary>
internal class CliLoginStore(IDateTime dateTime)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>Anybody can start a login, so their number is limited.</summary>
    public const int Capacity = 1000;

    // Without vowels no code spells a word, and none of the letters looks like a digit
    private const string CodeLetters = "BCDFGHJKLMNPQRSTVWXZ";
    private const int CodeLength = 8;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Entry> _byDeviceCode = [];

    /// <returns>The codes, or <c>null</c> when the store is full.</returns>
    public (string DeviceCode, string UserCode)? Add(string clientName)
    {
        lock (_lock)
        {
            var now = dateTime.UtcNow;
            foreach (var (code, entry) in _byDeviceCode)
                if (entry.ExpiresAt <= now) _byDeviceCode.Remove(code);
            if (_byDeviceCode.Count >= Capacity) return null;

            string userCode;
            do userCode = RandomNumberGenerator.GetString(CodeLetters, CodeLength);
            while (_byDeviceCode.Values.Any(e => e.UserCode == userCode));

            var deviceCode = RandomNumberGenerator.GetHexString(64, lowercase: true);
            _byDeviceCode[deviceCode] = new Entry(userCode, clientName, now + Lifetime);
            return (deviceCode, Format(userCode));
        }
    }

    public PendingCliLogin? Find(string userCode)
    {
        lock (_lock)
            return FindPending(userCode) is { } entry ? new PendingCliLogin(Format(entry.UserCode), entry.ClientName) : null;
    }

    /// <param name="approvedBy">The user who approved it, or <c>null</c> when it was refused.</param>
    public bool Decide(string userCode, Guid? approvedBy)
    {
        lock (_lock)
        {
            if (FindPending(userCode) is not { } entry) return false;

            entry.Status = approvedBy is null ? CliLoginStatus.Denied : CliLoginStatus.Approved;
            entry.ApprovedBy = approvedBy;
            return true;
        }
    }

    /// <summary>Reads the decision, and forgets the login once there is one.</summary>
    public (CliLoginStatus Status, Guid? ApprovedBy, string ClientName) Take(string deviceCode)
    {
        lock (_lock)
        {
            if (!_byDeviceCode.TryGetValue(deviceCode, out var entry) || entry.ExpiresAt <= dateTime.UtcNow)
                return (CliLoginStatus.Expired, null, "");

            if (entry.Status != CliLoginStatus.Pending) _byDeviceCode.Remove(deviceCode);
            return (entry.Status, entry.ApprovedBy, entry.ClientName);
        }
    }

    private Entry? FindPending(string userCode)
    {
        // Typed by a person, so the case and the dash do not matter
        var code = string.Concat(userCode.Where(char.IsAsciiLetter)).ToUpperInvariant();
        var now = dateTime.UtcNow;
        return _byDeviceCode.Values.FirstOrDefault(e => e.UserCode == code && e.Status == CliLoginStatus.Pending && e.ExpiresAt > now);
    }

    private static string Format(string code) => $"{code[..4]}-{code[4..]}";

    private sealed class Entry(string userCode, string clientName, DateTime expiresAt)
    {
        public string UserCode { get; } = userCode;
        public string ClientName { get; } = clientName;
        public DateTime ExpiresAt { get; } = expiresAt;
        public CliLoginStatus Status { get; set; } = CliLoginStatus.Pending;
        public Guid? ApprovedBy { get; set; }
    }
}
