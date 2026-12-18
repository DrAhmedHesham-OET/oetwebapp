using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Assessment;
using OetLearner.Api.Services.Reading;
using OetLearner.Api.Services.TutorBook;

namespace OetLearner.Api.Services;

public partial class LearnerService
{

    public async Task<object> GetBillingQuoteAsync(string userId, BillingQuoteRequest request, CancellationToken cancellationToken)
    {
        await EnsureUserAsync(userId, cancellationToken);
        var quote = await BuildBillingQuoteRecordingRefusalsAsync(userId, request, cancellationToken, persistQuote: true);
        // Ads funnel (1 Dec 2026): source, attribution and display currency, stored on the order (also when a saved quote is reused).
        var response = await ApplyAdsQuoteContextAsync(userId, request, quote, cancellationToken);
        if (TutorBookDigitalOffer.IsOffer(request.Offer))
        {
            await ApplyTutorBookDigitalOfferAsync(userId, response.QuoteId, cancellationToken);
        }
        return response;
    }

    /// <summary>
    /// Tags an order placed from the learner Tutor Book page with the "Digital edition coming soon" offer (owner brief 8 Dec 2026),
    /// after the server has checked it: the offer is open, the order contains the £45 Tutor Book package and the learner holds no
    /// reservation yet. The paid order then records the locked digital access once (<see cref="TutorBookDigitalOffer"/>).
    /// </summary>
    private async Task ApplyTutorBookDigitalOfferAsync(string userId, string quoteId, CancellationToken cancellationToken)
    {
        var quote = await db.BillingQuotes.FirstOrDefaultAsync(q => q.Id == quoteId && q.UserId == userId, cancellationToken);
        if (quote is null || quote.Status == BillingQuoteStatus.Completed) return;
        if (!await TutorBookDigitalOffer.ValidateForQuoteAsync(db, userId, quote, cancellationToken)) return;
        if (quote.OfferCode == TutorBookDigitalOffer.OfferCode) return;
        quote.OfferCode = TutorBookDigitalOffer.OfferCode;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<BillingPaymentStatusResponse> GetBillingPaymentStatusAsync(
        string userId,
        string? quoteId,
        string? sessionId,
        CancellationToken cancellationToken)
    {
        await EnsureUserAsync(userId, cancellationToken);

        BillingQuote? quote = null;
        if (!string.IsNullOrWhiteSpace(quoteId))
        {
            quote = await db.BillingQuotes.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == quoteId && x.UserId == userId, cancellationToken);
        }

        if (quote is null && !string.IsNullOrWhiteSpace(sessionId))
        {
            quote = await db.BillingQuotes.AsNoTracking()
                .FirstOrDefaultAsync(x => x.CheckoutSessionId == sessionId && x.UserId == userId, cancellationToken);
        }

        PaymentTransaction? transaction = null;
        if (quote is not null)
        {
            transaction = await db.PaymentTransactions.AsNoTracking()
                .Where(x => x.LearnerUserId == userId && (x.QuoteId == quote.Id || x.GatewayTransactionId == quote.CheckoutSessionId))
                .OrderByDescending(x => x.UpdatedAt)
                .FirstOrDefaultAsync(cancellationToken);
        }
        else if (!string.IsNullOrWhiteSpace(sessionId))
        {
            transaction = await db.PaymentTransactions.AsNoTracking()
                .FirstOrDefaultAsync(x => x.LearnerUserId == userId && x.GatewayTransactionId == sessionId, cancellationToken);
            if (transaction?.QuoteId is not null)
            {
                quote = await db.BillingQuotes.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == transaction.QuoteId && x.UserId == userId, cancellationToken);
            }
        }

        if (quote is null)
        {
            throw ApiException.NotFound("billing_payment_not_found", "Payment status was not found for this checkout.");
        }

        // Gateway safety net: the verified webhook callback is the primary fulfilment
        // path, but if it was missed, delayed or rejected the learner would stay
        // "pending" (or see the quote's 15-minute window read as "expired" — see
        // NormalizeBillingPaymentStatus) despite a successful charge at the gateway.
        // Whop is explicitly in scope here: the 15 Sep 2026 P0 was a real Whop charge
        // that settled while the local quote had already timed out. Verify directly
        // with the provider (server-to-server) and complete through the same
        // idempotent fulfilment a genuine webhook uses. Best-effort — failures fall
        // through to the normal read; the frontend keeps polling either way.
        transaction = await RecoverPendingPaymentAsync(quote, transaction, cancellationToken);

        return await BuildBillingPaymentStatusAsync(quote, transaction, userId, cancellationToken);
    }

    /// <summary>
    /// The same payment status resolved from a quote id alone, for the signed return-page token
    /// (<see cref="IPaymentReturnTokenService"/>): a payer whose browser has no learner session still has to see their own order
    /// settle. The token is the only way in - it names exactly one quote, so no other learner's order is reachable.
    /// </summary>
    public async Task<BillingPaymentStatusResponse> GetBillingPaymentStatusForQuoteAsync(string quoteId, CancellationToken cancellationToken)
    {
        var quote = await db.BillingQuotes.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == quoteId, cancellationToken)
            ?? throw ApiException.NotFound("billing_payment_not_found", "Payment status was not found for this checkout.");

        var transaction = await FindLatestTransactionAsync(quote, cancellationToken);
        transaction = await RecoverPendingPaymentAsync(quote, transaction, cancellationToken);

        return await BuildBillingPaymentStatusAsync(quote, transaction, quote.UserId, cancellationToken);
    }

    private Task<PaymentTransaction?> FindLatestTransactionAsync(BillingQuote quote, CancellationToken cancellationToken)
        => db.PaymentTransactions.AsNoTracking()
            .Where(x => x.LearnerUserId == quote.UserId && (x.QuoteId == quote.Id || x.GatewayTransactionId == quote.CheckoutSessionId))
            .OrderByDescending(x => x.UpdatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    private async Task<PaymentTransaction?> RecoverPendingPaymentAsync(
        BillingQuote quote,
        PaymentTransaction? transaction,
        CancellationToken cancellationToken)
    {
        if (transaction is null
            || string.Equals(transaction.Status, "completed", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(transaction.GatewayTransactionId))
        {
            return transaction;
        }

        var recoveredLive = string.Equals(transaction.Gateway, PaymentGatewayNames.Fawaterak, StringComparison.OrdinalIgnoreCase)
            ? await TryReconcilePendingFawaterakPaymentAsync(transaction, cancellationToken)
            : await TryReconcilePendingPaymentLiveAsync(transaction, cancellationToken);

        return recoveredLive ? await FindLatestTransactionAsync(quote, cancellationToken) : transaction;
    }

    private async Task<BillingPaymentStatusResponse> BuildBillingPaymentStatusAsync(
        BillingQuote quote,
        PaymentTransaction? transaction,
        string userId,
        CancellationToken cancellationToken)
    {
        await EnsureUserAsync(userId, cancellationToken);
        var quoteResponse = DeserializeQuoteResponse(quote);
        var invoice = await db.Invoices.AsNoTracking()
            .Where(x => x.UserId == userId && (x.QuoteId == quote.Id || x.CheckoutSessionId == quote.CheckoutSessionId))
            .OrderByDescending(x => x.IssuedAt)
            .FirstOrDefaultAsync(cancellationToken);
        var subscriptionItem = await db.SubscriptionItems.AsNoTracking()
            .Where(x => x.QuoteId == quote.Id || x.CheckoutSessionId == quote.CheckoutSessionId)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        // Ads funnel (1 Dec 2026): a verified payment held until registration is complete is paid, never "processing" forever.
        var status = quote.ActivationHeldForSetup ? "completed" : NormalizeBillingPaymentStatus(quote, transaction, DateTimeOffset.UtcNow);
        var metadata = JsonSupport.Deserialize<Dictionary<string, object?>>(transaction?.MetadataJson ?? "{}", new Dictionary<string, object?>());
        var productType = ReadString(metadata.GetValueOrDefault("productType"))
            ?? ReadString(metadata.GetValueOrDefault("product_type"))
            ?? (quote.PlanCode is not null ? "plan_purchase" : quoteResponse.Items.FirstOrDefault()?.Kind);

        var resolvedSubscriptionId = subscriptionItem?.SubscriptionId ?? quote.SubscriptionId;
        if (string.IsNullOrWhiteSpace(resolvedSubscriptionId) && !string.IsNullOrWhiteSpace(quote.SubscriptionId))
        {
            resolvedSubscriptionId = quote.SubscriptionId;
        }

        var purchasedAddOnCodes = JsonSupport.Deserialize<List<string>>(quote.AddOnCodesJson, []);
        var manualDeliveryRequired = purchasedAddOnCodes.Contains("tutor-book-addon", StringComparer.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(quote.PlanCode)
                && DeliveryMethods.RequiresManualFulfilment(
                    await ResolvePlanDeliveryMethodAsync(quote.PlanVersionId, quote.PlanCode, cancellationToken)));

        // A manual-delivery package among a cart's further packages makes the whole order a hand-over order.
        foreach (var extraPlan in DeserializeQuoteCatalogSnapshot(quote)?.ExtraPlans ?? [])
        {
            if (!manualDeliveryRequired
                && DeliveryMethods.RequiresManualFulfilment(
                    await ResolvePlanDeliveryMethodAsync(extraPlan.VersionId, extraPlan.Code, cancellationToken)))
            {
                manualDeliveryRequired = true;
            }
        }

        // Master Catalogue Flow A: a completed gateway payment for a regular
        // package (Products 1-29) still needs admin verification before the
        // package unlocks. Surface that state so the learner return page shows
        // "Pending Verification" + Send-on-WhatsApp instead of "access granted".
        var verificationRequired = false;
        if (!string.IsNullOrWhiteSpace(quote.PlanCode) && status == "completed" && resolvedSubscriptionId is not null)
        {
            var purchasedSubscription = await db.Subscriptions.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == resolvedSubscriptionId, cancellationToken);
            verificationRequired = string.Equals(
                purchasedSubscription?.FulfilmentStatus,
                FulfilmentStatuses.PendingVerification,
                StringComparison.OrdinalIgnoreCase)
                && purchasedSubscription?.Status != SubscriptionStatus.Active;
        }

        // An order for another candidate holds nothing for the buyer: say so instead of "your account has been updated".
        var heldForCandidate = status == "completed" ? CartBeneficiary.FromQuote(quote) : null;
        if (heldForCandidate is not null)
        {
            verificationRequired = true;
        }

        // Runtime-configurable support number (Admin > Settings > Support);
        // never hard-code the wa.me link here.
        string? whatsAppLink = null;
        if (manualDeliveryRequired || verificationRequired)
        {
            const string fallbackNumber = "447961725989";
            var configuredNumber = runtimeSettings is null
                ? null
                : (await runtimeSettings.GetAsync(cancellationToken)).Support.WhatsAppNumber;
            var digits = string.Concat((configuredNumber ?? fallbackNumber).Where(char.IsDigit));
            if (digits.Length == 0) digits = fallbackNumber;
            var proofMessage = Uri.EscapeDataString(
                $"Hello OET with Dr. Hesham, I have paid for {(quoteResponse.Items.Count > 1 ? string.Join(", ", quoteResponse.Items.Select(item => item.Name)) : quote.PlanCode ?? "my package")} (order {quote.Id}). Here is my payment receipt.");
            whatsAppLink = $"https://wa.me/{digits}?text={proofMessage}";
        }

        return new BillingPaymentStatusResponse(
            status,
            quote.Id,
            quote.CheckoutSessionId,
            productType,
            quote.PlanCode,
            purchasedAddOnCodes,
            quoteResponse.Items,
            quote.TotalAmount,
            quote.Currency,
            invoice?.Id,
            resolvedSubscriptionId,
            FailureReasonForBillingPaymentStatus(status),
            status == "completed" ? transaction?.UpdatedAt ?? invoice?.IssuedAt : null,
            quote.ExpiresAt,
            manualDeliveryRequired,
            manualDeliveryRequired ? whatsAppLink : null,
            verificationRequired,
            verificationRequired ? whatsAppLink : null,
            heldForCandidate is not null
                ? $"Payment received. This order is for {heldForCandidate.Name}, so nothing was added to your account. We will assign it to them and confirm by e-mail."
                : verificationRequired
                    ? "Payment received. Your order is Pending Verification. An admin will approve it shortly; you can also send your receipt on WhatsApp."
                    : null,
            ActivationHeldForSetup: quote.ActivationHeldForSetup);
    }

    public async Task<object> GetBillingExtrasAsync()
    {
        var addOns = await db.BillingAddOns.AsNoTracking()
            .Where(x => x.Status == BillingAddOnStatus.Active && (x.IsRecurring || x.GrantCredits > 0 || x.AppliesToAllPlans)
                && x.AddonKind != OetLearner.Api.Services.MockExams.MockExamCommerce.AddonKind)
            .OrderBy(x => x.DisplayOrder)
            .ThenBy(x => x.Price)
            .ToListAsync();

        return new
        {
            items = addOns.Select(x => new
            {
                id = x.Code,
                code = x.Code,
                name = x.Name,
                productType = x.IsRecurring ? "addon_purchase" : "review_credits",
                quantity = x.GrantCredits > 0 ? x.GrantCredits : Math.Max(1, x.QuantityStep),
                price = x.Price,
                currency = x.Currency,
                interval = x.Interval,
                status = x.Status.ToString().ToLowerInvariant(),
                description = x.Description,
                grantCredits = x.GrantCredits,
                durationDays = x.DurationDays,
                isRecurring = x.IsRecurring,
                appliesToAllPlans = x.AppliesToAllPlans,
                quantityStep = x.QuantityStep,
                maxQuantity = x.MaxQuantity,
                compatiblePlanCodes = JsonSupport.Deserialize<List<string>>(x.CompatiblePlanCodesJson, [])
            })
        };
    }

    /// <summary>
    /// Returns the AI Credits storefront catalog (<c>addonKind="ai_package"</c>)
    /// grouped into Full / Separate (listening, reading, writing, speaking) / Mock
    /// families for the billing module's "AI Credits" tab. Grouping is derived from
    /// the canonical <c>pkg_*</c> code prefix so no extra catalog column is required.
    /// Purchases flow through the same quote → checkout-session → webhook pipeline
    /// as every other add-on (<see cref="CreateCheckoutSessionAsync"/>).
    /// </summary>
    /// <summary>
    /// Public learner-billing copy overrides as a flat <c>{ key: value }</c> map. The page
    /// merges these over its in-code defaults, so an empty map renders every default string.
    /// </summary>
    public async Task<object> GetBillingContentAsync(CancellationToken ct)
    {
        var rows = await db.BillingContentStrings.AsNoTracking()
            .Select(x => new { x.Key, x.Value })
            .ToListAsync(ct);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in rows) map[row.Key] = row.Value;

        // The checkout promo box (admin-managed, owner brief 21 Nov 2026): publish only the LIVE featured campaign's code and text,
        // never the stored config, and only while its discount code is Active (so it disappears by itself when it ends or runs out).
        map.Remove(CheckoutPromoBox.Key);
        map.Remove(CheckoutPromoBox.LegacyKey);
        map.Remove(CheckoutPromoBox.LabelKey);
        var (settings, _, _) = await CheckoutPromoBox.LoadAsync(db, ct);
        var (live, _) = await CheckoutPromoBox.ResolveAsync(db, settings, ct);
        if (live is not null)
        {
            map[CheckoutPromoBox.LegacyKey] = live.Code;
            map[CheckoutPromoBox.LabelKey] = live.Label;
        }

        return map;
    }

    public async Task<object> GetAiPackagesAsync()
    {
        string[] canonicalCodes =
        [
            "pkg_quick_check", "pkg_exam_prep_pro", "pkg_oet_mastery",
            "pkg_mock_1", "pkg_mock_3", "pkg_mock_5",
            "pkg_listening_starter", "pkg_listening_standard", "pkg_listening_pro",
            "pkg_reading_starter", "pkg_reading_standard", "pkg_reading_pro",
            "pkg_writing_starter", "pkg_writing_standard", "pkg_writing_pro", SkillUltimatePackages.WritingCode,
            "pkg_speaking_starter", "pkg_speaking_standard", "pkg_speaking_pro", SkillUltimatePackages.SpeakingCode,
            // Ads funnel (1 Dec 2026): one add-on granting unlimited Listening AND Reading (one lot, one transaction).
            "pkg_lr_pro"
        ];
        var addOns = await db.BillingAddOns.AsNoTracking()
            .Where(x => x.Status == BillingAddOnStatus.Active
                        && x.AddonKind == "ai_package"
                        && canonicalCodes.Contains(x.Code))
            .OrderBy(x => x.DisplayOrder)
            .ThenBy(x => x.Price)
            .ToListAsync();

        var views = addOns.Select(ToAiPackageView).ToList();
        var currency = views.FirstOrDefault()?.Currency ?? "GBP";

        static object Project(AiPackageView v) => new
        {
            code = v.Code,
            name = v.Name,
            description = v.Description,
            price = v.Price,
            // Comparison ("was") price, admin-managed on the add-on; null unless one is set. Checkout always charges `price`.
            originalPrice = v.OriginalPrice,
            currency = v.Currency,
            credits = v.Credits,
            sharedCredits = v.SharedCredits,
            writingCredits = v.WritingCredits,
            speakingCredits = v.SpeakingCredits,
            mocks = v.Mocks,
            validityDays = v.ValidityDays,
            priorityQueue = v.PriorityQueue,
            unlimitedGrading = v.UnlimitedGrading,
            unlimitedListening = v.UnlimitedListening,
            unlimitedReading = v.UnlimitedReading,
            group = v.Group,
            features = v.Features,
        };

        return new
        {
            currency,
            full = views.Where(v => v.Group == "full").Select(Project).ToList(),
            separate = new
            {
                listening = views.Where(v => v.Group == "listening").Select(Project).ToList(),
                reading = views.Where(v => v.Group == "reading").Select(Project).ToList(),
                writing = views.Where(v => v.Group == "writing").Select(Project).ToList(),
                speaking = views.Where(v => v.Group == "speaking").Select(Project).ToList(),
            },
            mock = views.Where(v => v.Group == "mock").Select(Project).ToList(),
        };
    }

    private static AiPackageView ToAiPackageView(BillingAddOn x)
    {
        var extras = ReadAiPackageExtras(x.GrantEntitlementsJson);
        // Prefer the admin-configured group; fall back to code-prefix derivation for legacy seeded rows.
        var group = string.IsNullOrWhiteSpace(x.AiPackageGroup)
            ? ResolveAiPackageGroup(x.Code)
            : x.AiPackageGroup.Trim().ToLowerInvariant();
        var credits = extras.SharedCredits
            ?? extras.FlexibleCredits
            ?? x.GrantCredits;
        // FINAL 2026-09-06: Writing/Speaking activities cost 2 AI credits
        // each from any pool (dedicated, Flexible W/S, or Shared). A package is SOLD as
        // letters/cards but GRANTED as credits, so writingCredits/speakingCredits here are
        // LETTER / CARD counts (the field names are the storefront contract): writing_items /
        // speaking_items are already activity counts; every other source is a CREDIT count and is
        // converted, never shown raw as "letters".
        static int ToActivities(int creditCount, string? subtest = null) => creditCount / AiGradingCreditCost.CreditsPerActivity(subtest);
        var writingCredits = extras.WritingItems
            ?? (extras.WritingCredits is { } writingOnly ? ToActivities(writingOnly) : x.LettersGranted);
        var speakingCredits = extras.SpeakingItems
            ?? (extras.SpeakingCredits is { } speakingOnly ? ToActivities(speakingOnly, "speaking") : x.SessionsGranted);
        if (group == "writing" && writingCredits == 0) writingCredits = ToActivities(credits);
        if (group == "speaking" && speakingCredits == 0) speakingCredits = ToActivities(credits, "speaking");
        // `credits` falls back to the Flexible pool for display, so the Shared line is derived apart
        // from it: Flexible credits must never be advertised as the universal Shared pool.
        var sharedCredits = extras.SharedCredits ?? (extras.FlexibleCredits is null ? x.GrantCredits : 0);
        // Prefer admin-authored feature bullets; fall back to auto-generated copy when none stored.
        var features = ReadAiFeatures(x.AiFeaturesJson) ?? BuildAiPackageFeatures(
            group,
            sharedCredits,
            extras.FlexibleCredits ?? 0,
            writingCredits,
            speakingCredits,
            extras.Mocks,
            x.DurationDays,
            extras.PriorityQueue,
            extras.ListeningTests,
            extras.ReadingTests,
            extras.UnlimitedGrading);
        return new AiPackageView(
            x.Code, x.Name, x.Description ?? string.Empty,
            x.Price, x.Currency, credits, writingCredits,
            speakingCredits, extras.Mocks, x.DurationDays, extras.PriorityQueue,
            extras.UnlimitedGrading, extras.UnlimitedListening, extras.UnlimitedReading,
            group, features, extras.SharedCredits ?? 0, x.OriginalPriceGbp);
    }

    private static string ResolveAiPackageGroup(string code)
    {
        if (code.StartsWith("pkg_listening", StringComparison.OrdinalIgnoreCase)) return "listening";
        if (code.StartsWith("pkg_reading", StringComparison.OrdinalIgnoreCase)) return "reading";
        if (code.StartsWith("pkg_writing", StringComparison.OrdinalIgnoreCase)) return "writing";
        if (code.StartsWith("pkg_speaking", StringComparison.OrdinalIgnoreCase)) return "speaking";
        if (code.StartsWith("pkg_mock", StringComparison.OrdinalIgnoreCase)) return "mock";
        return "full";
    }

    private static IReadOnlyList<string> BuildAiPackageFeatures(
        string group,
        int sharedCredits,
        int flexibleCredits,
        int writingCredits,
        int speakingCredits,
        int mocks,
        int validityDays,
        bool priorityQueue,
        int? listeningTests,
        int? readingTests,
        bool unlimitedGrading)
    {
        var features = new List<string>();
        var validity = validityDays >= 180 ? "6-month validity" : $"{validityDays}-day validity";
        // Package Copy Overhaul (12 Oct 2026): the assessment and skill groups say "access", not "validity".
        var access = validityDays >= 180 ? "6-month access" : $"{validityDays}-day access";
        switch (group)
        {
            case "full":
                // FINAL 2026-09-06: candidates count attempts, not credits.
                // One attempt (1 letter OR 1 card) costs 2 AI credits.
                var perAttempt = AiGradingCreditCost.CreditsPerWritingOrSpeakingActivity;
                var attempts = flexibleCredits / perAttempt;
                // Only an explicit unlimited_grading grant advertises Unlimited (the ledger ignores any credit
                // counts on such a package); a package that simply carries no AI credits must not be sold as
                // unlimited.
                if (unlimitedGrading)
                {
                    features.Add("Unlimited Writing letter assessments and live virtual-patient Speaking role-plays");
                }
                else
                {
                    if (attempts > 0)
                        features.Add($"{attempts} flexible Writing or Speaking assessment attempt{(attempts == 1 ? string.Empty : "s")}"
                            // A leftover credit is not a whole attempt but is still granted: state the credit total.
                            + (flexibleCredits % perAttempt == 0 ? string.Empty : $" ({flexibleCredits} Flexible credits, {perAttempt} per attempt)"));
                    else if (flexibleCredits > 0)
                        features.Add($"{flexibleCredits} Flexible credit{(flexibleCredits == 1 ? string.Empty : "s")} for Writing or Speaking assessments ({perAttempt} credits fund one attempt)");
                    if (sharedCredits > 0)
                        features.Add($"{sharedCredits} Shared credit{(sharedCredits == 1 ? string.Empty : "s")} (Writing, Speaking, Listening or Reading)");
                }
                if (mocks > 0) features.Add($"{mocks} full mock exam{(mocks == 1 ? string.Empty : "s")} included");
                // Only advertise unlimited L&R when the package actually grants it (both allowances null = unlimited).
                if (listeningTests is null && readingTests is null)
                    features.Add("Unlimited Listening & Reading practice");
                if (listeningTests is not null)
                    features.Add($"{listeningTests} OET Listening practice exam{(listeningTests == 1 ? string.Empty : "s")}");
                if (readingTests is not null)
                    features.Add($"{readingTests} OET Reading practice exam{(readingTests == 1 ? string.Empty : "s")}");
                if (unlimitedGrading || flexibleCredits > 0)
                    features.Add("Writing letter assessments");
                if (priorityQueue) features.Add("Priority assessment queue");
                features.Add(access);
                break;
            case "writing":
                features.Add($"{writingCredits} OET Writing letter assessment{(writingCredits == 1 ? string.Empty : "s")}");
                features.Add("Every letter assessed against OET Writing criteria");
                features.Add("Detailed Writing Assessment Within 15 Minutes");
                features.Add("Based on Dr Hesham's lectures and exclusive Rulebook");
                features.Add("Criterion-by-criterion feedback aligned with OET Writing criteria");
                features.Add(access);
                break;
            case "speaking":
                features.Add($"{speakingCredits} live, interactive OET Speaking role-play card{(speakingCredits == 1 ? string.Empty : "s")}");
                features.Add("Talk with a live virtual patient in natural, native-like English");
                features.Add("Two-way dialogue that responds to your questions in real time");
                features.Add("Immersive clinical scenarios designed to recreate OET-style role-plays");
                features.Add("Practise empathy, signposting, reassurance and clear explanations");
                features.Add("Detailed transcript and feedback based on OET Speaking criteria");
                features.Add(access);
                break;
            case "listening":
                features.Add(listeningTests is null ? "Unlimited OET Listening practice during the access period" : $"{listeningTests} OET Listening practice exam{(listeningTests == 1 ? string.Empty : "s")}");
                features.Add("Automatic answer-key marking");
                features.Add(access);
                break;
            case "reading":
                features.Add(readingTests is null ? "Unlimited OET Reading practice during the access period" : $"{readingTests} OET Reading practice exam{(readingTests == 1 ? string.Empty : "s")}");
                features.Add("Automatic answer-key marking");
                features.Add(access);
                break;
            case "mock":
                features.Add($"{mocks} full mock exam{(mocks == 1 ? string.Empty : "s")}: all 4 subtests");
                features.Add("Writing + Speaking assessed with detailed feedback");
                features.Add("Listening + Reading auto-marked");
                features.Add("Separate from assessment credits");
                features.Add(validity);
                break;
        }
        return features;
    }

    /// <summary>
    /// Parses an admin-authored AI feature bullet list. Returns null (→ auto-generate fallback)
    /// when the JSON is empty, malformed, or contains no usable strings.
    /// </summary>
    private static IReadOnlyList<string>? ReadAiFeatures(string? aiFeaturesJson)
    {
        if (string.IsNullOrWhiteSpace(aiFeaturesJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(aiFeaturesJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            var features = new List<string>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String) continue;
                var text = item.GetString();
                if (!string.IsNullOrWhiteSpace(text)) features.Add(text.Trim());
            }
            return features.Count > 0 ? features : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static AiPackageExtras ReadAiPackageExtras(string? grantEntitlementsJson)
    {
        if (string.IsNullOrWhiteSpace(grantEntitlementsJson))
            return new(null, null, null, null, null, null, null, null, 0, false, false, false, false);
        try
        {
            using var doc = JsonDocument.Parse(grantEntitlementsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return new(null, null, null, null, null, null, null, null, 0, false, false, false, false);
            var root = doc.RootElement;
            var mocks = ReadInt(root, "mock_exams") ?? ReadInt(root, "mockFull") ?? 0;
            var pq = root.TryGetProperty("priority_queue", out var p) && p.ValueKind == JsonValueKind.True;
            var unlimitedGrading = root.TryGetProperty("unlimited_grading", out var grading)
                                   && grading.ValueKind == JsonValueKind.True;
            var unlimitedListening = IsExplicitNull(root, "listening_tests")
                || (root.TryGetProperty("unlimited_listening", out var ul) && ul.ValueKind == JsonValueKind.True);
            var unlimitedReading = IsExplicitNull(root, "reading_tests")
                || (root.TryGetProperty("unlimited_reading", out var ur) && ur.ValueKind == JsonValueKind.True);
            return new(
                ReadInt(root, "shared_credits"),
                ReadInt(root, "flexible_credits"),
                ReadInt(root, "writing_only_credits"),
                ReadInt(root, "speaking_only_credits"),
                ReadInt(root, "writing_items"),
                ReadInt(root, "speaking_items"),
                ReadNullableAllowance(root, "listening_tests"),
                ReadNullableAllowance(root, "reading_tests"),
                mocks,
                pq,
                unlimitedGrading,
                unlimitedListening,
                unlimitedReading);
        }
        catch (JsonException)
        {
            return new(null, null, null, null, null, null, null, null, 0, false, false, false, false);
        }
    }

    private static int? ReadInt(JsonElement root, string name)
        => root.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.Number
           && value.TryGetInt32(out var parsed)
            ? Math.Max(0, parsed)
            : null;

    private static int? ReadNullableAllowance(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Null) return null;
        return value.TryGetInt32(out var parsed) ? Math.Max(0, parsed) : null;
    }

    private static bool IsExplicitNull(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Null;

    private sealed record AiPackageExtras(
        int? SharedCredits,
        int? FlexibleCredits,
        int? WritingCredits,
        int? SpeakingCredits,
        int? WritingItems,
        int? SpeakingItems,
        int? ListeningTests,
        int? ReadingTests,
        int Mocks,
        bool PriorityQueue,
        bool UnlimitedGrading,
        bool UnlimitedListening,
        bool UnlimitedReading);

    private sealed record AiPackageView(
        string Code, string Name, string Description, decimal Price, string Currency,
        int Credits, int WritingCredits, int SpeakingCredits, int Mocks, int ValidityDays,
        bool PriorityQueue, bool UnlimitedGrading, bool UnlimitedListening, bool UnlimitedReading,
        string Group, IReadOnlyList<string> Features, int SharedCredits, decimal? OriginalPrice = null);

    public async Task<object> CreateCheckoutSessionAsync(string userId, CheckoutSessionCreateRequest request, CancellationToken cancellationToken)
    {
        var checkoutUser = await EnsureUserAsync(userId, cancellationToken);

        var normalizedProductType = (request.ProductType ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedProductType is not ("review_credits" or "plan_purchase" or "plan_upgrade" or "plan_downgrade" or "addon_purchase"))
        {
            throw ApiException.Validation(
                "unsupported_checkout_product",
                $"Unsupported checkout product '{request.ProductType}'.",
                [new ApiFieldError("productType", "unsupported", "Only supported learner checkout products can be purchased.")]);
        }

        if (request.Quantity <= 0)
        {
            throw ApiException.Validation(
                "invalid_checkout_quantity",
                "Checkout quantity must be greater than zero.",
                [new ApiFieldError("quantity", "invalid", "Choose a checkout quantity greater than zero.")]);
        }

        if (normalizedProductType is "plan_purchase" or "plan_upgrade" or "plan_downgrade" or "addon_purchase"
            && string.IsNullOrWhiteSpace(request.PriceId))
        {
            throw ApiException.Validation(
                "target_item_required",
                "A target plan or add-on id is required for this checkout.",
                [new ApiFieldError("priceId", "required", "Choose the plan or add-on you want to purchase.")]);
        }

        // No gateway sent: use the admin's MAIN gateway for the Global region (the checkout's default), not a fixed one.
        var gatewayLabel = string.IsNullOrWhiteSpace(request.Gateway)
            ? (paymentGatewayCatalog is null
                ? null
                : await paymentGatewayCatalog.GetMainGatewayAsync(PaymentGatewayRegions.Global, cancellationToken))
                ?? PaymentGatewayNames.Whop
            : request.Gateway.Trim().ToLowerInvariant();

        var normalizedAddOnCodes = NormalizeCodes(request.AddOnCodes);
        // A code repeated N times is a quantity of N (owner brief 13 Nov 2026): the order itself and its idempotency hash keep every repeat.
        var cartCodesWithQuantity = (request.AddOnCodes ?? []).Where(code => !string.IsNullOrWhiteSpace(code)).Select(code => code.Trim()).ToList();
        var idempotencyKey = NormalizeIdempotencyKey(request.IdempotencyKey);
        var idempotencyRequestHash = idempotencyKey is null
            ? null
            : ComputeIdempotencyRequestHash(new
            {
                userId,
                productType = normalizedProductType,
                request.Quantity,
                priceId = request.PriceId?.Trim(),
                couponCode = request.CouponCode?.Trim().ToUpperInvariant(),
                addOnCodes = cartCodesWithQuantity.OrderBy(code => code, StringComparer.OrdinalIgnoreCase).ToArray(),
                gateway = gatewayLabel,
                quoteId = request.QuoteId?.Trim(),
                parentSubscriptionId = request.ParentSubscriptionId?.Trim(),
                beneficiaryEmail = request.Beneficiary?.Email?.Trim().ToLowerInvariant()
            });
        if (idempotencyKey is not null && idempotencyRequestHash is not null)
        {
            var reservation = await ReservePaymentIdempotencyAsync(
                "checkout-session",
                idempotencyKey,
                userId,
                idempotencyRequestHash,
                cancellationToken);
            if (!reservation.ShouldProcess)
            {
                return reservation.CachedResponse!;
            }
        }

        BillingQuoteResponse quoteResponse;
        BillingQuote quoteEntity;
        var providerRequestReturned = false;
        var idempotencyCompleted = false;
        object? idempotencyResponse = null;
        try
        {
        if (!string.IsNullOrWhiteSpace(request.QuoteId))
        {
            quoteEntity = await db.BillingQuotes.FirstOrDefaultAsync(x => x.Id == request.QuoteId && x.UserId == userId, cancellationToken)
                ?? throw ApiException.NotFound("billing_quote_not_found", "The requested billing quote could not be found.");

            var now = DateTimeOffset.UtcNow;
            if (quoteEntity.ExpiresAt < now)
            {
                var releasedCouponKeys = await ReleasePreCheckoutCouponReservationsForQuoteAsync(quoteEntity, now, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                await RefreshCouponRedemptionCountsAsync(releasedCouponKeys, now, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                throw ApiException.Validation("billing_quote_expired", "This billing quote has expired.");
            }
            EnsureQuoteIsFulfillable(quoteEntity, now);

            // Duplicate-payment protection (owner brief 1 Dec 2026): a receipt already waiting for verification, or a payment
            // already verified, for this package (on this order or a duplicate of it) means "do not pay again" - a card or
            // gateway session must not open on top of it.
            var paymentStatus = await DuplicatePaymentGuard.StatusAsync(db, quoteEntity, cancellationToken);
            if (!paymentStatus.IsOpen)
            {
                throw ApiException.Validation(paymentStatus.ErrorCode, paymentStatus.Message);
            }

            // Bind the quote snapshot to the inbound request so a stale or swapped
            // quoteId cannot be reused with a different product, plan, coupon, or add-on.
            var quoteAddOnCodes = JsonSupport.Deserialize<List<string>>(quoteEntity.AddOnCodesJson, []);
            if (!string.IsNullOrWhiteSpace(request.PriceId))
            {
                var matchesPlan = !string.IsNullOrWhiteSpace(quoteEntity.PlanCode)
                    && string.Equals(quoteEntity.PlanCode, request.PriceId, StringComparison.OrdinalIgnoreCase);
                var matchesAddOn = quoteAddOnCodes.Any(code => string.Equals(code, request.PriceId, StringComparison.OrdinalIgnoreCase));
                if (!matchesPlan && !matchesAddOn)
                {
                    throw ApiException.Validation(
                        "quote_mismatch",
                        "The supplied priceId does not match the saved quote.",
                        [new ApiFieldError("priceId", "mismatch", "Refresh your quote before checking out.")]);
                }
            }

            if (!string.IsNullOrWhiteSpace(request.CouponCode)
                && !string.Equals(request.CouponCode, quoteEntity.CouponCode, StringComparison.OrdinalIgnoreCase))
            {
                throw ApiException.Validation(
                    "quote_mismatch",
                    "The supplied couponCode does not match the saved quote.",
                    [new ApiFieldError("couponCode", "mismatch", "Refresh your quote before checking out.")]);
            }

            // A multi-package cart sends its further course packages in the same list as its add-ons.
            var quoteExtraPlans = DeserializeQuoteCatalogSnapshot(quoteEntity)?.ExtraPlans ?? [];

            // The saved order decides who it is for. A client that names a different beneficiary than the one priced is stale
            // (it would otherwise be granted to the buyer while the screen says it is for a friend).
            var savedBeneficiary = CartBeneficiary.FromQuote(quoteEntity);
            var requestedBeneficiaryEmail = request.Beneficiary?.Email?.Trim();
            if (!string.IsNullOrWhiteSpace(requestedBeneficiaryEmail)
                && !string.Equals(savedBeneficiary?.Email, requestedBeneficiaryEmail, StringComparison.OrdinalIgnoreCase))
            {
                throw ApiException.Validation(
                    "quote_mismatch",
                    "The candidate named for this order does not match the saved quote.",
                    [new ApiFieldError("beneficiary", "mismatch", "Refresh your quote before checking out.")]);
            }
            if (normalizedAddOnCodes.Count > 0)
            {
                var requested = normalizedAddOnCodes.ToHashSet(StringComparer.OrdinalIgnoreCase);
                var saved = new HashSet<string>(quoteAddOnCodes.Concat(quoteExtraPlans.Select(extra => extra.Code)), StringComparer.OrdinalIgnoreCase);
                // An add-on-only cart carries its primary add-on in priceId, never in the extra codes the client sends.
                if (normalizedProductType == "addon_purchase" && !string.IsNullOrWhiteSpace(request.PriceId))
                {
                    saved.Remove(request.PriceId.Trim());
                }
                if (!requested.SetEquals(saved))
                {
                    throw ApiException.Validation(
                        "quote_mismatch",
                        "The supplied add-on codes do not match the saved quote.",
                        [new ApiFieldError("addOnCodes", "mismatch", "Refresh your quote before checking out.")]);
                }
            }

            // Re-run the profession / content-availability gate against the plan the
            // saved quote locked in. BuildBillingQuoteAsync already gates the fresh-quote
            // path below, but a stored quote skips it entirely — and the learner's
            // profession may have changed since the quote was built.
            // The profession gate describes the BUYER, so it does not apply to an order for another candidate.
            if (normalizedProductType is "plan_purchase" or "plan_upgrade" or "plan_downgrade"
                && !string.IsNullOrWhiteSpace(quoteEntity.PlanCode)
                && savedBeneficiary is null)
            {
                var quotedPlan = await FindBillingPlanAsync(quoteEntity.PlanCode, cancellationToken);
                if (quotedPlan is not null)
                {
                    await EnsurePlanMatchesLearnerProfessionAsync(checkoutUser, quotedPlan, cancellationToken);
                }

                foreach (var extra in quoteExtraPlans)
                {
                    var extraPlan = await FindBillingPlanAsync(extra.Code, cancellationToken);
                    if (extraPlan is not null)
                    {
                        await EnsurePlanMatchesLearnerProfessionAsync(checkoutUser, extraPlan, cancellationToken);
                    }
                }
            }

            quoteResponse = DeserializeQuoteResponse(quoteEntity);
        }
        else
        {
            quoteResponse = await BuildBillingQuoteRecordingRefusalsAsync(userId, new BillingQuoteRequest(
                normalizedProductType,
                request.Quantity,
                request.PriceId,
                request.CouponCode,
                cartCodesWithQuantity,
                request.ParentSubscriptionId,
                request.Beneficiary), cancellationToken, persistQuote: true);
            quoteEntity = await db.BillingQuotes.FirstAsync(x => x.Id == quoteResponse.QuoteId && x.UserId == userId, cancellationToken);
        }

        var purchaseTarget = quoteResponse.Items.FirstOrDefault()?.Code ?? quoteEntity.PlanCode ?? request.PriceId;
        await EnsureCheckoutGatewayAsync(gatewayLabel, cancellationToken);

        await using var orderLock = await LockOrderCheckoutAsync(quoteEntity.Id, cancellationToken);
        if (orderLock is not null)
        {
            // Another request may have opened (or paid) this order while we waited for the lock.
            await db.Entry(quoteEntity).ReloadAsync(cancellationToken);
            EnsureQuoteIsFulfillable(quoteEntity, DateTimeOffset.UtcNow);
        }

        // Bind the buyer's attribution to the order in this same unit of work, before the provider call (a campaign-bearing request replaces the
        // stored campaign, one without keeps it). Only the learner's own quote reaches here, so one learner can never stamp another's order.
        if (request.Attribution is { Count: > 0 }
            && OetLearner.Api.Services.AdsFunnel.AdsAttribution.Merge(quoteEntity.AttributionJson, request.Attribution) is { } mergedAttribution)
        {
            quoteEntity.AttributionJson = mergedAttribution;
        }

        // Every online gateway is open on every ads order (owner, 2 Dec 2026, final payment fixes). A gateway that cannot take the order
        // currency charges the amount LOCKED on the order at a fresh live rate (the same figure the page showed before payment); with no
        // live rate it refuses instead of charging a guessed amount.
        PayableAmount? lockedGatewayPayable = null;
        if (quoteEntity.Source == "ads_page" && serviceProvider?.GetService<IPayableAmountService>() is { } payableAmounts)
        {
            try
            {
                lockedGatewayPayable = await payableAmounts.ForGatewayAsync(quoteEntity.TotalAmount, quoteEntity.Currency, gatewayLabel, cancellationToken, quoteEntity.Id);
            }
            catch (FxUnavailableException ex)
            {
                logger?.LogWarning(ex, "No live exchange rate to charge order {QuoteId} through {Gateway}.", quoteEntity.Id, gatewayLabel);
                throw ApiException.ServiceUnavailable(
                    "payable_unavailable",
                    "We cannot confirm the exact amount for this payment method right now. Please choose another payment method or try again in a moment.",
                    retryable: true);
            }
        }

        if (quoteEntity.Status == BillingQuoteStatus.Applied && !string.IsNullOrWhiteSpace(quoteEntity.CheckoutSessionId))
        {
            var reusedCheckout = await TryReuseUnpaidCheckoutSessionAsync(
                userId,
                quoteEntity,
                quoteResponse,
                normalizedProductType,
                request.Quantity,
                gatewayLabel,
                cancellationToken);
            if (reusedCheckout is not null)
            {
                if (idempotencyKey is not null && idempotencyRequestHash is not null)
                {
                    await CompletePaymentIdempotencyAsync(
                        "checkout-session",
                        idempotencyKey,
                        userId,
                        idempotencyRequestHash,
                        reusedCheckout,
                        cancellationToken);
                }

                await db.SaveChangesAsync(cancellationToken);
                idempotencyCompleted = true;
                return reusedCheckout;
            }

            await SupersedeUnpaidCheckoutSessionAsync(userId, quoteEntity, cancellationToken);
        }

        PaymentIntentResult checkoutIntent;
        try
        {
            checkoutIntent = await paymentGateways.GetGateway(gatewayLabel).CreatePaymentIntentAsync(
            new CreatePaymentIntentRequest(
                UserId: userId,
                Amount: lockedGatewayPayable?.Amount ?? quoteEntity.TotalAmount,
                Currency: lockedGatewayPayable?.Currency ?? quoteEntity.Currency,
                ProductType: normalizedProductType,
                ProductId: quoteEntity.Id,
                Description: quoteResponse.Summary,
                                Metadata: new Dictionary<string, string>
                                {
                                        ["quote_id"] = quoteEntity.Id,
                                        ["product_type"] = normalizedProductType,
                                        ["purchase_target"] = purchaseTarget ?? string.Empty,
                                        ["user_id"] = userId,
                                        ["plan_code"] = quoteEntity.PlanCode ?? string.Empty,
                                        ["coupon_code"] = quoteEntity.CouponCode ?? string.Empty,
                                        ["add_on_codes"] = string.Join(',', JsonSupport.Deserialize<List<string>>(quoteEntity.AddOnCodesJson, [])),
                                        ["parent_subscription_id"] = request.ParentSubscriptionId ?? string.Empty,
                                        ["plan_version_id"] = quoteEntity.PlanVersionId ?? string.Empty,
                                        ["add_on_version_ids"] = quoteEntity.AddOnVersionIdsJson,
                                        ["coupon_version_id"] = quoteEntity.CouponVersionId ?? string.Empty
                                },
                                SuccessUrl: platformLinks.BuildWebUrl($"/billing/payment-return?status=success&gateway={Uri.EscapeDataString(gatewayLabel)}&quote={Uri.EscapeDataString(quoteEntity.Id)}&session={{CHECKOUT_SESSION_ID}}"),
                                    CancelUrl: platformLinks.BuildWebUrl($"/billing/payment-return?status=cancelled&gateway={Uri.EscapeDataString(gatewayLabel)}&quote={Uri.EscapeDataString(quoteEntity.Id)}"),
                                    IdempotencyKey: idempotencyKey),
                        cancellationToken);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("not configured", StringComparison.OrdinalIgnoreCase))
        {
            throw ApiException.Validation(
                "gateway_unavailable",
                "This payment method is temporarily unavailable. Please pay by card instead.",
                [new ApiFieldError("gateway", "unavailable", "Choose a different payment method.")]);
        }
        catch (PaymentGatewayApiException)
        {
            // The payment provider's API rejected the request (e.g. invalid key, declined
            // params). Surface a clean, retryable 503 instead of an opaque 500. The real
            // provider detail is already logged inside the gateway and is never shown to
            // learners.
            throw ApiException.ServiceUnavailable(
                "payment_gateway_error",
                "We couldn't start your payment right now. Please try again in a moment or choose another payment method.",
                retryable: true);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw ApiException.ServiceUnavailable(
                "payment_gateway_error",
                "We couldn't start your payment right now. Please try again in a moment or choose another payment method.",
                retryable: true);
        }
                        providerRequestReturned = true;

        quoteEntity.CheckoutSessionId = checkoutIntent.GatewayTransactionId;
        quoteEntity.Status = BillingQuoteStatus.Applied;

        var checkoutUrl = string.IsNullOrWhiteSpace(checkoutIntent.CheckoutUrl)
            ? platformLinks.BuildCheckoutUrl(
                checkoutIntent.GatewayTransactionId,
                normalizedProductType,
                request.Quantity,
                planId: quoteEntity.PlanCode,
                couponCode: quoteEntity.CouponCode,
                addOnCodes: JsonSupport.Deserialize<List<string>>(quoteEntity.AddOnCodesJson, []),
                quoteId: quoteEntity.Id)
            : checkoutIntent.CheckoutUrl;
        var response = BuildCheckoutSessionClientResponse(
            quoteEntity,
            quoteResponse,
            normalizedProductType,
            request.Quantity,
            gatewayLabel,
            checkoutIntent.GatewayTransactionId,
            checkoutUrl,
            checkoutIntent.ClientSecret,
            checkoutIntent.Status);
        idempotencyResponse = response;

        var paymentTransaction = await db.PaymentTransactions.FirstOrDefaultAsync(
            transaction => transaction.GatewayTransactionId == checkoutIntent.GatewayTransactionId,
            cancellationToken);
        if (paymentTransaction is null)
        {
            var now = DateTimeOffset.UtcNow;
            paymentTransaction = new PaymentTransaction
            {
                Id = Guid.NewGuid(),
                LearnerUserId = userId,
                Gateway = gatewayLabel,
                GatewayTransactionId = checkoutIntent.GatewayTransactionId,
                TransactionType = normalizedProductType is "plan_purchase" or "plan_upgrade" or "plan_downgrade"
                    ? "subscription_payment"
                    : "one_time_purchase",
                Status = "pending",
                Amount = quoteEntity.TotalAmount,
                Currency = quoteEntity.Currency,
                ProductType = normalizedProductType is "plan_purchase" or "plan_upgrade" or "plan_downgrade" ? "plan" : "addon",
                ProductId = purchaseTarget ?? quoteEntity.Id,
                QuoteId = quoteEntity.Id,
                PlanVersionId = quoteEntity.PlanVersionId,
                AddOnVersionIdsJson = quoteEntity.AddOnVersionIdsJson,
                CouponVersionId = quoteEntity.CouponVersionId,
                MetadataJson = SerializeCheckoutPaymentMetadata(
                    quoteEntity,
                    normalizedProductType,
                    checkoutIntent.ClientSecret,
                    purchaseTarget,
                    checkoutUrl),
                CreatedAt = now,
                UpdatedAt = now
            };
            db.PaymentTransactions.Add(paymentTransaction);
        }

        paymentTransaction.QuoteId = quoteEntity.Id;
        paymentTransaction.PlanVersionId = quoteEntity.PlanVersionId;
        paymentTransaction.AddOnVersionIdsJson = quoteEntity.AddOnVersionIdsJson;
        paymentTransaction.CouponVersionId = quoteEntity.CouponVersionId;
        paymentTransaction.MetadataJson = SerializeCheckoutPaymentMetadata(
            quoteEntity,
            normalizedProductType,
            checkoutIntent.ClientSecret,
            purchaseTarget,
            checkoutUrl);
        // Ads funnel (1 Dec 2026): what this gateway really charges when it converts the order currency (best effort, display only).
        if (lockedGatewayPayable is not null)
        {
            // An ads order charged in another currency: store the locked figure the page showed and the gateway was given.
            paymentTransaction.PayableAmount = lockedGatewayPayable.Amount;
            paymentTransaction.PayableCurrency = lockedGatewayPayable.Currency;
            paymentTransaction.FxRate = lockedGatewayPayable.FxRate;
        }
        else
        {
            await StampGatewayPayableAsync(paymentTransaction, gatewayLabel, cancellationToken);
        }

        var reservedRedemptions = await db.BillingCouponRedemptions
            .Where(redemption => redemption.QuoteId == quoteEntity.Id && redemption.Status == BillingRedemptionStatus.Reserved)
            .ToListAsync(cancellationToken);
        foreach (var redemption in reservedRedemptions)
        {
            redemption.CheckoutSessionId = checkoutIntent.GatewayTransactionId;
        }

        db.BillingEvents.Add(new BillingEvent
        {
            Id = $"bill-evt-{Guid.NewGuid():N}",
            UserId = userId,
            QuoteId = quoteEntity.Id,
            EventType = "checkout_session_created",
            EntityType = "CheckoutSession",
            EntityId = checkoutIntent.GatewayTransactionId,
            PayloadJson = JsonSupport.Serialize(new
            {
                productType = normalizedProductType,
                quantity = request.Quantity,
                planCode = quoteEntity.PlanCode,
                couponCode = quoteEntity.CouponCode,
                addOnCodes = JsonSupport.Deserialize<List<string>>(quoteEntity.AddOnCodesJson, []),
                totalAmount = quoteEntity.TotalAmount,
                currency = quoteEntity.Currency,
                gateway = gatewayLabel,
                status = checkoutIntent.Status
            }),
            OccurredAt = DateTimeOffset.UtcNow
        });

        if (idempotencyKey is not null && idempotencyRequestHash is not null)
        {
            await CompletePaymentIdempotencyAsync("checkout-session", idempotencyKey, userId, idempotencyRequestHash, response, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        idempotencyCompleted = true;

        await RecordEventAsync(userId, "checkout_started", new
        {
            productType = normalizedProductType,
            quantity = request.Quantity,
            targetPlanId = quoteEntity.PlanCode,
            couponCode = quoteEntity.CouponCode,
            quoteId = quoteEntity.Id,
            totalAmount = quoteEntity.TotalAmount,
            gateway = gatewayLabel
        }, cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        return response;
        }
        catch
        {
            if (idempotencyKey is not null && idempotencyRequestHash is not null && !idempotencyCompleted)
            {
                if (idempotencyResponse is not null)
                {
                    await TryCompletePaymentIdempotencyAsync("checkout-session", idempotencyKey, userId, idempotencyRequestHash, idempotencyResponse, cancellationToken);
                }
                else if (!providerRequestReturned)
                {
                    await RemovePaymentIdempotencyReservationAsync("checkout-session", idempotencyKey, cancellationToken);
                }
            }
            throw;
        }
    }

    private async Task<Dictionary<string, object?>?> GetIdempotentResponseAsync(string scope, string key, CancellationToken cancellationToken)
    {
        var record = await db.IdempotencyRecords.FirstOrDefaultAsync(x => x.Scope == scope && x.Key == key, cancellationToken);
        return record is null
            ? null
            : JsonSupport.Deserialize<Dictionary<string, object?>>(record.ResponseJson, new Dictionary<string, object?>());
    }

    /// <summary>
    /// One checkout at a time per order: concurrent clicks and retries wait here and then reuse the checkout the first one opened,
    /// instead of creating a second provider invoice. A session-level advisory lock, because the provider call sits between saves.
    /// </summary>
    private async Task<IAsyncDisposable?> LockOrderCheckoutAsync(string quoteId, CancellationToken cancellationToken)
    {
        if (!db.Database.IsNpgsql()) return null;
        var key = $"checkout-create:{quoteId}";
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_lock(hashtextextended({key}, 0));", cancellationToken);
        }
        catch
        {
            await db.Database.CloseConnectionAsync();
            throw;
        }

        return new OrderCheckoutLock(db, key);
    }

    private sealed class OrderCheckoutLock(LearnerDbContext context, string key) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await context.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_unlock(hashtextextended({key}, 0));");
            }
            finally
            {
                // Returning the connection to the pool resets the session, which releases the lock even if the unlock failed.
                await context.Database.CloseConnectionAsync();
            }
        }
    }

    private sealed record PaymentIdempotencyReservation(bool ShouldProcess, Dictionary<string, object?>? CachedResponse);

    private static string? NormalizeIdempotencyKey(string? key)
    {
        var normalized = key?.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        if (normalized.Length > PaymentIdempotencyKeyMaxLength || !PaymentIdempotencyKeyRegex.IsMatch(normalized))
        {
            throw ApiException.Validation(
                "invalid_idempotency_key",
                $"Idempotency keys must be 1-{PaymentIdempotencyKeyMaxLength} ASCII token characters.",
                [new ApiFieldError("idempotencyKey", "invalid", "Use letters, numbers, dots, underscores, colons, or hyphens only.")]);
        }

        return normalized;
    }

    private static string ComputeIdempotencyRequestHash(object payload)
    {
        var json = JsonSupport.Serialize(payload);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private async Task<PaymentIdempotencyReservation> ReservePaymentIdempotencyAsync(
        string scope,
        string key,
        string userId,
        string requestHash,
        CancellationToken cancellationToken)
    {
        var existing = await db.IdempotencyRecords.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Scope == scope && x.Key == key, cancellationToken);
        if (existing is not null)
        {
            return ReadPaymentIdempotencyRecord(existing, userId, requestHash);
        }

        var record = new IdempotencyRecord
        {
            Id = $"idem-{Guid.NewGuid():N}",
            Scope = scope,
            Key = key,
            ResponseJson = CreatePaymentIdempotencyEnvelope(userId, requestHash, "processing", response: null),
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.IdempotencyRecords.Add(record);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return new PaymentIdempotencyReservation(true, null);
        }
        catch (DbUpdateException)
        {
            db.Entry(record).State = EntityState.Detached;
            existing = await db.IdempotencyRecords.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Scope == scope && x.Key == key, cancellationToken);
            if (existing is not null)
            {
                return ReadPaymentIdempotencyRecord(existing, userId, requestHash);
            }

            throw;
        }
    }

    private PaymentIdempotencyReservation ReadPaymentIdempotencyRecord(
        IdempotencyRecord record,
        string userId,
        string requestHash)
    {
        using var document = JsonDocument.Parse(record.ResponseJson);
        var root = document.RootElement;

        if (!root.TryGetProperty("idempotency", out var idempotency))
        {
            return new PaymentIdempotencyReservation(
                false,
                JsonSupport.Deserialize<Dictionary<string, object?>>(record.ResponseJson, new Dictionary<string, object?>()));
        }

        var storedUserId = idempotency.TryGetProperty("userId", out var userIdElement) ? userIdElement.GetString() : null;
        var storedRequestHash = idempotency.TryGetProperty("requestHash", out var hashElement) ? hashElement.GetString() : null;
        if (!string.Equals(storedUserId, userId, StringComparison.Ordinal)
            || !string.Equals(storedRequestHash, requestHash, StringComparison.Ordinal))
        {
            throw ApiException.Conflict(
                "idempotency_key_reused",
                "This idempotency key was already used for a different billing request.",
                [new ApiFieldError("idempotencyKey", "reused", "Generate a new idempotency key for a changed request.")]);
        }

        var status = idempotency.TryGetProperty("status", out var statusElement) ? statusElement.GetString() : null;
        if (string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase)
            && root.TryGetProperty("response", out var response)
            && response.ValueKind != JsonValueKind.Null)
        {
            var cached = JsonSerializer.Deserialize<Dictionary<string, object?>>(response.GetRawText())
                ?? new Dictionary<string, object?>();
            return new PaymentIdempotencyReservation(false, cached);
        }

        throw ApiException.Conflict(
            "idempotency_in_progress",
            "A billing request with this idempotency key is still being prepared. Please retry shortly.",
            [new ApiFieldError("idempotencyKey", "in_progress", "Retry the same request in a few seconds.")]);
    }

    private async Task CompletePaymentIdempotencyAsync(
        string scope,
        string key,
        string userId,
        string requestHash,
        object response,
        CancellationToken cancellationToken)
    {
        var record = await db.IdempotencyRecords
            .FirstOrDefaultAsync(x => x.Scope == scope && x.Key == key, cancellationToken);
        if (record is null)
        {
            return;
        }

        ReadPaymentIdempotencyRecordForCompletion(record, userId, requestHash);
        record.ResponseJson = CreatePaymentIdempotencyEnvelope(userId, requestHash, "completed", response);
    }

    private async Task TryCompletePaymentIdempotencyAsync(
        string scope,
        string key,
        string userId,
        string requestHash,
        object response,
        CancellationToken cancellationToken)
    {
        try
        {
            db.ChangeTracker.Clear();
            await CompletePaymentIdempotencyAsync(scope, key, userId, requestHash, response, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // Preserve the original billing error. A later retry with the same
            // provider idempotency key can still recover at the gateway layer.
        }
    }

    private static void ReadPaymentIdempotencyRecordForCompletion(
        IdempotencyRecord record,
        string userId,
        string requestHash)
    {
        using var document = JsonDocument.Parse(record.ResponseJson);
        if (!document.RootElement.TryGetProperty("idempotency", out var idempotency))
        {
            return;
        }

        var storedUserId = idempotency.TryGetProperty("userId", out var userIdElement) ? userIdElement.GetString() : null;
        var storedRequestHash = idempotency.TryGetProperty("requestHash", out var hashElement) ? hashElement.GetString() : null;
        if (!string.Equals(storedUserId, userId, StringComparison.Ordinal)
            || !string.Equals(storedRequestHash, requestHash, StringComparison.Ordinal))
        {
            throw ApiException.Conflict("idempotency_key_reused", "This idempotency key belongs to a different request.");
        }
    }

    private async Task RemovePaymentIdempotencyReservationAsync(string scope, string key, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var record = await db.IdempotencyRecords.FirstOrDefaultAsync(x => x.Scope == scope && x.Key == key, cancellationToken);
        if (record is null)
        {
            return;
        }

        db.IdempotencyRecords.Remove(record);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static string CreatePaymentIdempotencyEnvelope(
        string userId,
        string requestHash,
        string status,
        object? response)
        => JsonSupport.Serialize(new
        {
            idempotency = new
            {
                version = "payment-v1",
                userId,
                requestHash,
                status
            },
            response
        });

    private async Task SaveIdempotentResponseAsync(string scope, string key, object response, CancellationToken cancellationToken)
    {
        var exists = await db.IdempotencyRecords.AnyAsync(x => x.Scope == scope && x.Key == key, cancellationToken);
        if (exists)
        {
            return;
        }

        db.IdempotencyRecords.Add(new IdempotencyRecord
        {
            Id = $"idem-{Guid.NewGuid():N}",
            Scope = scope,
            Key = key,
            ResponseJson = JsonSupport.Serialize(response),
            CreatedAt = DateTimeOffset.UtcNow
        });
    }
}
