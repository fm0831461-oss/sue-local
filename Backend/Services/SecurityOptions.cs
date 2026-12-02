using System.Text;

namespace SchoolElections.Services;

// Bound from the "Jwt" section. Validated at startup (ValidateOnStart), so a missing or short key, or an empty
// issuer / audience, stops the app before it serves any request.
public class JwtOptions
{
    public const string SectionName = "Jwt";
    public const string InvalidKeyMessage =
        "Jwt:Key is missing or shorter than 32 bytes. Set Jwt__Key in the environment or configure it with dotnet user-secrets.";

    public const string MissingIssuerOrAudienceMessage =
        "Jwt:Issuer and Jwt:Audience must both be set (non-empty). Set them in appsettings.json or as Jwt__Issuer / Jwt__Audience in the environment.";

    public string? Key { get; set; }
    public string? Issuer { get; set; }
    public string? Audience { get; set; }

    public static bool IsValidKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) && Encoding.UTF8.GetByteCount(key) >= 32;

    public static bool HasIssuerAndAudience(JwtOptions o) =>
        !string.IsNullOrWhiteSpace(o.Issuer) && !string.IsNullOrWhiteSpace(o.Audience);
}

// Bound from the "RateLimiting" section (the per-IP login limiter).
public class LoginRateLimitOptions
{
    public const string SectionName = "RateLimiting";

    public int LoginPermitLimit { get; set; } = 100;
    public int LoginWindowSeconds { get; set; } = 60;
}
