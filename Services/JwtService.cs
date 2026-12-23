using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using SkillTree.Models;

namespace SkillTree.Services;

public record LoginRequest(string? Email, string? Password);

public class JwtService
{
    public const string Issuer = "SkillTree";
    public const string Audience = "SkillTreeUsers";

    private readonly string _key;

    public JwtService(string key)
    {
        _key = key;
    }

    public bool IsReady => _key.Length >= 32;

    public static TokenValidationParameters Parameters(string key) => new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = Issuer,
        ValidateAudience = true,
        ValidAudience = Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = "name",
        RoleClaimType = "role"
    };

    public (string Token, DateTime Expires) CreateToken(User user)
    {
        var claims = new List<Claim>
        {
            new Claim("sub", user.Id.ToString()),
            new Claim("name", user.Name),
            new Claim("email", user.Email),
            new Claim("role", user.Role)
        };

        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_key)), SecurityAlgorithms.HmacSha256);

        DateTime expires = DateTime.UtcNow.AddMinutes(30);
        var token = new JwtSecurityToken(Issuer, Audience, claims, DateTime.UtcNow, expires, credentials);

        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }
}
