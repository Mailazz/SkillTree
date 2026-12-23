namespace SkillTree.Services;

public class JwtSession
{
    public string Token { get; set; } = "";
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public DateTime Expires { get; set; }

    public bool IsSignedIn => Token != "" && Expires > DateTime.UtcNow;

    public void Clear()
    {
        Token = "";
        Name = "";
        Role = "";
    }
}
