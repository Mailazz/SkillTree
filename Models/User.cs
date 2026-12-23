namespace SkillTree.Models;

public class User
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public string Role { get; set; } = "Student";     // "Super Admin", "Teacher" or "Student"

    // profile
    public string Bio { get; set; } = "";
    public string Phone { get; set; } = "";
    public string City { get; set; } = "";
    public string Avatar { get; set; } = "";          // stored file name of the profile picture, empty = none
    public DateTime? JoinedAt { get; set; }

    // privacy: a student can keep their name off the leaderboard that other students see
    public bool HideFromLeaderboard { get; set; }

    // Claude (MCP) access key: only a SHA-256 hash is stored, the key itself is shown once
    public string McpKeyHash { get; set; } = "";
    public DateTime? McpKeyCreatedAt { get; set; }

    public string Initials => string.Concat(Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => w[0]));
    public bool HasAvatar => Avatar != "";
}
