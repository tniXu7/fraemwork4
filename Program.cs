using FrameworksPrac4.HealthChecks;
using FrameworksPrac4.Middleware;
using FrameworksPrac4.Models;
using FrameworksPrac4.Services;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var applicationBuilder = WebApplication.CreateBuilder(args);

applicationBuilder.Logging.ClearProviders();
applicationBuilder.Logging.AddSimpleConsole(opts =>
{
    opts.SingleLine      = true;
    opts.TimestampFormat = "HH:mm:ss ";
});

applicationBuilder.Services.AddSingleton<BookingMetrics>();
applicationBuilder.Services.AddSingleton<BookingService>();

applicationBuilder.Services.AddHealthChecks()
    .AddCheck<BookingReadinessCheck>("booking-readiness", tags: new[] { "ready" });

var webApplication = applicationBuilder.Build();

webApplication.UseMiddleware<CorrelationIdMiddleware>();

webApplication.MapGet("/v1/health/live", () => Results.Ok(new { status = "Healthy" }))
   .WithName("Liveness");

webApplication.MapHealthChecks("/v1/health/ready", new HealthCheckOptions
{
    Predicate         = check => check.Tags.Contains("ready"),
    ResultStatusCodes =
    {
        [HealthStatus.Healthy]   = StatusCodes.Status200OK,
        [HealthStatus.Degraded]  = StatusCodes.Status503ServiceUnavailable,
        [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable,
    }
});

webApplication.MapGet("/v1/metrics", (BookingMetrics metrics) => Results.Ok(metrics.GetSnapshot()));

webApplication.MapPost("/v1/api/booking/advance", async (BookingRequest req, HttpContext ctx, BookingService svc) =>
{
    var correlationIdentifier = ctx.Items[CorrelationIdMiddleware.ItemsKey]?.ToString()
                     ?? Guid.NewGuid().ToString();

    var (operationResult, isReplay) = await svc.AdvanceAsync(req, correlationIdentifier);
    var currentState = svc.GetState(req.ProcessKey);

    var bookingResponse = new BookingResponse
    {
        ProcessKey         = req.ProcessKey,
        Status             = currentState?.Status ?? BookingStatus.Pending,
        ExecutedStep       = operationResult.ExecutedStep,
        CorrelationId      = correlationIdentifier,
        Message            = operationResult.Message,
        IsIdempotentReplay = isReplay
    };

    return operationResult.Success || isReplay
        ? Results.Ok(bookingResponse)
        : Results.UnprocessableEntity(bookingResponse);
});

webApplication.MapGet("/v1/api/booking/{processKey}", (string processKey, BookingService svc) =>
{
    var currentState = svc.GetState(processKey);
    return currentState is not null
        ? Results.Ok(currentState)
        : Results.NotFound(new { message = $"Process '{processKey}' not found." });
});

webApplication.Run();