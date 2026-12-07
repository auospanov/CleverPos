using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using MarketPos.BackOffice.Options;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace MarketPos.BackOffice.Services.Agents;

/// <summary>
/// Issues long-lived tokens that a till's LocalAgent uses to connect to the hub.
/// Stateless: rotating AgentAuth:SigningKey revokes every issued token.
/// </summary>
public sealed class AgentTokenService
{
    public const string Scheme = "AgentJwt";
    public const string LicenseClaim = "lic";
    public const string DeviceClaim = "dev";
    public const string DeviceNameClaim = "devname";

    private readonly AgentAuthOptions _options;

    public AgentTokenService(IOptions<AgentAuthOptions> options)
    {
        _options = options.Value;
    }

    public string Issue(Guid licenseId, Guid deviceId, string deviceName)
    {
        SigningCredentials creds = new(CreateKey(_options.SigningKey), SecurityAlgorithms.HmacSha256);
        Claim[] claims =
        {
            new(LicenseClaim, licenseId.ToString("D")),
            new(DeviceClaim, deviceId.ToString("D")),
            new(DeviceNameClaim, deviceName)
        };

        JwtSecurityToken token = new(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: DateTime.UtcNow.AddDays(Math.Max(1, _options.TokenLifetimeDays)),
            signingCredentials: creds);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public static TokenValidationParameters CreateValidationParameters(AgentAuthOptions options) => new()
    {
        ValidateIssuer = true,
        ValidIssuer = options.Issuer,
        ValidateAudience = true,
        ValidAudience = options.Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = CreateKey(options.SigningKey),
        ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromMinutes(5)
    };

    private static SymmetricSecurityKey CreateKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidOperationException("AgentAuth:SigningKey is not configured.");
        }

        return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
    }
}
