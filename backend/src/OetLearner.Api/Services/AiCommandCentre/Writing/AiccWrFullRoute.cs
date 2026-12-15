using OetLearner.Api.Services.AiPipeline;
using OetLearner.Api.Services.Writing.Review;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

/// <summary>
/// The providers a full letter assessment would really use, each read by the funding gate (A-01). The all-profession QA of 5 Dec 2026 found the gate reading the label
/// "writing-grading-order", a name no provider has, so the gate could never verify anything and every full run paused. Now the gate reads the saved grading order after
/// the API credit guard (the order the grader really runs), one provider at a time, and the run is limited to the providers that pass: verified API credit, or authorised
/// by the owner by that provider's own code. Nothing is bypassed and no grant is invented. <see cref="Review"/> is the secondary reviewer's order when it would run.
/// </summary>
public sealed record AiccWrFullRoute(
    IReadOnlyList<AiccRouteHop> Grade, IReadOnlyList<string> GradeSkipped, IReadOnlyList<AiccRouteHop> Review, bool ReviewWouldRun)
{
    /// <summary>The grading providers that may serve the run, in saved order. The run is limited to these: it never falls over to a provider that did not pass.</summary>
    public IReadOnlyList<string> GradeAllowed => Grade.Where(h => h.Why is null).Select(h => h.Provider).ToList();

    /// <summary>The secondary reviewer falls from one provider of its order to the next inside a pass and cannot be limited like grading, so it runs only when its whole order passes.</summary>
    public bool ReviewRuns => ReviewWouldRun && Review.Count > 0 && Review.All(h => h.Why is null);

    /// <summary>Why the reviewer was left out of this run, or null when it runs (or was not going to run).</summary>
    public string? ReviewSkipNote => ReviewWouldRun && !ReviewRuns
        ? "The secondary review was not run: "
          + (Review.Count == 0 ? "its order has no usable provider" : "its order includes " + string.Join("; ", Review.Where(h => h.Why is not null).Select(h => h.Why)))
          + ". The scores are the primary grade. Record API credit for those providers, or authorise them (aicc.billing.authorised_providers), to include the review."
        : null;

    /// <summary>The refusal when no grading provider may serve the run; null when at least one can.</summary>
    public string? GradeRefusal()
    {
        if (GradeAllowed.Count > 0) return null;
        if (Grade.Count == 0)
        {
            return "Paused before anything was sent: the saved Writing grading order has no usable provider right now"
                   + (GradeSkipped.Count == 0 ? "" : " (" + string.Join("; ", GradeSkipped) + ")")
                   + ". Check the grading order on the AI Pipeline page. Nothing was charged.";
        }

        return "Paused before anything was sent: no provider on the live Writing grading order is funded in a way the platform can verify (" + string.Join("; ", Grade.Select(h => h.Why)) + "). "
               + "Record an API credit grant for the provider that should pay, or add the exact providers you accept to 'Providers authorised without verified API credit' "
               + "(aicc.billing.authorised_providers) on the Tunables page. Nothing was charged.";
    }
}

public interface IAiccWrFullRouteResolver
{
    /// <summary>Reads the grading order and the reviewer order as they stand now and the funding of every provider on them. Writes nothing and calls no provider.</summary>
    Task<AiccWrFullRoute> ResolveAsync(CancellationToken ct);
}

public sealed class AiccWrFullRouteResolver(
    IAiPipelineStore store, IAiCreditGuard creditGuard, IAiccLedgerService ledger, ILogger<AiccWrFullRouteResolver> logger, IWritingGradeReviewer? reviewer = null) : IAiccWrFullRouteResolver
{
    public async Task<AiccWrFullRoute> ResolveAsync(CancellationToken ct)
    {
        // The order the grader runs: the owner-saved plan, then the API credit guard. The account pool only reorders accounts inside one subscription group, so it never
        // changes which providers are on the route.
        var plan = await creditGuard.ApplyAsync(await store.ResolvePlanAsync(AiPipelineStageKeys.WritingGrade, ct), logger, ct);
        var grade = await ledger.CheckRouteAsync(plan.Hops.Select(h => h.Provider), ct);

        var reviewWouldRun = reviewer is not null && await reviewer.GetModeAsync(ct) == WritingReviewMode.Enforce;
        IReadOnlyList<AiccRouteHop> review = [];
        if (reviewWouldRun)
        {
            var reviewPlan = await creditGuard.ApplyAsync(await store.ResolvePlanAsync(AiPipelineStageKeys.WritingReview, ct), logger, ct);
            review = await ledger.CheckRouteAsync(reviewPlan.Hops.Select(h => h.Provider), ct);
        }

        return new AiccWrFullRoute(grade, plan.Skipped, review, reviewWouldRun);
    }
}
