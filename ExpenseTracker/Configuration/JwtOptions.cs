using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace ExpenseTracker.Configuration;

// The "Jwt" section of the configuration.
public class JwtOptions
{
    // HMAC-SHA256 refuses to sign with a shorter key.
    public const int MinKeyBytes = 32;

    public string Key { get; set; } = string.Empty;
    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
    public double ExpireDays { get; set; }

    public SymmetricSecurityKey CreateSecurityKey() => new(Encoding.UTF8.GetBytes(Key));
}
