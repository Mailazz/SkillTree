using System.Collections.Concurrent;

namespace SkillTree.Services;

// Every new password (sign-up, change, reset, new teacher) must pass these rules.
public static class PasswordRules
{
    public const string Hint = "At least 8 characters with a letter, a number and a special character (for example @ # ! $).";

    public static string Check(string password, string email = "")
    {
        password ??= "";
        if (password.Length < 8) return "The password needs at least 8 characters.";
        if (password.Length > 100) return "The password can have at most 100 characters.";
        if (password.Any(char.IsWhiteSpace)) return "The password cannot contain spaces.";
        if (!password.Any(char.IsLetter)) return "The password needs at least one letter.";
        if (!password.Any(char.IsDigit)) return "The password needs at least one number.";
        if (password.All(char.IsLetterOrDigit)) return "The password needs at least one special character, for example @ # ! $.";

        string name = email.Split('@')[0];
        if (name.Length >= 4 && password.Contains(name, StringComparison.OrdinalIgnoreCase))
            return "The password should not contain your email name.";
        return "";
    }
}

// Slows down password guessing: 5 wrong passwords for one email (or 20 from one computer)
// within 15 minutes lock further tries for 15 minutes.
public class LoginGuard
{
    private const int MaxPerEmail = 5;
    private const int MaxPerAddress = 20;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private sealed class Entry
    {
        public int Fails;
        public DateTime First;
        public DateTime? LockedUntil;
    }

    private readonly ConcurrentDictionary<string, Entry> _entries = new();

    private static string EmailKey(string email) => "e:" + email.Trim().ToLowerInvariant();
    private static string AddressKey(string address) => "a:" + address;

    // minutes left on the lock, or 0 when the person may try
    public int MinutesLocked(string email, string address)
    {
        DateTime now = DateTime.UtcNow;
        int left = 0;
        foreach (string key in new[] { EmailKey(email), AddressKey(address) })
        {
            if (_entries.TryGetValue(key, out Entry? e) && e.LockedUntil > now)
                left = Math.Max(left, (int)Math.Ceiling((e.LockedUntil.Value - now).TotalMinutes));
        }
        return left;
    }

    public void Failed(string email, string address)
    {
        Count(EmailKey(email), MaxPerEmail);
        Count(AddressKey(address), MaxPerAddress);
    }

    public void Succeeded(string email) => _entries.TryRemove(EmailKey(email), out _);

    private void Count(string key, int max)
    {
        DateTime now = DateTime.UtcNow;
        Entry e = _entries.GetOrAdd(key, _ => new Entry { First = now });
        lock (e)
        {
            if (now - e.First > Window && !(e.LockedUntil > now))
            {
                e.Fails = 0;
                e.First = now;
                e.LockedUntil = null;
            }
            e.Fails++;
            if (e.Fails >= max) e.LockedUntil = now + Window;
        }
        if (_entries.Count > 10000)
        {
            foreach (var old in _entries.Where(x => now - x.Value.First > Window * 2).Select(x => x.Key).ToList())
                _entries.TryRemove(old, out _);
        }
    }
}
