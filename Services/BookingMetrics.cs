using System.Collections.Concurrent;

namespace FrameworksPrac4.Services;

public sealed class BookingMetrics
{
    // step -> success count
    private readonly ConcurrentDictionary<string, long> _successTransitions = new();
    // step -> failure count
    private readonly ConcurrentDictionary<string, long> _failureTransitions = new();
    // step -> idempotent replay count
    private readonly ConcurrentDictionary<string, long> _idempotentReplays = new();
    // compensated step -> count
    private readonly ConcurrentDictionary<string, long> _compensations = new();
    // step -> total duration (ms)
    private readonly ConcurrentDictionary<string, double> _stepDurationSum = new();
    // step -> execution count (for average)
    private readonly ConcurrentDictionary<string, long> _stepDurationCount = new();

    public void RecordTransition(string step, bool success)
    {
        if (success)
            _successTransitions.AddOrUpdate(step, 1L, (_, v) => v + 1L);
        else
            _failureTransitions.AddOrUpdate(step, 1L, (_, v) => v + 1L);
    }

    public void RecordIdempotentReplay(string step) =>
        _idempotentReplays.AddOrUpdate(step, 1L, (_, v) => v + 1L);

    public void RecordCompensation(string fromStep) =>
        _compensations.AddOrUpdate(fromStep, 1L, (_, v) => v + 1L);

    public void RecordStepDuration(string step, double milliseconds)
    {
        _stepDurationSum.AddOrUpdate(step, milliseconds, (_, v) => v + milliseconds);
        _stepDurationCount.AddOrUpdate(step, 1L, (_, v) => v + 1L);
    }

    public object GetSnapshot()
    {
        var steps = _stepDurationCount.Keys
            .Union(_successTransitions.Keys)
            .Union(_failureTransitions.Keys)
            .Distinct()
            .OrderBy(s => s);

        return new
        {
            generatedAt = DateTimeOffset.UtcNow,
            transitions = new
            {
                success = new Dictionary<string, long>(_successTransitions),
                failure = new Dictionary<string, long>(_failureTransitions)
            },
            idempotentReplays = new Dictionary<string, long>(_idempotentReplays),
            compensations     = new Dictionary<string, long>(_compensations),
            stepDuration      = steps.ToDictionary(
                step => step,
                step =>
                {
                    var count = _stepDurationCount.GetValueOrDefault(step, 0L);
                    var sum   = _stepDurationSum.GetValueOrDefault(step, 0.0);
                    return new
                    {
                        executionCount = count,
                        averageMs      = count > 0 ? Math.Round(sum / count, 3) : 0.0,
                        totalMs        = Math.Round(sum, 3)
                    };
                })
        };
    }
}
