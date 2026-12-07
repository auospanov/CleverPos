using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using MarketPos.BackOffice.Options;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace MarketPos.BackOffice.Services;

/// <summary>Validates the owner JWT issued by License.Api (cabinet handoff).</summary>
public sealed class OwnerTokenValidator
{
    private readonly OwnerAuthClientOptions _options;
    private readonly ILogger<OwnerTokenValidator> _logger;

    public OwnerTokenValidator(IOptions<OwnerAuthClientOptions> options, ILogger<OwnerTokenValidator> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public bool TryValidate(string? token, out OwnerTokenInfo info)
    {
        info = default;
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(_options.JwtSigningKey))
        {
            return false;
        }

        try
        {
            TokenValidationParameters parameters = new()
            {
                ValidateIssuer = true,
                ValidIssuer = _options.JwtIssuer,
                ValidateAudience = true,
                ValidAudience = _options.JwtAudience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.JwtSigningKey)),
                ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromMinutes(2)
            };

            ClaimsPrincipal principal = new JwtSecurityTokenHandler()
                .ValidateToken(token, parameters, out SecurityToken validated);
            if (!Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out Guid ownerId))
            {
                return false;
            }

            info = new OwnerTokenInfo(
                ownerId,
                principal.FindFirstValue(ClaimTypes.Email),
                principal.FindFirstValue(ClaimTypes.Name),
                new DateTimeOffset(DateTime.SpecifyKind(validated.ValidTo, DateTimeKind.Utc)));
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogInformation("Owner token rejected: {Reason}", ex.Message);
            return false;
        }
    }
}

public readonly record struct OwnerTokenInfo(Guid OwnerId, string? Email, string? DisplayName, DateTimeOffset ExpiresUtc);
