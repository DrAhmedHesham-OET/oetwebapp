namespace OetLearner.Api.Services.Ai.Review;

/// <summary>Raised when a reviewer job cannot get a Codex slot within the shared queue policy.</summary>
public sealed class ReviewerCapacitySaturatedException(string message) : Exception(message);

/// <summary>
/// One gate slot; disposed when the provider call returns.
/// </summary>
public sealed class CodexReviewerPermit : IDisposable
{
    private readonly CodexReviewerGate _gate;
    private readonly string _assessmentType;
    private int _released;

    internal CodexReviewerPermit(CodexReviewerGate gate, string assessmentType)
    {
        _gate = gate;
        _assessmentType = assessmentType;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _released, 1) == 0) _gate.Release(_assessmentType);
    }
}

/// <summary>
/// The single coordinated capacity limit for GPT-6.1 Sol / Codex review work across BOTH Writing and Speaking.
/// A FIFO waiter queue (arrival order, regardless of assessment type) so neither type can permanently starve
/// the other; at most <see cref="Capacity"/> in-flight Codex reviews at once; every wait is bounded by
/// <see cref="MaxQueueWaitSeconds"/> so a saturated or wedged lane falls back to the API provider instead of piling up.
/// In-process singleton (<see cref="Default"/>): the worker container runs Speaking reviews and the API slots
/// can run detached Writing reviews, so the global bound is capacity × active processes; the durable circuit
/// breaker and the sidecar's own serial lane are the cross-process backstop.
/// <para>
/// Priority lane (owner directive 13 Oct 2026, Package 32 / OET Mastery): a waiter that asks for <c>priority</c> is
/// handed the next free slot before any standard waiter (FIFO inside each class). The capacity limit, the bounded wait and
/// the API fallback are identical for both classes, so a standard waiter still leaves the queue after
/// <see cref="MaxQueueWaitSeconds"/> exactly as before and the review quality controls are untouched.
/// </para>
/// </summary>
public sealed class CodexReviewerGate
{
    // The shared gate reads its limits from the admin tunables (ai.reviewer_max_concurrency, default 3, and
    // ai.reviewer_queue_wait_seconds, default 45) on every use, so a change applies live without a restart.
    public static CodexReviewerGate Default { get; } = new(
        () => OetLearner.Api.Services.TunableConfig.Tunables.AiReviewerMaxConcurrency.Value,
        () => OetLearner.Api.Services.TunableConfig.Tunables.AiReviewerQueueWaitSeconds.Value);

    private readonly Func<int>? _capacityProvider;
    private readonly Func<int>? _queueWaitSecondsProvider;
    private readonly object _lock = new();
    private readonly Queue<Waiter> _waiters = new();
    // Priority-lane waiters (Package 32 / OET Mastery): always dequeued before _waiters, FIFO among themselves.
    private readonly Queue<Waiter> _priorityWaiters = new();
    private readonly ReviewerQueueMetrics _metrics;
    private int _capacity;
    private TimeSpan _maxQueueWait;
    private int _inFlight;

    public CodexReviewerGate(int capacity, int maxQueueWaitSeconds, ReviewerQueueMetrics? metrics = null)
    {
        _capacity = Math.Max(1, capacity);
        _maxQueueWait = TimeSpan.FromSeconds(Math.Max(1, maxQueueWaitSeconds));
        _metrics = metrics ?? ReviewerQueueMetrics.Instance;
    }

    private CodexReviewerGate(Func<int> capacity, Func<int> maxQueueWaitSeconds)
    {
        _capacityProvider = capacity;
        _queueWaitSecondsProvider = maxQueueWaitSeconds;
        _capacity = 3;
        _maxQueueWait = TimeSpan.FromSeconds(45);
        _metrics = ReviewerQueueMetrics.Instance;
    }

    public int Capacity => _capacityProvider is null ? _capacity : Math.Max(1, _capacityProvider());

    public TimeSpan MaxQueueWait => _queueWaitSecondsProvider is null
        ? _maxQueueWait
        : TimeSpan.FromSeconds(Math.Max(1, _queueWaitSecondsProvider()));

    public int MaxQueueWaitSeconds => (int)MaxQueueWait.TotalSeconds;

    /// <summary>Atomically updates capacity and queue-wait (startup configuration; not a hot path).</summary>
    public void Configure(int capacity, int maxQueueWaitSeconds)
    {
        lock (_lock)
        {
            _capacity = Math.Max(1, capacity);
            _maxQueueWait = TimeSpan.FromSeconds(Math.Max(1, maxQueueWaitSeconds));
        }
    }

    /// <summary>Wait for a slot, FIFO across Writing and Speaking; a <paramref name="priority"/> waiter is served before any
    /// standard waiter (FIFO within each class). Throws <see cref="ReviewerCapacitySaturatedException"/> after
    /// <see cref="MaxQueueWaitSeconds"/>, for both classes.</summary>
    public async Task<CodexReviewerPermit> WaitAsync(string assessmentType, string assessmentId, CancellationToken ct, bool priority = false)
    {
        var waiter = new Waiter(assessmentType, assessmentId);
        var acquiredAt = DateTimeOffset.UtcNow;
        var maxQueueWait = MaxQueueWait;
        lock (_lock)
        {
            _metrics.JobArrived(assessmentType);
            if (_inFlight < Capacity)
            {
                _inFlight++;
                waiter.Granted = true;
            }
            else
            {
                (priority ? _priorityWaiters : _waiters).Enqueue(waiter);
                _metrics.JobQueued(assessmentType);
            }
        }

        if (waiter.Granted)
        {
            _metrics.JobStarted(assessmentType, TimeSpan.Zero);
            return new CodexReviewerPermit(this, assessmentType);
        }

        using var timeout = new CancellationTokenSource(maxQueueWait);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        try
        {
            await waiter.Tcs.Task.WaitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            lock (_lock)
            {
                if (waiter.Granted)
                {
                    // The slot was transferred to us concurrently with our timeout/cancellation: hand it back.
                    // JobStarted never ran for this waiter, so its in-flight gauge was never incremented.
                    ReleaseLocked(assessmentType, countFinished: false);
                }
                else
                {
                    waiter.Cancelled = true;
                    _metrics.JobExpired(assessmentType);
                }
            }

            if (timeout.IsCancellationRequested)
            {
                throw new ReviewerCapacitySaturatedException(
                    $"No Codex review slot for {assessmentType} job {assessmentId} within {maxQueueWait.TotalSeconds:0}s; API fallback applies.");
            }

            throw;
        }

        var queueWait = DateTimeOffset.UtcNow - acquiredAt;
        _metrics.JobStarted(assessmentType, queueWait);
        return new CodexReviewerPermit(this, assessmentType);
    }

    internal void Release(string assessmentType)
    {
        lock (_lock) ReleaseLocked(assessmentType);
    }

    private void ReleaseLocked(string assessmentType, bool countFinished = true)
    {
        // Transfer the slot to the next live waiter: the priority class first, then the standard class (FIFO inside
        // each), or free it. A cancelled/expired waiter is skipped in both queues.
        // When the admin lowered the capacity below the in-flight count, the slot is freed instead of handed on.
        var capacity = Capacity;
        var next = _inFlight <= capacity ? DequeueLive(_priorityWaiters) ?? DequeueLive(_waiters) : null;

        if (next is null)
        {
            _inFlight--;
        }
        else
        {
            next.Granted = true;
            next.Tcs.TrySetResult(true);
        }

        // When the admin raised the capacity while jobs were queued, start the extra waiters now.
        while (_inFlight < capacity && (DequeueLive(_priorityWaiters) ?? DequeueLive(_waiters)) is { } extra)
        {
            _inFlight++;
            extra.Granted = true;
            extra.Tcs.TrySetResult(true);
        }

        if (countFinished) _metrics.JobFinished(assessmentType);
    }

    private static Waiter? DequeueLive(Queue<Waiter> queue)
    {
        while (queue.Count > 0)
        {
            var candidate = queue.Dequeue();
            if (candidate.Cancelled) continue;
            return candidate;
        }

        return null;
    }

    private sealed class Waiter
    {
        public Waiter(string assessmentType, string assessmentId)
        {
            AssessmentType = assessmentType;
            AssessmentId = assessmentId;
        }

        public string AssessmentType { get; }
        public string AssessmentId { get; }
        public TaskCompletionSource<bool> Tcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Granted { get; set; }
        public bool Cancelled { get; set; }
    }
}

