using MarketPos.BackOffice.Auth;
using MarketPos.BackOffice.Components;
using MarketPos.BackOffice.Options;
using MarketPos.BackOffice.Services;
using MarketPos.BackOffice.Services.Agents;
using MarketPos.BackOffice.Services.App;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<BackOfficeOptions>(builder.Configuration.GetSection(BackOfficeOptions.SectionName));
builder.Services.Configure<OwnerAuthClientOptions>(builder.Configuration.GetSection(OwnerAuthClientOptions.SectionName));
builder.Services.Configure<AgentAuthOptions>(builder.Configuration.GetSection(AgentAuthOptions.SectionName));

BackOfficeOptions boOptions = builder.Configuration.GetSection(BackOfficeOptions.SectionName).Get<BackOfficeOptions>() ?? new();
OwnerAuthClientOptions ownerOptions = builder.Configuration.GetSection(OwnerAuthClientOptions.SectionName).Get<OwnerAuthClientOptions>() ?? new();
AgentAuthOptions agentOptions = builder.Configuration.GetSection(AgentAuthOptions.SectionName).Get<AgentAuthOptions>() ?? new();

SecretGuard.EnsureStrong(
    builder.Environment,
    ("OwnerAuth:JwtSigningKey", ownerOptions.JwtSigningKey, 32),
    ("AgentAuth:SigningKey", agentOptions.SigningKey, 32),
    ("BackOffice:AdminApiKey", boOptions.AdminApiKey, 16));
if (boOptions.EnableDevTools && !builder.Environment.IsDevelopment())
{
    Console.Error.WriteLine("WARNING: BackOffice:EnableDevTools is ON outside Development (demo login / provisioning are exposed).");
}

DataProtection();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "marketpos.auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.LoginPath = AuthEndpoints.LoginPath;
        options.AccessDeniedPath = AuthEndpoints.LoginPath;
        options.SlidingExpiration = false;
        options.Events.OnRedirectToLogin = ctx =>
        {
            // Legacy cabinet links (/office?token=..., /pos?token=...) → handoff, which strips the token.
            string? token = ctx.Request.Query["token"];
            if (!string.IsNullOrEmpty(token))
            {
                string returnUrl = ctx.Request.PathBase + ctx.Request.Path;
                ctx.Response.Redirect(
                    $"{AuthEndpoints.HandoffPath}?token={Uri.EscapeDataString(token)}&returnUrl={Uri.EscapeDataString(returnUrl)}");
                return Task.CompletedTask;
            }

            ctx.Response.Redirect(ctx.RedirectUri);
            return Task.CompletedTask;
        };
    })
    .AddJwtBearer(AgentTokenService.Scheme, options =>
    {
        options.MapInboundClaims = false;
        if (!string.IsNullOrWhiteSpace(agentOptions.SigningKey))
        {
            options.TokenValidationParameters = AgentTokenService.CreateValidationParameters(agentOptions);
        }

        options.Events = new JwtBearerEvents
        {
            // WebSockets cannot send headers: SignalR passes the token as access_token.
            OnMessageReceived = ctx =>
            {
                string? token = ctx.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments(AgentHub.Path))
                {
                    ctx.Token = token;
                }

                return Task.CompletedTask;
            }
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();

builder.Services.AddSignalR(options =>
{
    options.MaximumReceiveMessageSize = 256 * 1024;
    options.KeepAliveInterval = TimeSpan.FromSeconds(15);
    options.ClientTimeoutInterval = TimeSpan.FromSeconds(45);
});

builder.Services.AddHttpClient("license-api", (sp, client) =>
{
    BackOfficeOptions options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<BackOfficeOptions>>().Value;
    string baseUrl = string.IsNullOrWhiteSpace(options.LicenseApiBaseUrl)
        ? "http://localhost:5088"
        : options.LicenseApiBaseUrl.TrimEnd('/') + "/";
    client.BaseAddress = new Uri(baseUrl);
});

builder.Services.AddSingleton<AgentRegistry>();
builder.Services.AddSingleton<AgentTokenService>();
builder.Services.AddScoped<LocalAgentClient>();
builder.Services.AddScoped<IFiscalAgent>(sp => sp.GetRequiredService<LocalAgentClient>());
builder.Services.AddScoped<HeldReceiptStore>();
builder.Services.AddScoped<IFiscalReceiptService, FiscalReceiptService>();
builder.Services.AddSingleton<FiscalQueueMonitor>();
builder.Services.AddHostedService<FiscalRetryWorker>();
builder.Services.AddScoped<OwnerSession>();
builder.Services.AddScoped<CashierSession>();
builder.Services.AddSingleton<OwnerTokenValidator>();
builder.Services.AddSingleton<BusinessClock>();

builder.Services.AddSingleton<XpoDataLayerCache>();
builder.Services.AddScoped<ICompanyTenantContext, CompanyTenantContext>();
builder.Services.AddScoped<ScopedXpoSession>();
builder.Services.AddScoped<CompanyConnectionResolver>();
builder.Services.AddScoped<IArticleAppService, ArticleAppService>();
builder.Services.AddScoped<ICustomerAppService, CustomerAppService>();
builder.Services.AddScoped<IStockAppService, StockAppService>();
builder.Services.AddScoped<IDocumentAppService, DocumentAppService>();
builder.Services.AddScoped<IUserAppService, UserAppService>();
builder.Services.AddScoped<ICompanySettingsAppService, CompanySettingsAppService>();
builder.Services.AddScoped<IReportAppService, ReportAppService>();
builder.Services.AddScoped<ISaleAppService, SaleAppService>();
builder.Services.AddScoped<IReturnAppService, ReturnAppService>();
builder.Services.AddScoped<IShiftAppService, ShiftAppService>();
builder.Services.AddScoped<ICashierAuthService, CashierAuthService>();
builder.Services.AddScoped<IDemoSeedAppService, DemoSeedAppService>();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

WebApplication app = builder.Build();

// Behind nginx on the same host: trust X-Forwarded-Proto so cookies / redirects know it's HTTPS.
app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

// TLS terminates at nginx. Skip HTTPS redirect in container.
if (app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "MarketPos.Web" }));
app.MapOwnerAuth();
app.MapHub<AgentHub>(AgentHub.Path);

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

void DataProtection()
{
    IDataProtectionBuilder dp = builder.Services.AddDataProtection().SetApplicationName("MarketPos.Web");
    if (!string.IsNullOrWhiteSpace(boOptions.DataProtectionKeysPath))
    {
        dp.PersistKeysToFileSystem(new DirectoryInfo(boOptions.DataProtectionKeysPath));
    }
}
