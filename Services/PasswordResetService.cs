using System.Collections.Concurrent;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;

namespace SkillTree.Services;

// "Forgot password": sends a 6-digit code by email and checks it.
// - the code works for 15 minutes and only once
// - only a hash of the code is kept in memory, never the code itself
// - 5 wrong tries end the code
// - one new code per minute per email, at most 5 per hour per email and 15 per hour per computer
// The Gmail address and its App Password are user-secrets (Smtp:User, Smtp:Password), never in the code.
public class PasswordResetService
{
    private static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private const int MaxTries = 5;
    private const int MaxPerEmail = 5;
    private const int MaxPerAddress = 15;

    private sealed class Pending
    {
        public byte[] CodeHash = Array.Empty<byte>();
        public DateTime Expires;
        public int Tries;
    }

    private readonly ConcurrentDictionary<string, Pending> _codes = new();
    private readonly Dictionary<string, List<DateTime>> _sends = new();
    private readonly object _gate = new();
    private readonly string _user;
    private readonly string _password;
    private readonly ILogger<PasswordResetService> _log;

    public PasswordResetService(IConfiguration config, ILogger<PasswordResetService> log)
    {
        _user = (config["Smtp:User"] ?? "").Trim();
        _password = (config["Smtp:Password"] ?? "").Replace(" ", "");
        _log = log;
    }

    public bool IsReady => _user.Contains('@') && _password.Length >= 16;

    private static string Key(string email) => email.Trim().ToLowerInvariant();

    private static byte[] HashOf(string code) => SHA256.HashData(Encoding.UTF8.GetBytes(code));

    // "" when a new code may be sent now, otherwise the message to show
    public string TryStartSend(string email, string address)
    {
        DateTime now = DateTime.UtcNow;
        lock (_gate)
        {
            List<DateTime> byEmail = Recent("e:" + Key(email), now);
            List<DateTime> byAddress = Recent("a:" + address, now);

            if (byEmail.Count > 0 && now - byEmail[^1] < Cooldown)
                return "Please wait a minute before asking for another code.";
            if (byEmail.Count >= MaxPerEmail || byAddress.Count >= MaxPerAddress)
                return "Too many codes were asked for. Please try again in an hour.";

            byEmail.Add(now);
            byAddress.Add(now);
            return "";
        }
    }

    private List<DateTime> Recent(string key, DateTime now)
    {
        if (!_sends.TryGetValue(key, out List<DateTime>? list))
        {
            list = new List<DateTime>();
            _sends[key] = list;
        }
        list.RemoveAll(t => now - t > Hour);
        return list;
    }

    public async Task SendCodeAsync(string email, string name)
    {
        string code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        _codes[Key(email)] = new Pending { CodeHash = HashOf(code), Expires = DateTime.UtcNow + CodeLife };

        try
        {
            using var message = new MailMessage
            {
                From = new MailAddress(_user, "SkillTree"),
                Subject = "Your SkillTree password reset code",
                Body = "Hi " + name + ",\n\n"
                     + "Your SkillTree password reset code is: " + code + "\n\n"
                     + "It works for 15 minutes and only once.\n"
                     + "If you did not ask for this, you can ignore this email. Your password stays the same.\n\n"
                     + "SkillTree",
                IsBodyHtml = false
            };
            message.To.Add(new MailAddress(email));

            using var smtp = new SmtpClient("smtp.gmail.com", 587)
            {
                EnableSsl = true,
                Credentials = new NetworkCredential(_user, _password)
            };
            await smtp.SendMailAsync(message);
            _log.LogInformation("Password reset code sent.");
        }
        catch (Exception ex)
        {
            _log.LogWarning("Password reset email could not be sent: {Reason}", ex.Message);
        }
    }

    // "" when the code is right (the code is then used up), otherwise the message to show
    public string CheckCode(string email, string code)
    {
        string key = Key(email);
        if (!_codes.TryGetValue(key, out Pending? p))
            return "This code is not valid. Ask for a new code.";

        lock (p)
        {
            if (DateTime.UtcNow > p.Expires)
            {
                _codes.TryRemove(key, out _);
                return "This code has expired. Ask for a new code.";
            }
            if (p.Tries >= MaxTries)
            {
                _codes.TryRemove(key, out _);
                return "Too many wrong codes. Ask for a new code.";
            }
            if (!CryptographicOperations.FixedTimeEquals(HashOf(code ?? ""), p.CodeHash))
            {
                p.Tries++;
                return "The code is not correct.";
            }
            _codes.TryRemove(key, out _);
            return "";
        }
    }
}
