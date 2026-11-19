using System.Text;
using System.Text.RegularExpressions;
using CleverPos.License.Api.Data;
using CleverPos.License.Api.Models;
using CleverPos.License.Api.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MySqlConnector;

namespace CleverPos.License.Api.Services;

public class PosProvisioningService
{
    private static readonly Regex DbNameRegex = new("^[A-Za-z][A-Za-z0-9_]{1,62}$", RegexOptions.Compiled);

    private readonly LicenseDbContext _db;
    private readonly PosProvisioningOptions _options;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<PosProvisioningService> _logger;

    public PosProvisioningService(
        LicenseDbContext db,
        IOptions<PosProvisioningOptions> options,
        IWebHostEnvironment env,
        ILogger<PosProvisioningService> logger)
    {
        _db = db;
        _options = options.Value;
        _env = env;
        _logger = logger;
    }

    public async Task<(bool Ok, string Message, string? DatabaseName, string? XpoConnectionString)> ProvisionAsync(
        Guid licenseId,
        string? requestedDatabaseName,
        bool force,
        CancellationToken ct)
    {
        if (!_options.Enabled)
        {
            return (false, "PosProvisioning is disabled.", null, null);
        }

        if (string.IsNullOrWhiteSpace(_options.AdminConnectionString))
        {
            return (false, "PosProvisioning:AdminConnectionString is not configured.", null, null);
        }

        LicenseRecord? license = await _db.Licenses
            .FirstOrDefaultAsync(l => l.Id == licenseId, ct)
            .ConfigureAwait(false);
        if (license == null)
        {
            return (false, "License not found.", null, null);
        }

        if (license.PosProvisioned && !force)
        {
            return (false, "Company POS database already marked provisioned. Pass force=true to re-apply schema (destructive).", license.PosDatabaseName, license.PosConnectionString);
        }

        string databaseName = string.IsNullOrWhiteSpace(requestedDatabaseName)
            ? BuildDefaultDatabaseName(license)
            : requestedDatabaseName.Trim().ToLowerInvariant();

        if (!DbNameRegex.IsMatch(databaseName))
        {
            return (false, "Invalid database name. Use letters, digits, underscore; start with a letter.", null, null);
        }

        string scriptPath = ResolveScriptPath();
        if (!File.Exists(scriptPath))
        {
            return (false, $"Schema script not found: {scriptPath}", null, null);
        }

        string sql = await File.ReadAllTextAsync(scriptPath, Encoding.UTF8, ct).ConfigureAwait(false);

        try
        {
            await using MySqlConnection admin = new(_options.AdminConnectionString);
            await admin.OpenAsync(ct).ConfigureAwait(false);

            await using (MySqlCommand create = new(
                $"CREATE DATABASE IF NOT EXISTS `{databaseName}` CHARACTER SET utf8 COLLATE utf8_bin;",
                admin))
            {
                await create.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await using MySqlCommand use = new($"USE `{databaseName}`;", admin);
            await use.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            if (!force)
            {
                await using MySqlCommand countCmd = new(
                    "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = @db;",
                    admin);
                countCmd.Parameters.AddWithValue("@db", databaseName);
                long tables = Convert.ToInt64(await countCmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
                if (tables > 0)
                {
                    return (false, $"Database '{databaseName}' already has {tables} table(s). Pass force=true to drop/recreate schema via script.", databaseName, null);
                }
            }

            int statements = await ExecuteSqlBatchAsync(admin, sql, ct).ConfigureAwait(false);
            _logger.LogInformation(
                "Provisioned POS schema for license {LicenseId} db {Database} ({Statements} statements)",
                licenseId,
                databaseName,
                statements);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "POS provisioning failed for {LicenseId}", licenseId);
            return (false, ex.Message, databaseName, null);
        }

        string xpoCs = _options.XpoConnectionStringTemplate
            .Replace("{database}", databaseName, StringComparison.OrdinalIgnoreCase);

        license.PosDatabaseName = databaseName;
        license.PosConnectionString = xpoCs;
        license.PosProvider = "MySql";
        license.PosProvisioned = true;
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        return (true, "POS database provisioned (schema only; seed/demo data not applied).", databaseName, xpoCs);
    }

    private string BuildDefaultDatabaseName(LicenseRecord license)
    {
        string slug = Regex.Replace(
                (license.CompanyName ?? license.LicenseKey).ToLowerInvariant(),
                "[^a-z0-9]+",
                "_")
            .Trim('_');
        if (string.IsNullOrEmpty(slug))
        {
            slug = "company";
        }

        if (slug.Length > 40)
        {
            slug = slug[..40].TrimEnd('_');
        }

        string prefix = string.IsNullOrWhiteSpace(_options.DatabaseNamePrefix)
            ? "marketpos_"
            : _options.DatabaseNamePrefix.ToLowerInvariant();
        string suffix = license.Id.ToString("N")[..8];
        return $"{prefix}{slug}_{suffix}";
    }

    private string ResolveScriptPath()
    {
        string configured = _options.SchemaScriptPath;
        if (Path.IsPathRooted(configured))
        {
            return configured;
        }

        string fromContent = Path.GetFullPath(Path.Combine(_env.ContentRootPath, configured));
        if (File.Exists(fromContent))
        {
            return fromContent;
        }

        string fromBase = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configured));
        return fromBase;
    }

    /// <summary>
    /// Executes a mysqldump-style schema script (DROP/CREATE TABLE). Not for routines with custom delimiters.
    /// </summary>
    private static async Task<int> ExecuteSqlBatchAsync(MySqlConnection connection, string sql, CancellationToken ct)
    {
        int count = 0;
        StringBuilder current = new();
        using StringReader reader = new(sql);
        string? line;
        while ((line = await reader.ReadLineAsync(ct).ConfigureAwait(false)) != null)
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith("--", StringComparison.Ordinal) || trimmed.StartsWith("#", StringComparison.Ordinal))
            {
                continue;
            }

            current.AppendLine(line);
            if (!trimmed.EndsWith(';'))
            {
                continue;
            }

            string statement = current.ToString().Trim();
            current.Clear();
            if (statement.Length == 0)
            {
                continue;
            }

            await using MySqlCommand cmd = new(statement, connection);
            cmd.CommandTimeout = 600;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            count++;
        }

        string tail = current.ToString().Trim();
        if (tail.Length > 0)
        {
            await using MySqlCommand cmd = new(tail, connection);
            cmd.CommandTimeout = 600;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            count++;
        }

        return count;
    }
}
