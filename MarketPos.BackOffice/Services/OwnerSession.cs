namespace MarketPos.BackOffice.Services;

/// <summary>Circuit-scoped owner JWT from cabinet handoff (?token=).</summary>
public sealed class OwnerSession
{
    public string? AccessToken { get; private set; }
    public string? DisplayName { get; private set; }
    public string? Email { get; private set; }
    public Guid? OwnerId { get; private set; }
    public bool IsAuthenticated => !string.IsNullOrWhiteSpace(AccessToken);

    public void Set(string accessToken, Guid ownerId, string? email, string? displayName)
    {
        AccessToken = accessToken;
        OwnerId = ownerId;
        Email = email;
        DisplayName = displayName;
    }

    public void Clear()
    {
        AccessToken = null;
        OwnerId = null;
        Email = null;
        DisplayName = null;
    }
}
