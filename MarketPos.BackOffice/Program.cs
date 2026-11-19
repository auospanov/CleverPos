using MarketPos.BackOffice.Components;
using MarketPos.BackOffice.Options;
using MarketPos.BackOffice.Services;
using MarketPos.BackOffice.Services.App;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<BackOfficeOptions>(builder.Configuration.GetSection(BackOfficeOptions.SectionName));
builder.Services.AddHttpClient("license-api", (sp, client) =>
{
    BackOfficeOptions options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<BackOfficeOptions>>().Value;
    string baseUrl = string.IsNullOrWhiteSpace(options.LicenseApiBaseUrl)
        ? "http://localhost:5088"
        : options.LicenseApiBaseUrl.TrimEnd('/') + "/";
    client.BaseAddress = new Uri(baseUrl);
});
builder.Services.AddHttpClient("local-agent");
builder.Services.AddScoped<LocalAgentClient>();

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

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

WebApplication app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseAntiforgery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
