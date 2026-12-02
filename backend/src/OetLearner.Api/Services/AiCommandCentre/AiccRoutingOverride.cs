namespace OetLearner.Api.Services.AiCommandCentre;

/// <summary>A routing choice that applies to every Command Centre model call made inside one <see cref="AiccRoutingOverride.Use"/> scope.
/// <paramref name="Provider"/>/<paramref name="Model"/> replace the request's own; <paramref name="DisablePromptCache"/> sends no cache marker;
/// <paramref name="LightRouting"/> forces the admin's light model (aicc.routing.light_model) when one is set; <paramref name="CorrelationId"/>
/// is written to the ledger row so the calls of one comparison or experiment can be grouped.</summary>
public sealed record AiccRoutingProfile(
    string Name,
    string? Provider = null,
    string? Model = null,
    bool DisablePromptCache = false,
    bool LightRouting = false,
    string? CorrelationId = null);

/// <summary>Ambient (AsyncLocal) routing override for Command Centre calls. Use it as
/// <c>using (AiccRoutingOverride.Use(profile)) { ... }</c>; Dispose restores whatever was in force before.</summary>
public static class AiccRoutingOverride
{
    private static readonly AsyncLocal<AiccRoutingProfile?> Slot = new();

    public static AiccRoutingProfile? Current => Slot.Value;

    public static IDisposable Use(AiccRoutingProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var previous = Slot.Value;
        Slot.Value = profile;
        return new Restore(previous);
    }

    /// <summary>The provider a call should use: the override's when one is set, otherwise the request's.</summary>
    public static string ProviderOr(string provider) =>
        string.IsNullOrWhiteSpace(Current?.Provider) ? provider : Current!.Provider!.Trim();

    /// <summary>The model a call should use: the override's when one is set, otherwise the request's.</summary>
    public static string ModelOr(string model) =>
        string.IsNullOrWhiteSpace(Current?.Model) ? model : Current!.Model!.Trim();

    /// <summary>True when the scope asked for no prompt-cache marker.</summary>
    public static bool PromptCacheDisabled => Current?.DisablePromptCache == true;

    /// <summary>The request with the scope's provider and model applied (unchanged when no override is in force).</summary>
    public static AiccModelCallRequest Apply(AiccModelCallRequest r) =>
        Current is null ? r : r with { Provider = ProviderOr(r.Provider), Model = ModelOr(r.Model) };

    private sealed class Restore(AiccRoutingProfile? previous) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            Slot.Value = previous;
        }
    }
}
