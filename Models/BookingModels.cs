namespace FrameworksPrac4.Models;

public enum BookingStep
{
    AcceptRequest = 0,
    Book          = 1,
    GrantAccess   = 2,
    Complete      = 3
}

public enum BookingStatus
{
    Pending,
    Accepted,
    Booked,
    AccessGranted,
    Completed,
    Failed,
    Compensated
}

public sealed class StepResult
{
    public bool         Success      { get; init; }
    public string       Message      { get; init; } = string.Empty;
    public BookingStep? ExecutedStep { get; init; }
    public DateTimeOffset CachedAt  { get; init; } = DateTimeOffset.UtcNow;
}

public sealed class BookingState
{
    public string        ProcessKey     { get; set; } = string.Empty;
    public BookingStatus Status         { get; set; } = BookingStatus.Pending;
    public BookingStep?  LastStep       { get; set; }
    public List<BookingStep> CompletedSteps { get; } = new();
    // idempotency key -> cached result for that event
    public Dictionary<string, StepResult> ProcessedEvents { get; } = new();
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class BookingRequest
{
    public string ProcessKey     { get; init; } = string.Empty;
    public string IdempotencyKey { get; init; } = string.Empty;
    public bool   SimulateFailure { get; init; }
}

public sealed class BookingResponse
{
    public string        ProcessKey        { get; init; } = string.Empty;
    public BookingStatus Status            { get; init; }
    public BookingStep?  ExecutedStep      { get; init; }
    public string        CorrelationId     { get; init; } = string.Empty;
    public string        Message           { get; init; } = string.Empty;
    public bool          IsIdempotentReplay { get; init; }
}
