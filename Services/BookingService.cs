using System.Collections.Concurrent;
using System.Diagnostics;
using FrameworksPrac4.Models;

namespace FrameworksPrac4.Services;

public sealed class BookingService
{
    private readonly ConcurrentDictionary<string, BookingState> _store = new();
    private readonly BookingMetrics _metrics;
    private readonly ILogger<BookingService> _logger;

    private static readonly Dictionary<BookingStep, BookingStatus> Prerequisites = new()
    {
        [BookingStep.AcceptRequest] = BookingStatus.Pending,
        [BookingStep.Book]          = BookingStatus.Accepted,
        [BookingStep.GrantAccess]   = BookingStatus.Booked,
        [BookingStep.Complete]      = BookingStatus.AccessGranted,
    };

    private static readonly Dictionary<BookingStep, BookingStatus> SuccessStatus = new()
    {
        [BookingStep.AcceptRequest] = BookingStatus.Accepted,
        [BookingStep.Book]          = BookingStatus.Booked,
        [BookingStep.GrantAccess]   = BookingStatus.AccessGranted,
        [BookingStep.Complete]      = BookingStatus.Completed,
    };

    public BookingService(BookingMetrics metrics, ILogger<BookingService> logger)
    {
        _metrics = metrics;
        _logger  = logger;
    }

    public int StoreSize => _store.Count;

    public BookingState? GetState(string processKey) =>
        _store.TryGetValue(processKey, out var state) ? state : null;
    
    public async Task<(StepResult Result, bool IsReplay)> AdvanceAsync(
        BookingRequest request, string correlationId)
    {
        var state = _store.GetOrAdd(request.ProcessKey, key => new BookingState { ProcessKey = key });

        var idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? Guid.NewGuid().ToString()
            : request.IdempotencyKey;

        lock (state)
        {
            if (state.ProcessedEvents.TryGetValue(idempotencyKey, out var cached))
            {
                var replayStep = cached.ExecutedStep?.ToString() ?? "unknown";
                _metrics.RecordIdempotentReplay(replayStep);
                _logger.LogWarning(
                    "Idempotent replay. ProcessKey={ProcessKey} IdempotencyKey={IdempotencyKey} " +
                    "Step={Step} CorrelationId={CorrelationId}",
                    request.ProcessKey, idempotencyKey, replayStep, correlationId);
                return (cached, true);
            }
        }

        BookingStep? nextStep;
        lock (state)
        {
            nextStep = state.Status switch
            {
                BookingStatus.Pending       => BookingStep.AcceptRequest,
                BookingStatus.Accepted      => BookingStep.Book,
                BookingStatus.Booked        => BookingStep.GrantAccess,
                BookingStatus.AccessGranted => BookingStep.Complete,
                _                           => null
            };
        }

        if (nextStep is null)
        {
            return (new StepResult
            {
                Success      = false,
                Message      = $"Process is in terminal state '{state.Status}'. No further steps available.",
                ExecutedStep = null
            }, false);
        }

        return await ExecuteStepAsync(state, request, nextStep.Value, correlationId, idempotencyKey);
    }


    private async Task<(StepResult Result, bool IsReplay)> ExecuteStepAsync(
        BookingState state, BookingRequest request, BookingStep step, string correlationId, string idempotencyKey)
    {
        var stepName = step.ToString();

        var sw = Stopwatch.StartNew();
        var rawResult = await RunStepLogicAsync(step, request);
        sw.Stop();
        _metrics.RecordStepDuration(stepName, sw.Elapsed.TotalMilliseconds);

        var result = new StepResult
        {
            Success      = rawResult.Success,
            Message      = rawResult.Message,
            ExecutedStep = step
        };

        lock (state)
        {
            if (result.Success)
            {
                var from   = state.Status;
                state.Status   = SuccessStatus[step];
                state.LastStep = step;
                state.CompletedSteps.Add(step);
                state.UpdatedAt = DateTimeOffset.UtcNow;
                state.ProcessedEvents[idempotencyKey] = result;

                _metrics.RecordTransition(stepName, success: true);
                _logger.LogInformation(
                    "Step transition. ProcessKey={ProcessKey} Step={Step} " +
                    "From={From} To={To} CorrelationId={CorrelationId}",
                    request.ProcessKey, stepName, from, state.Status, correlationId);
            }
            else
            {
                _metrics.RecordTransition(stepName, success: false);
                _logger.LogError(
                    "Step failed. ProcessKey={ProcessKey} Step={Step} " +
                    "Message={Message} CorrelationId={CorrelationId}",
                    request.ProcessKey, stepName, result.Message, correlationId);

                // Compensation: GrantAccess failure → roll back Book
                if (step == BookingStep.GrantAccess && state.Status == BookingStatus.Booked)
                    Compensate(state, BookingStep.Book, correlationId);
                else
                {
                    state.Status    = BookingStatus.Failed;
                    state.UpdatedAt = DateTimeOffset.UtcNow;
                }

                state.ProcessedEvents[idempotencyKey] = result;
            }
        }

        return (result, false);
    }

    private static Task<StepResult> RunStepLogicAsync(BookingStep step, BookingRequest request)
    {
        if (request.SimulateFailure)
            return Task.FromResult(new StepResult
            {
                Success = false,
                Message = $"Simulated failure at step {step}."
            });

        var msg = step switch
        {
            BookingStep.AcceptRequest => "Request accepted and queued.",
            BookingStep.Book          => "Room booked.",
            BookingStep.GrantAccess   => "Access credentials issued.",
            BookingStep.Complete      => "Booking completed and notifications sent.",
            _                         => "Done."
        };

        return Task.FromResult(new StepResult { Success = true, Message = msg });
    }

    private void Compensate(BookingState state, BookingStep stepToUndo, string correlationId)
    {
        var from = state.Status;
        state.CompletedSteps.Remove(stepToUndo);

        _metrics.RecordCompensation(stepToUndo.ToString());
        _logger.LogWarning(
            "Compensation executed. ProcessKey={ProcessKey} RolledBackStep={Step} " +
            "From={From} To=Compensated CorrelationId={CorrelationId}",
            state.ProcessKey, stepToUndo, from, correlationId);

        state.Status    = BookingStatus.Compensated;
        state.UpdatedAt = DateTimeOffset.UtcNow;
    }
}
