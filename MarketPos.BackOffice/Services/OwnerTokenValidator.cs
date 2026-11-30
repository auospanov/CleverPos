using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using MarketPos.BackOffice.Options;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace MarketPos.BackOffice.Services;

public sealed class OwnerTokenValidator
{
    private readonly OwnerAuthClientOptions _options;

    public OwnerTokenValidator(IOptions<OwnerAuthClientOptions> options)
    {
        _options = options.Value;
    }

    public bool TryValidate(string token, out Guid ownerId, out string? email, out string? displayName)
    {
        ownerId = Guid.Empty;
        email = null;
        displayName = null;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        try
        {
            string key = _options.JwtSigningKey;
            if (string.IsNullOrWhiteSpace(key) || key.Length < 32)
            {
                key = "CHANGE-ME-OWNER-JWT-KEY-32CHARS-MIN";
            }

            TokenValidationParameters parameters = new()
            {
                ValidateIssuer = true,
                ValidIssuer = _options.JwtIssuer,
                ValidateAudience = true,
                ValidAudience = _options.JwtAudience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromMinutes(2)
            };

            ClaimsPrincipal principal = new JwtSecurityTokenHandler()
                .ValidateToken(token, parameters, out _);
            string? id = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(id, out ownerId))
            {
                return false;
            }

            email = principal.FindFirstValue(ClaimTypes.Email);
            displayName = principal.FindFirstValue(ClaimTypes.Name);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
