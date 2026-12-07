using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;

namespace MarketPos.BackOffice.Services;

/// <summary>
/// Owner identity for the current circuit, read from the auth cookie
/// (set by /office/auth/handoff). Call <see cref="InitializeAsync"/> before use.
/// </summary>
public sealed class OwnerSession
{
    public const string AccessTokenClaim = "owner_token";
    public const string DevLoginClaim = "dev_login";

    private readonly AuthenticationStateProvider _authState;
    private bool _loaded;

    public OwnerSession(AuthenticationStateProvider authState)
    {
        _authState = authState;
    }

    public string? AccessToken { get; private set; }
    public string? DisplayName { get; private set; }
    public string? Email { get; private set; }
    public Guid? OwnerId { get; private set; }
    public bool IsDevLogin { get; private set; }
    public bool IsAuthenticated => OwnerId.HasValue;

    public async Task InitializeAsync()
    {
        if (_loaded)
        {
            return;
        }

        AuthenticationState state = await _authState.GetAuthenticationStateAsync().ConfigureAwait(false);
        ClaimsPrincipal user = state.User;
        if (user.Identity?.IsAuthenticated == true &&
            Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out Guid ownerId))
        {
            OwnerId = ownerId;
            Email = user.FindFirstValue(ClaimTypes.Email);
            DisplayName = user.FindFirstValue(ClaimTypes.Name);
            AccessToken = user.FindFirstValue(AccessTokenClaim);
            IsDevLogin = user.HasClaim(DevLoginClaim, "1");
        }

        _loaded = true;
    }
}
