using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Ai;

/// <summary>
/// W3 — global in-process cap on simultaneous platform-key provider calls.
/// Five in flight (the admin tunable <c>ai.platform_max_in_flight</c>, default 5) is enough for mixed scoring + interactive
/// load without letting a retry storm open unbounded outbound HTTP to Anthropic/OpenAI. The limit is re-read on every
/// acquire so an admin change applies live. BYOK callers never enter this gate (they spend the learner's own key).
/// </summary>
public sealed class AiPlatformConcurrencyGate
{
    private readonly AdjustableConcurrencyGate _gate = new(() => Tunables.AiPlatformMaxInFlight.Value);

    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken ct)
    {
        await WaitAsync(ct);
        try
        {
            return await work(ct);
        }
        finally
        {
            Release();
        }
    }

    public Task WaitAsync(CancellationToken ct) => _gate.WaitAsync(ct);

    public void Release() => _gate.Release();
}
