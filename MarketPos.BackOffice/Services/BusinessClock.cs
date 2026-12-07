using MarketPos.BackOffice.Options;
using Microsoft.Extensions.Options;

namespace MarketPos.BackOffice.Services;

/// <summary>Local business time for document dates (the container clock is UTC).</summary>
public sealed class BusinessClock
{
    private readonly TimeZoneInfo _zone;

    public BusinessClock(IOptions<BackOfficeOptions> options, ILogger<BusinessClock> logger)
    {
        string id = options.Value.TimeZoneId;
        try
        {
            _zone = string.IsNullOrWhiteSpace(id) ? TimeZoneInfo.Local : TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            logger.LogWarning("Time zone '{Zone}' not found, using UTC+5.", id);
            _zone = TimeZoneInfo.CreateCustomTimeZone("UTC+5", TimeSpan.FromHours(5), "UTC+5", "UTC+5");
        }
    }

    public DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, _zone);
}
