using System.Security.Claims;
using MarketPos.BackOffice.Options;
using MarketPos.BackOffice.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;

namespace MarketPos.BackOffice.Auth;

/// <summary>
/// Cabinet → web handoff. The cabinet POSTs the owner JWT here; we validate it once and
/// keep it in an encrypted auth cookie, so the token never stays in the URL or browser history.
/// </summary>
public static class AuthEndpoints
{
    public const string LoginPath = "/office/auth/login";
    public const string LogoutPath = "/office/auth/logout";
    public const string HandoffPath = "/office/auth/handoff";

    public static void MapOwnerAuth(this WebApplication app)
    {
        // Preferred: form POST from cabinet (token in body).
        app.MapPost(HandoffPath, async (HttpContext http, OwnerTokenValidator validator) =>
            {
                IFormCollection form = await http.Request.ReadFormAsync().ConfigureAwait(false);
                return await HandoffAsync(http, validator, form["token"], form["returnUrl"]).ConfigureAwait(false);
            })
            .DisableAntiforgery()
            .AllowAnonymous();

        // Legacy links with ?token= — accepted, then redirected without the token.
        app.MapGet(HandoffPath, (HttpContext http, OwnerTokenValidator validator, string? token, string? returnUrl) =>
                HandoffAsync(http, validator, token, returnUrl))
            .AllowAnonymous();

        app.MapGet(LoginPath, (IOptions<OwnerAuthClientOptions> opts, IOptions<BackOfficeOptions> bo) =>
                bo.Value.EnableDevTools
                    ? Results.Content(DevLoginPage(opts.Value.CabinetLoginUrl), "text/html; charset=utf-8")
                    : Results.Redirect(opts.Value.CabinetLoginUrl))
            .AllowAnonymous();

        app.MapPost(LogoutPath, async (HttpContext http, IOptions<OwnerAuthClientOptions> opts) =>
            {
                await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
                return Results.Redirect(opts.Value.CabinetLoginUrl);
            })
            .DisableAntiforgery()
            .AllowAnonymous();

        // Demo login without cabinet — only with BackOffice:EnableDevTools.
        app.MapPost("/office/auth/dev-login", async (HttpContext http, IOptions<BackOfficeOptions> bo) =>
            {
                if (!bo.Value.EnableDevTools)
                {
                    return Results.NotFound();
                }

                ClaimsIdentity identity = new(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, Guid.Empty.ToString("D")),
                    new Claim(ClaimTypes.Name, "Demo"),
                    new Claim(OwnerSession.DevLoginClaim, "1")
                }, CookieAuthenticationDefaults.AuthenticationScheme);
                await http.SignInAsync(
                        CookieAuthenticationDefaults.AuthenticationScheme,
                        new ClaimsPrincipal(identity),
                        new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8) })
                    .ConfigureAwait(false);
                return Results.Redirect("/office/company");
            })
            .DisableAntiforgery()
            .AllowAnonymous();
    }

    private static async Task<IResult> HandoffAsync(
        HttpContext http,
        OwnerTokenValidator validator,
        string? token,
        string? returnUrl)
    {
        if (!validator.TryValidate(token, out OwnerTokenInfo info))
        {
            return Results.Content(
                "<!doctype html><meta charset=utf-8><p>Недействительный или просроченный токен. Войдите в кабинет заново.</p>",
                "text/html; charset=utf-8",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        List<Claim> claims = new()
        {
            new Claim(ClaimTypes.NameIdentifier, info.OwnerId.ToString("D")),
            new Claim(OwnerSession.AccessTokenClaim, token!)
        };
        if (!string.IsNullOrWhiteSpace(info.Email))
        {
            claims.Add(new Claim(ClaimTypes.Email, info.Email));
        }

        if (!string.IsNullOrWhiteSpace(info.DisplayName))
        {
            claims.Add(new Claim(ClaimTypes.Name, info.DisplayName));
        }

        await http.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)),
                new AuthenticationProperties
                {
                    // Cookie lives no longer than the JWT it carries (needed for License.Api calls).
                    ExpiresUtc = info.ExpiresUtc,
                    IsPersistent = false
                })
            .ConfigureAwait(false);

        return Results.Redirect(SafeReturnUrl(returnUrl));
    }

    private static string SafeReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl) ||
            !returnUrl.StartsWith('/') ||
            returnUrl.StartsWith("//", StringComparison.Ordinal) ||
            returnUrl.StartsWith("/\\", StringComparison.Ordinal))
        {
            return "/office";
        }

        return returnUrl;
    }

    private static string DevLoginPage(string cabinetUrl) =>
        "<!doctype html><meta charset=utf-8><title>MarketPos login</title>" +
        "<body style='font-family:sans-serif;max-width:420px;margin:3rem auto'>" +
        "<h1>MarketPos</h1>" +
        $"<p><a href='{System.Net.WebUtility.HtmlEncode(cabinetUrl)}'>Войти через кабинет</a></p>" +
        "<form method='post' action='/office/auth/dev-login'><button type='submit'>Demo вход (dev tools)</button></form>" +
        "</body>";
}
