using Microsoft.Extensions.Diagnostics.HealthChecks;
using FrameworksPrac4.Services;

namespace FrameworksPrac4.HealthChecks;

public sealed class BookingReadinessCheck : IHealthCheck
{
    private readonly BookingService _bookingService;

    public BookingReadinessCheck(BookingService bookingService)
    {
        _bookingService = bookingService;
    }

    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, object>
        {
            ["trackedProcesses"] = _bookingService.StoreSize
        };

        return Task.FromResult(
            HealthCheckResult.Healthy("Booking store is accessible.", data));
    }
}
