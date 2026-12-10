using System.Data;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Content;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// Universal proof-of-payment workflow — every order carries exactly one
/// <see cref="ManualPaymentRequest"/> row. Learners upload proof for offline
/// methods (bank transfer / Vodafone Cash / InstaPay / Fawry / Wise / …) and an
/// admin approves it to grant the same access an online payment would; card
/// gateways get a system-minted receipt instead (<see cref="CreateGatewayReceiptAsync"/>).
/// </summary>
public interface IManualPaymentService
{
    /// <summary>
    /// Stores a transfer screenshot / receipt privately and returns its proof id. The submission references that id
    /// (<see cref="ManualPaymentSubmitRequest.ProofId"/>), so a claim can never exist without a finished upload.
    /// Validates file type (magic bytes), size and ownership; never trusts a client file name or URL.
    /// </summary>
    Task<ManualPaymentProofUpload> UploadProofAsync(string userId, byte[] proofBytes, CancellationToken ct);

    /// <summary>The learner's OWN proof file (private; null when the proof is not theirs or has no file).</summary>
    Task<(byte[] Bytes, string ContentType)?> ReadOwnProofAsync(string userId, string requestId, CancellationToken ct);

    /// <summary>
    /// Saves a manual-payment claim as Pending Verification. Server-enforced: a configured, active payment method AND a
    /// finished proof upload are required (a missing one is refused with its own code, whatever the client did), the
    /// amount must equal the order the server priced, one order has one live claim (a repeat of the same file returns
    /// the same row), and nothing is activated - an authorised admin verifies the funds first.
    /// </summary>
    Task<ManualPaymentRequest> SubmitAsync(string userId, ManualPaymentSubmitRequest request, byte[] proofBytes, CancellationToken ct);
    Task<ManualPaymentRequest> ApproveAsync(string requestId, string adminId, string? notes, CancellationToken ct, string? adminName = null);
    Task<ManualPaymentRequest> RejectAsync(string requestId, string adminId, string reason, CancellationToken ct, string? adminName = null);

    /// <summary>Move a request between the non-terminal states (<c>pending</c> ↔
    /// <c>needs_review</c>), or re-open a <c>rejected</c> one back to <c>pending</c>
    /// (a mis-clicked Reject must be recoverable). <c>approved</c>/<c>paid</c> stay
    /// terminal — money has already been recognised and access granted.</summary>
    Task<ManualPaymentRequest> SetStatusAsync(string requestId, string adminId, string targetStatus, string? notes, CancellationToken ct, string? adminName = null);

    /// <summary>Mint the proof row for a completed card-gateway payment, so the admin
    /// dashboard shows one record per order regardless of how it was paid. Idempotent on
    /// <see cref="PaymentTransaction.Id"/>.
    ///
    /// Does NOT call SaveChanges — the row is added to the caller's unit of work
    /// (the checkout-completion path mutates the subscription in the same transaction
    /// and must commit the receipt atomically with it).</summary>
    Task<ManualPaymentRequest> CreateGatewayReceiptAsync(
        string userId,
        PaymentTransaction transaction,
        string courseName,
        string? courseId,
        string? subscriptionId = null,
        CancellationToken ct = default);

    /// <summary>Release a pending offline order whose payment was confirmed out-of-band,
    /// without an uploaded file. Records who waived it, when, and why, plus an AuditEvent.
    /// The request stays pending — the admin still has to approve it.</summary>
    Task<ManualPaymentRequest> WaiveProofAsync(string requestId, string adminId, string adminName, string reason, CancellationToken ct);
}

/// <summary>A finished proof upload: the id the submission references, and what the server detected the file to be.</summary>
public sealed record ManualPaymentProofUpload(string ProofId, string ContentType, long SizeBytes);

public sealed record ManualPaymentSubmitRequest(
    string? QuoteId,
    decimal AmountAmount,
    string Currency,
    string Method,
    string? Reference,
    string? ProofUrl,
    string CandidateFullName,
    string CandidateEmail,
    string? CandidateWhatsApp,
    string CourseName,
    string? CourseId,
    string PaymentCategory,
    string? ProofId = null);

public sealed class ManualPaymentService : IManualPaymentService
{
    // SQLite (desktop runtime) has no cross-process advisory locks; PostgreSQL uses a transaction-scoped one below.
    private static readonly SemaphoreSlim NonPostgresSubmitGate = new(1, 1);

    private readonly LearnerDbContext _db;
    private readonly IFileStorage _storage;
    private readonly IBillingNotificationDispatcher? _notifier;
    private readonly ILogger<ManualPaymentService>? _logger;
    private readonly IAiPackageCreditService? _aiPackageCredits;
    private readonly IServiceProvider? _services;
    private readonly NotificationService? _notifications;

    /// <summary>Fallback method allowlist used only when the PaymentMethodConfigs
    /// table is empty. Mirrors the seed in 20260620120000_AddPaymentMethodConfig,
    /// as updated by 20261227090000_FinalDeveloperBriefPaymentMethods (Stripe,
    /// PayPal Business and Monzo retired; the HSBC/Lloyds/Barclays UK+International
    /// bank-transfer routes added). Automatic gateways are never manual methods.</summary>
    private static readonly string[] KnownMethodKeys =
    {
        "instapay_qr_link",
        "vodafone_cash_fawry",
        "qnb_egypt",
        "hsbc_uk_transfer",
        "hsbc_international_transfer",
        "lloyds_uk_transfer",
        "lloyds_international_transfer",
        "barclays_uk_transfer",
        "barclays_international_transfer",
    };

    public ManualPaymentService(
        LearnerDbContext db,
        IFileStorage storage,
        IBillingNotificationDispatcher? notifier = null,
        ILogger<ManualPaymentService>? logger = null,
        IAiPackageCreditService? aiPackageCredits = null,
        IServiceProvider? services = null,
        NotificationService? notifications = null)
    {
        _db = db;
        _storage = storage;
        _notifier = notifier;
        _logger = logger;
        _services = services;
        _notifications = notifications;
        _aiPackageCredits = aiPackageCredits ?? new AiPackageCreditService(db, NullLogger<AiPackageCreditService>.Instance);
    }

    /// <summary>Admin note on a receipt the learner replaced with a corrected file (also how the alert scan recognises a correction).</summary>
    public const string SupersededNote = "Superseded by a newer proof submitted by the learner.";

    private static readonly System.Text.RegularExpressions.Regex ProofIdPattern =
        new("^[0-9a-f]{32}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    public async Task<ManualPaymentProofUpload> UploadProofAsync(string userId, byte[] proofBytes, CancellationToken ct)
    {
        ValidateProofBytes(proofBytes);

        var proofId = Guid.NewGuid().ToString("N");
        await using (var stream = new MemoryStream(proofBytes))
        {
            await _storage.WriteAsync(ProofUploadKey(userId, proofId), stream, ct);
        }

        return new ManualPaymentProofUpload(proofId, ManualPaymentProof.SniffContentType(proofBytes), proofBytes.Length);
    }

    public async Task<(byte[] Bytes, string ContentType)?> ReadOwnProofAsync(string userId, string requestId, CancellationToken ct)
    {
        var key = await _db.ManualPaymentRequests.AsNoTracking()
            .Where(r => r.Id == requestId && r.UserId == userId && r.Kind == PaymentProofKinds.LearnerUpload)
            .Select(r => r.ProofUrl)
            .FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(key) || !await _storage.ExistsAsync(key, ct))
        {
            return null;
        }

        var bytes = await ReadAllAsync(key, ct);
        return (bytes, ManualPaymentProof.SniffContentType(bytes));
    }

    public async Task<ManualPaymentRequest> SubmitAsync(string userId, ManualPaymentSubmitRequest request, byte[] proofBytes, CancellationToken ct)
    {
        // 1. Method: required on the server, and it must be a configured destination that is switched on.
        var methodKey = (request.Method ?? string.Empty).Trim();
        if (methodKey.Length == 0)
        {
            throw new ManualPaymentException(
                "manual_payment_method_required",
                "Choose how you paid - the bank or wallet you sent the money to - before you submit.");
        }

        // 2. Proof: required on the server. The learner uploads first and submits the proof id, so a claim can only
        //    exist behind a finished upload; inline bytes remain for older clients. A proof id wins over inline bytes.
        string? uploadedKey = null;
        var proofId = request.ProofId?.Trim();
        if (!string.IsNullOrEmpty(proofId))
        {
            (proofBytes, uploadedKey) = await ReadUploadedProofAsync(userId, proofId, ct);
        }
        if (proofBytes is null || proofBytes.Length == 0)
        {
            throw new ManualPaymentException(
                "manual_payment_proof_required",
                "Upload your transfer screenshot or receipt before you submit.");
        }
        ValidateProofBytes(proofBytes);

        // 3. Who is paying: the registered account wins over whatever the page sent.
        var account = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        var fullName = FirstNonBlank(account?.DisplayName, request.CandidateFullName);
        var email = FirstNonBlank(account?.Email, request.CandidateEmail);
        if (fullName.Length == 0 || email.Length == 0)
        {
            throw new ManualPaymentException(
                "manual_payment_identity_required",
                "Your name and registered email are required to submit a payment.");
        }
        fullName = Truncate(fullName, 128);
        email = Truncate(email, 256);

        // 4. The order. The saved quote is the single source of items and money: the page's own amount is a hint that
        //    must match it, and the item names come from the quote, never from the cart or the primary plan.
        var quoteId = string.IsNullOrWhiteSpace(request.QuoteId) ? null : request.QuoteId.Trim();
        var courseId = string.IsNullOrWhiteSpace(request.CourseId) ? null : request.CourseId.Trim();
        if (courseId is { Length: > 64 })
        {
            // ManualPaymentRequest.CourseId is varchar(64): refuse here instead of failing the save with a 500.
            throw new ManualPaymentException(
                "manual_payment_course_invalid",
                "The package reference is not valid. Go back to checkout and choose the bank transfer again.");
        }
        BillingQuote? quote = null;
        if (quoteId is null)
        {
            // Brief 13 Nov 2026 (PAY-02): a claim is made against the immutable order locked at checkout, so every item and
            // the amount are the server's, never the page's. (Master Catalogue §6 Flow B, owner 2026-10-25: every package,
            // AI / practice / mock ones included, is payable by every route and granted on approval through
            // IOfflineOrderFulfilment - which needs this saved quote to know what to grant.)
            throw new ManualPaymentException(
                "manual_payment_order_required",
                "Open this package from its checkout page to pay by bank transfer, InstaPay or Vodafone Cash, so the payment is linked to your order and your access can be activated once it is verified.");
        }

        quote = await _db.BillingQuotes.AsNoTracking().FirstOrDefaultAsync(q => q.Id == quoteId && q.UserId == userId, ct)
            ?? throw new ManualPaymentException(
                "manual_payment_order_not_found",
                "We could not find this order. Go back to checkout and choose the bank transfer again.");
        if (quote.Status == BillingQuoteStatus.Completed)
        {
            throw new ManualPaymentException("manual_payment_order_closed", "This order has already been paid and activated.");
        }

        decimal amount;
        string currency;
        if (quote is not null)
        {
            // The amount sent must be the total the SERVER priced for this order (owner handover 2 Nov 2026, sections 09
            // and 10): a discount code lowers that total on the server, so a hand-edited amount can neither under-pay
            // nor hide a wrong price.
            amount = quote.TotalAmount;
            currency = quote.Currency;
            var amountDiffers = request.AmountAmount > 0m && Math.Abs(request.AmountAmount - quote.TotalAmount) >= 0.005m;
            var currencyDiffers = !string.IsNullOrWhiteSpace(request.Currency)
                && !string.Equals(request.Currency.Trim(), quote.Currency, StringComparison.OrdinalIgnoreCase);
            if (amountDiffers || currencyDiffers)
            {
                throw new ManualPaymentException(
                    "manual_payment_amount_mismatch",
                    $"The amount must match your order total of {quote.Currency} {quote.TotalAmount:0.00}. Go back to checkout and choose the bank transfer again so the amount is filled in for you.");
            }
        }
        else
        {
            amount = request.AmountAmount;
            currency = (request.Currency ?? string.Empty).Trim();
        }
        // currency is varchar(8) on the proof row: a longer client-supplied value is refused instead of failing the save.
        if (amount <= 0m || currency.Length == 0 || currency.Length > 8)
        {
            throw new ManualPaymentException("manual_payment_amount_required", "The order amount and currency are required.");
        }

        var order = quote is null ? null : ManualPaymentOrder.FromQuote(quote);
        var courseName = order is null
            ? (request.CourseName ?? string.Empty).Trim()
            : ManualPaymentOrder.CourseSummary(order.Items);
        if (courseName.Length == 0)
        {
            throw new ManualPaymentException("manual_payment_course_required", "The package name is required.");
        }
        courseName = Truncate(courseName, 128);

        // 5. The destination. Accepted methods are the ACTIVE PaymentMethodConfig rows (what the admin switched on in
        //    settings): a bank that is not enabled cannot be chosen. Only a table with no rows at all (a deploy-order
        //    race before the seed migration ran) falls back to the seeded keys, so a valid request is never refused
        //    for a missing seed, while a table the admin has emptied or switched off never resurrects a bank.
        if (ManualPaymentMethods.IsAutomaticGateway(methodKey))
        {
            throw MethodUnavailable();
        }
        var configs = await _db.PaymentMethodConfigs.AsNoTracking().ToListAsync(ct);
        PaymentMethodConfig? method = null;
        string canonicalMethod;
        if (configs.Count == 0)
        {
            canonicalMethod = KnownMethodKeys.FirstOrDefault(k => string.Equals(k, methodKey, StringComparison.OrdinalIgnoreCase))
                ?? throw MethodUnavailable();
        }
        else
        {
            method = configs.FirstOrDefault(m => m.IsActive && string.Equals(m.Key, methodKey, StringComparison.OrdinalIgnoreCase))
                ?? throw MethodUnavailable();
            canonicalMethod = method.Key;
        }

        // 6. Optional details.
        var reference = (request.Reference ?? string.Empty).Trim();
        if (reference.Length > 128)
        {
            throw new ManualPaymentException("manual_payment_reference_too_long", "The transfer reference must be 128 characters or fewer.");
        }
        var whatsApp = Truncate((request.CandidateWhatsApp ?? string.Empty).Trim(), 64);
        var paymentCategory = NormalizePaymentCategory(method?.Category ?? request.PaymentCategory);

        // What this method is paid in (for example EGP for InstaPay on a GBP order), computed on the server from the method,
        // never taken from the page (ads funnel spec 1 Dec 2026). A missing rate leaves it blank; it never blocks the claim.
        PayableAmount? payable = null;
        if (_services?.GetService<IPayableAmountService>() is { } payableAmounts)
        {
            try
            {
                payable = await payableAmounts.ForManualMethodAsync(amount, currency, canonicalMethod, ct, quoteId);
            }
            catch (FxUnavailableException ex)
            {
                _logger?.LogWarning(ex, "No exchange rate for the payable amount of order {QuoteId} ({Method}).", quoteId, canonicalMethod);
            }
        }

        var hashHex = Convert.ToHexString(SHA256.HashData(proofBytes)).ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;

        // 7. Save under a per-order lock so a double tap, a retry or two devices cannot create two live claims.
        var isPostgres = _db.Database.IsNpgsql();
        if (!isPostgres)
        {
            await NonPostgresSubmitGate.WaitAsync(ct);
        }

        try
        {
            await using var transaction = isPostgres && _db.Database.CurrentTransaction is null
                ? await _db.Database.BeginTransactionAsync(ct)
                : null;
            if (isPostgres)
            {
                // One lock per candidate, not per order: a refreshed checkout opens a sibling order for the same package, and two
                // receipts sent at the same moment against two siblings must still be seen one after the other (owner brief 1 Dec 2026).
                var lockKey = $"manual-payment-submit:{userId}";
                await _db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0));",
                    ct);
            }

            // Duplicate-payment protection: a receipt already waiting for (or a payment already verified on) another order of the
            // SAME package by this candidate answers for this one too. A second receipt is not stored and nothing is sent twice.
            var coverage = await DuplicatePaymentGuard.StatusAsync(_db, quote!, ct);
            if (!coverage.IsOpen && !string.Equals(coverage.CoveringOrderId, quote!.Id, StringComparison.Ordinal))
            {
                throw new ManualPaymentException(coverage.ErrorCode, coverage.Message);
            }

            // A proof file is evidence for exactly one order. Reject it when it has already been used by anyone else,
            // or by this learner against a *different* order - one receipt must not pay for two packages.
            // Re-uploading against the same order (fixing a typo, an admin asked for a resubmit) stays allowed.
            var priorUses = await _db.ManualPaymentRequests
                .Where(r => r.ProofHashHex == hashHex)
                .Select(r => new { r.Id, r.UserId, r.QuoteId, r.CourseId })
                .ToListAsync(ct);

            var otherUserUse = priorUses.FirstOrDefault(u => !string.Equals(u.UserId, userId, StringComparison.Ordinal));
            if (otherUserUse is not null)
            {
                throw new ManualPaymentException(
                    "manual_payment_duplicate_proof",
                    "Duplicate proof detected: this file has already been submitted for another account. Upload your own transfer receipt.");
            }

            var otherOrderUse = priorUses.FirstOrDefault(u => !IsSameOrder(u.QuoteId, u.CourseId, quoteId, courseId));
            if (otherOrderUse is not null)
            {
                throw new ManualPaymentException(
                    "manual_payment_duplicate_proof",
                    $"Duplicate proof detected (already submitted for a different order as {otherOrderUse.Id}).");
            }

            // One order, one live claim. A repeat of the SAME file is the same submission (returned as is, nothing sent
            // twice); a NEW file replaces the waiting one; a paid order or one being decided right now is closed.
            var liveClaims = quoteId is null
                ? new List<ManualPaymentRequest>()
                : await _db.ManualPaymentRequests
                    .Where(r => r.UserId == userId
                        && r.QuoteId == quoteId
                        && r.Kind == PaymentProofKinds.LearnerUpload
                        && (r.Status == "pending" || r.Status == "needs_review" || r.Status == "processing"
                            || r.Status == "approved" || r.Status == "paid"))
                    .ToListAsync(ct);
            if (liveClaims.Any(r => r.Status is "approved" or "paid"))
            {
                throw new ManualPaymentException("manual_payment_order_closed", "This order has already been paid and activated.");
            }
            if (liveClaims.Any(r => r.Status == "processing"))
            {
                throw new ManualPaymentException("manual_payment_in_review", "Your payment is being verified right now. Please wait a moment.");
            }
            var sameSubmission = liveClaims.FirstOrDefault(r => string.Equals(r.ProofHashHex, hashHex, StringComparison.OrdinalIgnoreCase));
            if (sameSubmission is not null)
            {
                return sameSubmission;
            }

            var proofKey = uploadedKey;
            if (proofKey is null)
            {
                proofKey = $"billing/manual-payments/{now:yyyy}/{now:MM}/{Guid.NewGuid():N}-{hashHex[..12]}.bin";
                await using var stream = new MemoryStream(proofBytes);
                await _storage.WriteAsync(proofKey, stream, ct);
            }

            var professionId = account?.ActiveProfessionId;

            var row = new ManualPaymentRequest
            {
                Id = Guid.NewGuid().ToString("N"),
                UserId = userId,
                QuoteId = quoteId,
                Kind = PaymentProofKinds.LearnerUpload,
                ProfessionId = professionId,
                AmountAmount = amount,
                Currency = currency.ToUpperInvariant(),
                // The method key column is varchar(32) while an admin-created key may be up to 64 characters.
                Method = Truncate(canonicalMethod, 32),
                Reference = reference,
                ProofUrl = proofKey,
                ProofHashHex = hashHex,
                CandidateFullName = fullName,
                CandidateEmail = email,
                CandidateWhatsApp = whatsApp,
                CourseName = courseName,
                CourseId = courseId,
                PaymentCategory = paymentCategory,
                Status = "pending",
                SubmittedAt = now,
                PayableAmount = payable?.Amount,
                PayableCurrency = payable?.Currency,
                FxRate = payable?.FxRate,
                CreatedAt = now,
                UpdatedAt = now,
            };
            _db.ManualPaymentRequests.Add(row);

            foreach (var replaced in liveClaims)
            {
                replaced.Status = "cancelled";
                replaced.AdminNotes = SupersededNote;
                replaced.UpdatedAt = now;
                AddAudit(userId, fullName, "manual_payment.superseded", replaced.Id,
                    $"Replaced by a new proof ({row.Id}) for order {quoteId}.", now);
            }

            var summary = order ?? ManualPaymentOrder.FromRow(row);
            var methodLabel = method?.Label ?? canonicalMethod;
            var receivingAccount = method is null ? null : ManualPaymentPresenter.Describe(method);
            AddAudit(userId, fullName, "manual_payment.submitted", row.Id, JsonSupport.Serialize(new
            {
                orderId = summary.OrderId,
                items = summary.Items,
                subtotal = summary.SubtotalAmount,
                discount = summary.DiscountAmount,
                total = summary.TotalAmount,
                currency = summary.Currency,
                coupon = summary.CouponCode,
                method = canonicalMethod,
                methodLabel,
                receivingAccount,
                reference = reference.Length == 0 ? null : reference,
                proofId = row.Id,
                proofSha256 = hashHex,
                status = ManualPaymentOrder.PendingVerificationStatus,
            }), now);

            await _db.SaveChangesAsync(ct);
            if (transaction is not null)
            {
                await transaction.CommitAsync(ct);
            }

            if (liveClaims.Count > 0)
            {
                // A corrected receipt for an order that is already waiting (owner QA 2 Dec 2026): the admin sees the new file in
                // the app, the customer already has their "received" email and the page confirms the change, and the support
                // mailbox is not told twice (AdminPaymentAlertService.ReplacesAlertedReceiptAsync).
                await NotifyAdminsSafeAsync(row, summary, methodLabel, receivingAccount, ct,
                    headline: "The learner replaced the receipt of an order that is already waiting for verification. Check the new file, then approve or reject. No access has been granted yet.");
                return row;
            }

            await NotifyAdminsSafeAsync(row, summary, methodLabel, receivingAccount, ct);
            // The ads email already carries the items, amount, pending status and the registration link, so it replaces the
            // generic "received" email for a setup-pending customer (two same-second emails was the 2 Dec 2026 finding).
            if (!await NotifyAdsSetupPendingSafeAsync(row, ct))
            {
                await DispatchSafeAsync("manual_payment_received", row, reason: null, ct);
            }
            return row;
        }
        finally
        {
            if (!isPostgres)
            {
                NonPostgresSubmitGate.Release();
            }
        }
    }

    private static ManualPaymentException MethodUnavailable()
        => new("manual_payment_method_unavailable",
            "That payment method is not available right now. Choose one of the payment methods shown on the page.");

    private static string FirstNonBlank(params string?[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? string.Empty;

    private static void ValidateProofBytes(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            throw new ManualPaymentException("manual_payment_proof_required", "Upload your transfer screenshot or receipt before you submit.");
        }
        if (bytes.Length > ManualPaymentProof.MaxProofBytes)
        {
            throw new ManualPaymentException(
                "manual_payment_proof_too_large",
                $"The receipt must be {ManualPaymentProof.MaxProofBytes / (1024 * 1024)} MB or smaller.");
        }
        if (!ManualPaymentProof.IsAllowedProof(bytes))
        {
            throw new ManualPaymentException(
                "manual_payment_proof_invalid_type",
                "The receipt must be an image (JPG, PNG, GIF, WEBP) or a PDF.");
        }
    }

    /// <summary>Private key of a not-yet-submitted upload. The owner is part of the key, so another account's proof id never resolves.</summary>
    private static string ProofUploadKey(string userId, string proofId)
        => $"billing/manual-payment-proofs/{Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(userId)))[..24].ToLowerInvariant()}/{proofId}.bin";

    private async Task<(byte[] Bytes, string Key)> ReadUploadedProofAsync(string userId, string proofId, CancellationToken ct)
    {
        if (!ProofIdPattern.IsMatch(proofId))
        {
            throw new ManualPaymentException("manual_payment_proof_not_found", "We could not find your uploaded receipt. Upload it again, then submit.");
        }

        var key = ProofUploadKey(userId, proofId);
        if (!await _storage.ExistsAsync(key, ct))
        {
            throw new ManualPaymentException("manual_payment_proof_not_found", "We could not find your uploaded receipt. Upload it again, then submit.");
        }

        return (await ReadAllAsync(key, ct), key);
    }

    private async Task<byte[]> ReadAllAsync(string key, CancellationToken ct)
    {
        await using var source = await _storage.OpenReadAsync(key, ct);
        await using var buffer = new MemoryStream();
        await source.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }

    /// <summary>Adds one audit row to the caller's unit of work (no save).</summary>
    private void AddAudit(string actorId, string actorName, string action, string resourceId, string details, DateTimeOffset at)
        => _db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = at,
            ActorId = Truncate(actorId, 64),
            ActorName = Truncate(string.IsNullOrWhiteSpace(actorName) ? "Admin" : actorName, 128),
            Action = Truncate(action, 128),
            ResourceType = "ManualPaymentRequest",
            ResourceId = Truncate(resourceId, 64),
            Details = details,
        });

    /// <summary>
    /// Records an admin decision (approve, reject, status change, re-open) with the full order it applied to, so the
    /// audit history shows exactly which items and amount were decided on. Added to the caller's unit of work.
    /// </summary>
    private async Task AddDecisionAuditAsync(
        string action,
        ManualPaymentRequest row,
        string adminId,
        string? adminName,
        string? notes,
        DateTimeOffset at,
        CancellationToken ct)
    {
        var order = await LoadOrderAsync(row, ct);
        AddAudit(adminId, adminName ?? "Admin", action, row.Id, JsonSupport.Serialize(new
        {
            orderId = order.OrderId,
            items = order.Items,
            total = order.TotalAmount,
            currency = order.Currency,
            learner = row.CandidateEmail,
            method = row.Method,
            reference = string.IsNullOrWhiteSpace(row.Reference) ? null : row.Reference,
            status = row.Status,
            notes = string.IsNullOrWhiteSpace(notes) ? null : notes,
        }), at);
    }

    /// <summary>True when the saved quote carries any add-on line (an AI package or any other add-on of a cart) or a second
    /// course package. Those lines are granted by the shared completion, never by the ordinary plan approval, which only
    /// knows the order's first plan.</summary>
    private static bool CarriesAddOnLines(BillingQuote? quote)
        => quote is not null
            && (AiPackageOrderPolicy.AddOnCodes(quote.AddOnCodesJson).Count > 0
                || AiPackageOrderPolicy.PlanLineCount(quote.SnapshotJson) > 1);

    /// <summary>The locked order a proof row belongs to (its quote), or the row's own single line when it has none.</summary>
    private async Task<ManualPaymentOrderSummary> LoadOrderAsync(ManualPaymentRequest row, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(row.QuoteId))
        {
            var quote = await _db.BillingQuotes.AsNoTracking()
                .FirstOrDefaultAsync(q => q.Id == row.QuoteId && q.UserId == row.UserId, ct);
            if (quote is not null)
            {
                return ManualPaymentOrder.FromQuote(quote);
            }
        }

        return ManualPaymentOrder.FromRow(row);
    }

    /// <summary>
    /// Alerts every admin in the app that a proof is waiting for verification, with the SAME full item list, total,
    /// method, receiving account and ids the learner's shared message carries. Best effort: a failed alert never undoes
    /// the saved claim (the proof also sits in the admin queue and the pending-proofs counter).
    /// </summary>
    private async Task NotifyAdminsSafeAsync(
        ManualPaymentRequest row,
        ManualPaymentOrderSummary order,
        string methodLabel,
        string? receivingAccount,
        CancellationToken ct,
        string? headline = null)
    {
        if (_notifications is null)
        {
            return;
        }

        try
        {
            var details = ManualPaymentOrder.BuildDetailsBlock(new ManualPaymentMessageInput(
                order,
                methodLabel,
                receivingAccount,
                string.IsNullOrWhiteSpace(row.Reference) ? null : row.Reference,
                row.Id,
                row.CandidateFullName,
                row.CandidateEmail));
            var message = (headline ?? "A learner submitted a payment proof. Verify that the funds arrived, then approve or reject it. No access has been granted yet.") + "\n\n" + details;
            await _notifications.CreateForAdminsAsync(
                NotificationEventKey.AdminManualPaymentProofSubmitted,
                "manual_payment_request",
                row.Id,
                row.Id,
                new Dictionary<string, object?>
                {
                    ["learnerName"] = row.CandidateFullName,
                    ["total"] = ManualPaymentOrder.Money(order.TotalAmount, order.Currency),
                    ["message"] = Truncate(message, 3500),
                },
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogWarning(ex, "Admin alert for manual payment {RequestId} failed.", row.Id);
        }
    }

    public async Task<ManualPaymentRequest> ApproveAsync(string requestId, string adminId, string? notes, CancellationToken ct, string? adminName = null)
    {
        await using var transaction = _db.Database.IsRelational() && _db.Database.CurrentTransaction is null
            ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct)
            : null;
        var now = DateTimeOffset.UtcNow;
        ManualPaymentRequest row;
        if (_db.Database.IsRelational())
        {
            // The claim also takes over a stale "processing" row: a crashed or restarted
            // request can leave the claim behind with no way out, because "processing" is
            // a transient anti-double-click guard — never a terminal state. The freshness
            // cutoff keeps two genuinely concurrent claims from stepping on each other.
            var staleProcessingCutoff = now - TimeSpan.FromMinutes(2);
            var claimed = await _db.ManualPaymentRequests
                .Where(request => request.Id == requestId
                    && (request.Status == "pending"
                        || request.Status == "needs_review"
                        || (request.Status == "processing"
                            && request.UpdatedAt <= staleProcessingCutoff)
                        || (request.Status == "paid"
                            && request.Kind == PaymentProofKinds.GatewayReceipt
                            && request.PaymentTransactionId != null
                            && request.ReviewedAt == null)))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(request => request.Status, "processing")
                    .SetProperty(request => request.UpdatedAt, now), ct);
            if (claimed == 0)
            {
                var existing = await _db.ManualPaymentRequests.AsNoTracking()
                    .FirstOrDefaultAsync(request => request.Id == requestId, ct)
                    ?? throw new InvalidOperationException("Manual payment request not found.");
                if (existing.Status == "paid" && existing.ReviewedAt.HasValue)
                {
                    return existing;
                }
                if (existing.Status == "processing")
                {
                    throw new InvalidOperationException(
                        "This payment is currently being processed by another action. Refresh in a minute and try again — if it stays stuck, use Reopen to return it to pending.");
                }
                throw new InvalidOperationException($"Manual payment already {existing.Status}.");
            }
            row = await _db.ManualPaymentRequests.FirstAsync(request => request.Id == requestId, ct);
            // The claim above is a raw ExecuteUpdateAsync — it bypasses the change tracker
            // and bumps the row's xmin (optimistic-concurrency token) without refreshing
            // any already-tracked instance. When this approve runs inside the outer
            // mark-fulfilled transaction the row IS already tracked with its pre-claim
            // Status and xmin, so every later SaveChangesAsync would deterministically
            // fail with DbUpdateConcurrencyException. Reload so the tracked state matches
            // exactly what the database just accepted.
            await _db.Entry(row).ReloadAsync(ct);
        }
        else
        {
            row = await _db.ManualPaymentRequests.FirstOrDefaultAsync(request => request.Id == requestId, ct)
                ?? throw new InvalidOperationException("Manual payment request not found.");
            if (row.Status == "paid" && row.ReviewedAt.HasValue)
            {
                return row;
            }
        }

        var isVerifiedGatewayFulfilment = row.Kind == PaymentProofKinds.GatewayReceipt
            && row.PaymentTransactionId.HasValue;
        if (!_db.Database.IsRelational()
            && (row.Status is not ("pending" or "needs_review" or "paid")
                || (row.Status == "paid" && !isVerifiedGatewayFulfilment)))
        {
            throw new InvalidOperationException($"Manual payment already {row.Status}.");
        }

        var quote = string.IsNullOrWhiteSpace(row.QuoteId)
            ? null
            : await _db.BillingQuotes.FirstOrDefaultAsync(q => q.Id == row.QuoteId && q.UserId == row.UserId, ct);
        var existingTxn = isVerifiedGatewayFulfilment
            ? await _db.PaymentTransactions.FirstOrDefaultAsync(t => t.Id == row.PaymentTransactionId, ct)
            : null;
        if (isVerifiedGatewayFulfilment)
        {
            if (existingTxn is null
                || !string.Equals(existingTxn.Status, "completed", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(existingTxn.LearnerUserId, row.UserId, StringComparison.Ordinal)
                || !string.Equals(existingTxn.QuoteId, row.QuoteId, StringComparison.Ordinal)
                || existingTxn.Amount != row.AmountAmount
                || !string.Equals(existingTxn.Currency, row.Currency, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The verified gateway payment no longer matches this fulfilment request.");
            }

            if (quote is null
                || quote.TotalAmount != existingTxn.Amount
                || !string.Equals(quote.Currency, existingTxn.Currency, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The verified payment amount or currency does not match the authoritative order.");
            }
        }

        // Ads checkout (incident of 9 Dec 2026): a verified card payment held for registration now has a receipt row, so the admins
        // can see it. Approving that row would grant access to an account whose owner has not finished registration; the shared
        // completion grants it automatically the moment they do, so the click is refused with the reason.
        if (isVerifiedGatewayFulfilment
            && quote is not null
            && quote.ActivationHeldForSetup
            && quote.Status != BillingQuoteStatus.Completed
            && await _db.LearnerRegistrationProfiles.AsNoTracking().AnyAsync(p => p.LearnerUserId == row.UserId && p.AccountSetupPending, ct))
        {
            throw new InvalidOperationException(
                "This payment is confirmed, but the customer has not finished registration yet. Access is granted automatically when they do. Use 'Resend registration email' to remind them.");
        }

        // One order is activated once. When another claim (or a card payment) already completed this order, a second
        // learner-upload claim for it must not grant anything again: the admin rejects it instead.
        if (!isVerifiedGatewayFulfilment
            && row.Kind == PaymentProofKinds.LearnerUpload
            && quote?.Status == BillingQuoteStatus.Completed)
        {
            throw new InvalidOperationException(
                "This order was already paid and activated, so this proof cannot be approved again. Reject it instead.");
        }

        // Ads checkout (1 Dec 2026): an order held until the customer finishes registration is paid but not yet Completed.
        // A second proof (or a proof after a card payment) for it must not record the money twice: the admin rejects it.
        if (!isVerifiedGatewayFulfilment
            && row.Kind == PaymentProofKinds.LearnerUpload
            && quote is not null
            && quote.ActivationHeldForSetup)
        {
            var heldQuoteId = quote.Id;
            var rowId = row.Id;
            var alreadyPaid = await _db.ManualPaymentRequests.AsNoTracking()
                    .AnyAsync(r => r.QuoteId == heldQuoteId && r.Id != rowId && r.Status == "paid", ct)
                || await _db.PaymentTransactions.AsNoTracking()
                    .AnyAsync(t => t.QuoteId == heldQuoteId && t.Status == "completed" && t.Gateway != "manual", ct);
            if (alreadyPaid)
            {
                throw new InvalidOperationException(
                    "This order is already paid (it is waiting for the customer to finish registration), so this proof cannot be approved again. Reject it instead.");
            }
        }

        // An order for ANOTHER candidate (owner brief 13 Nov 2026): approving it confirms the FUNDS only. The shared completion
        // records the payment, invoice and receipt but grants nothing to the buyer; an admin assigns the items to the right
        // account. No "access granted" e-mail goes out because nothing was granted.
        if (quote is not null && CartBeneficiary.IsForOther(quote))
        {
            if (!isVerifiedGatewayFulfilment)
            {
                await FulfillOfflineQuoteAsync(row, quote, hasPlanLine: AiPackageOrderPolicy.HasPlanLine(quote.SnapshotJson), now, ct);
            }

            row.Status = "paid";
            row.ReviewedAt = now;
            row.ReviewedByAdminId = adminId;
            row.AdminNotes = TruncateNote(notes);
            row.UpdatedAt = now;
            await AddDecisionAuditAsync("manual_payment.approved", row, adminId, adminName, notes, now, ct);
            await _db.SaveChangesAsync(ct);
            if (transaction is not null)
            {
                await transaction.CommitAsync(ct);
            }

            // The buyer still gets the "payment verified" confirmation (owner brief 1 Dec 2026): it says the access is being
            // assigned to the candidate it is for, so nobody pays twice while waiting.
            await DispatchSafeAsync("manual_payment_confirmed_assignment", row, reason: null, ct);
            return row;
        }

        // Ads funnel (docs/ADS-FUNNEL-2026-12-01.md section 0): the customer of an ads-checkout account has not finished
        // registration yet. The approval confirms the FUNDS (completed transaction, purchase event, the order marked held, the
        // customer emailed a link to finish registration); nothing is granted. Completing registration re-runs this approval.
        if (!isVerifiedGatewayFulfilment
            && quote is not null
            && row.Kind == PaymentProofKinds.LearnerUpload
            && await _db.LearnerRegistrationProfiles.AsNoTracking().AnyAsync(p => p.LearnerUserId == row.UserId && p.AccountSetupPending, ct))
        {
            await FulfillOfflineQuoteAsync(row, quote, hasPlanLine: AiPackageOrderPolicy.HasPlanLine(quote.SnapshotJson), now, ct);

            row.Status = "paid";
            row.ReviewedAt = now;
            row.ReviewedByAdminId = adminId;
            row.AdminNotes = TruncateNote(notes);
            row.UpdatedAt = now;
            await AddDecisionAuditAsync("manual_payment.approved", row, adminId, adminName, notes, now, ct);
            await _db.SaveChangesAsync(ct);
            if (transaction is not null)
            {
                await transaction.CommitAsync(ct);
            }

            return row;
        }

        // Add-on lines (AI / practice / mock packages - owner directive 2026-10-25 - and every other add-on of a
        // cart, brief 13 Nov 2026 PAY-03E): an offline payment for an order that carries them is fulfilled through
        // the SAME completion an online payment uses, so every purchased item is granted exactly as for a card
        // payment, once. An add-on-only order has no plan to apply, so it is finished here; a cart that also holds
        // a plan continues below into the ordinary plan approval (the admin approval is its verification step).
        var carriesAiPackages = !isVerifiedGatewayFulfilment && CarriesAddOnLines(quote);
        var aiPackageOnly = carriesAiPackages && !AiPackageOrderPolicy.HasPlanLine(quote!.SnapshotJson);
        if (carriesAiPackages)
        {
            existingTxn = await FulfillOfflineQuoteAsync(row, quote!, hasPlanLine: !aiPackageOnly, now, ct);
        }

        if (aiPackageOnly)
        {
            row.Status = "paid";
            row.ReviewedAt = now;
            row.ReviewedByAdminId = adminId;
            row.AdminNotes = TruncateNote(notes);
            row.UpdatedAt = now;
            if (string.IsNullOrWhiteSpace(row.AccessGrantedSubscriptionId))
            {
                row.AccessGrantedSubscriptionId = quote!.SubscriptionId;
            }

            await AddDecisionAuditAsync("manual_payment.approved", row, adminId, adminName, notes, now, ct);
            await _db.SaveChangesAsync(ct);
            if (transaction is not null)
            {
                await transaction.CommitAsync(ct);
            }

            await DispatchSafeAsync("manual_payment_approved", row, reason: null, ct);
            return row;
        }

        var gatewayTransactionId = existingTxn?.GatewayTransactionId ?? $"manual_{row.Id}";

        var planCode = quote?.PlanCode ?? row.CourseId ?? row.CourseName;
        var plan = await _db.BillingPlans.FirstOrDefaultAsync(p => p.Code == planCode || p.Id == planCode, ct);
        BillingPlanVersion? planVersion = null;
        if (!string.IsNullOrWhiteSpace(quote?.PlanVersionId))
        {
            planVersion = await _db.BillingPlanVersions.FirstOrDefaultAsync(v => v.Id == quote.PlanVersionId, ct);
        }
        if (plan is null && planVersion is not null)
        {
            plan = await _db.BillingPlans.FirstOrDefaultAsync(p => p.Id == planVersion.PlanId || p.Code == planVersion.Code, ct);
        }
        if (plan is null && planVersion is null)
        {
            throw new InvalidOperationException("Manual payment cannot be approved because the selected course/plan was not found.");
        }

        existingTxn ??= await _db.PaymentTransactions.FirstOrDefaultAsync(t => t.GatewayTransactionId == gatewayTransactionId, ct);
        Guid txnId;
        if (existingTxn is null)
        {
            var txn = new PaymentTransaction
            {
                Id = Guid.NewGuid(),
                LearnerUserId = row.UserId,
                Gateway = "manual",
                GatewayTransactionId = gatewayTransactionId,
                TransactionType = "subscription_payment",
                Status = "completed",
                Amount = row.AmountAmount,
                Currency = row.Currency,
                ProductType = "plan",
                ProductId = plan?.Code ?? planVersion!.Code,
                QuoteId = row.QuoteId,
                PlanVersionId = quote?.PlanVersionId ?? planVersion?.Id,
                CreatedAt = now,
                UpdatedAt = now,
            };
            _db.PaymentTransactions.Add(txn);
            txnId = txn.Id;
        }
        else
        {
            existingTxn.Status = "completed";
            existingTxn.UpdatedAt = now;
            txnId = existingTxn.Id;
        }

        var subscription = await ResolveSubscriptionForApprovalAsync(row, plan, planVersion, now, ct);
        if (planVersion is not null)
        {
            SubscriptionBundleInitializer.ApplyPlanEntitlements(subscription, planVersion, now);
        }
        else if (plan is not null)
        {
            SubscriptionBundleInitializer.ApplyPlanEntitlements(subscription, plan, now);
        }
        // Delivery method decides whether payment alone unlocks access. WhatsApp /
        // manual packages are paid but not delivered: the entitlement resolver grants
        // nothing on Pending, so access stays shut until an admin marks the order
        // fulfilled. The Active guard means re-approving an order never revokes access
        // a learner already has. A gateway order parked at pending_verification
        // (Master Catalogue Flow A) activates here — this approval IS the verification.
        var deliveryMethod = planVersion?.DeliveryMethod ?? plan?.DeliveryMethod ?? DeliveryMethods.AutomaticWeb;
        // A plan that activates on a confirmed payment (Listening Recalls, and TutorBook whose book is tracked separately in the
        // TutorBook deliveries ledger, ads funnel 1 Dec 2026) is never parked at pending_manual by this approval.
        if (DeliveryMethods.RequiresManualFulfilment(deliveryMethod)
            && !ListeningRecallsPolicy.ActivatesOnConfirmedPayment(plan?.Code ?? planVersion?.Code)
            && subscription.FulfilmentStatus != FulfilmentStatuses.Fulfilled
            && subscription.Status != SubscriptionStatus.Active)
        {
            subscription.FulfilmentStatus = FulfilmentStatuses.PendingManual;
            subscription.Status = SubscriptionStatus.Pending;
        }
        else if (subscription.Status == SubscriptionStatus.Active)
        {
            // Already active — keep it active.
        }
        else
        {
            subscription.FulfilmentStatus = FulfilmentStatuses.Auto;
            subscription.Status = SubscriptionStatus.Active;
        }
        subscription.ChangedAt = now;

        // A package that is now usable grants the modules it includes: an old per-user "off" switch must not hide
        // them (one fulfilment action grants the whole package). Audited, idempotent.
        if (subscription.Status == SubscriptionStatus.Active)
        {
            await UserModuleSwitches.ClearStaleDenialsAsync(
                _db,
                row.UserId,
                planVersion?.DashboardModulesJson ?? plan?.DashboardModulesJson,
                "Payment approved",
                adminId,
                null,
                now,
                ct);
        }

        var isPlanOrder = (plan is not null || planVersion is not null)
            && (!isVerifiedGatewayFulfilment
                || string.Equals(existingTxn?.ProductType, "plan", StringComparison.OrdinalIgnoreCase));
        if (isPlanOrder && subscription.Status == SubscriptionStatus.Active)
        {
            await CancelReplacedSubscriptionsAsync(subscription, quote?.Id, now, ct);
        }

        // Tutor Book "Digital edition coming soon" offer (close-out test 9 Dec 2026): a plan-only order approved here never runs
        // the checkout completion, so the paid offer order records its one locked digital reservation here too. Idempotent (one
        // row per learner, ON CONFLICT DO NOTHING) and a no-op for any order without the offer tag and the Tutor Book package.
        if (quote is not null)
        {
            await OetLearner.Api.Services.TutorBook.TutorBookDigitalOffer.RecordForPaidOrderAsync(_db, row.UserId, quote, subscription.Id, now, ct);
        }

        // Deferred Flow-A grants the webhook skipped while the order was Pending
        // Verification: wallet review credits included with legacy plans, plus the
        // current-plan pointer. Idempotent via the (type,type-ref,id) uniqueness check.
        var includedCredits = planVersion?.IncludedCredits ?? plan?.IncludedCredits ?? 0;
        if (includedCredits > 0)
        {
            var wallet = await _db.Wallets.FirstOrDefaultAsync(w => w.UserId == row.UserId, ct);
            if (wallet is null)
            {
                wallet = new Wallet
                {
                    Id = Guid.NewGuid().ToString("N"),
                    UserId = row.UserId,
                    CreditBalance = 0,
                    LedgerSummaryJson = "[]",
                    LastUpdatedAt = now,
                };
                _db.Wallets.Add(wallet);
            }

            var existingWalletGrant = await _db.WalletTransactions.FirstOrDefaultAsync(
                x => x.WalletId == wallet.Id
                     && x.TransactionType == "plan_grant"
                     && x.ReferenceType == "subscription"
                     && x.ReferenceId == subscription.Id, ct);
            if (existingWalletGrant is null)
            {
                wallet.CreditBalance += includedCredits;
                wallet.LastUpdatedAt = now;
                _db.WalletTransactions.Add(new WalletTransaction
                {
                    Id = Guid.NewGuid(),
                    WalletId = wallet.Id,
                    TransactionType = "plan_grant",
                    Amount = includedCredits,
                    BalanceAfter = wallet.CreditBalance,
                    ReferenceType = "subscription",
                    ReferenceId = subscription.Id,
                    Description = $"Included credits for {planVersion?.Name ?? plan?.Name ?? row.CourseName}",
                    CreatedBy = adminId,
                    CreatedAt = now,
                });
            }
        }

        var approverUser = await _db.Users.FirstOrDefaultAsync(u => u.Id == row.UserId, ct);
        if (approverUser is not null
            && (!string.IsNullOrWhiteSpace(planVersion?.Code) || !string.IsNullOrWhiteSpace(plan?.Code)))
        {
            approverUser.CurrentPlanId = planVersion?.Code ?? plan!.Code;
            approverUser.AdoptPrimaryPlanWhenNone(approverUser.CurrentPlanId);
        }

        // AI-credit parity with the Stripe webhook fulfillment path: the
        // ApplyPlanEntitlements calls above deliberately leave AiCreditsRemaining
        // untouched (the AI-credit ledger is the single source of truth), so the
        // bundled AI credits must be granted here, with the same idempotency
        // guard the webhook uses. Keyed on the manual request id so re-approval
        // never double-grants.
        var aiCredits = planVersion?.BundledAiCredits ?? plan?.BundledAiCredits ?? 0;
        if (aiCredits > 0)
        {
            var planCodeForCredit = planVersion?.Code ?? plan!.Code;
            var creditReferenceId = $"manual:{row.Id}:{planCodeForCredit}";
            var durationMonths = planVersion?.DurationMonths ?? plan?.DurationMonths ?? 0;
            var giftExpiry = durationMonths > 0 ? now.AddMonths(durationMonths) : now.AddDays(180);

            var hasLegacyLedgerEntryBefore = await _db.AiCreditLedger.AnyAsync(
                entry => entry.UserId == row.UserId
                    && entry.ReferenceId == creditReferenceId
                    && entry.Source == AiCreditSource.Purchase,
                ct);

            var authoritativeGranted = false;
            if (_aiPackageCredits is not null)
            {
                authoritativeGranted = await _aiPackageCredits.GrantCourseGiftCreditsAsync(
                    row.UserId,
                    planCodeForCredit,
                    planVersion?.Name ?? plan?.Name ?? row.CourseName,
                    aiCredits,
                     creditReferenceId,
                     giftExpiry,
                     ct,
                     AiPackageCreditSources.Plan(subscription.Id, planCodeForCredit),
                     subscription.StartedAt);
            }

            if (!hasLegacyLedgerEntryBefore)
            {
                subscription.AiCreditsRemaining += aiCredits;
                _db.AiCreditLedger.Add(new AiCreditLedgerEntry
                {
                    Id = Guid.NewGuid().ToString("N"),
                    UserId = row.UserId,
                    TokensDelta = aiCredits,
                    CostDeltaUsd = 0m,
                    Source = AiCreditSource.Purchase,
                    Description = $"{planVersion?.Name ?? plan?.Name ?? row.CourseName} gifted practice credits",
                    ReferenceId = creditReferenceId,
                    ExpiresAt = giftExpiry,
                    CreatedAt = now,
                    CreatedByAdminId = adminId,
                });
            }
            else if (authoritativeGranted)
            {
                // Authoritative lot was missing but legacy already exists (partial state) — ensure lot is now present without double-counting the subscription counter.
            }
        }

        // Full Course / Crash bundles (owner brief 28 Oct 2026): website practice lot + upgrade carry-over, the same helper
        // checkout completion, Mark as Fulfilled and the admin grant call. Placed after the plan-entitlement assign and the
        // replaced-subscription cancellation above; keyed on the order so re-approval never grants twice.
        await CourseBundleFulfilment.ApplyAsync(
            _db,
            _aiPackageCredits,
            subscription,
            $"manual:{row.Id}:{planVersion?.Code ?? plan!.Code}",
            adminGrant: false,
            ct,
            sameOrderQuoteId: quote?.Id);

        // A multi-package order (owner brief 14 Nov 2026): this approval is the verification for EVERY course package in it,
        // so the further packages the checkout completion parked at Pending Verification are released now, exactly once.
        if (quote is not null && AiPackageOrderPolicy.PlanLineCount(quote.SnapshotJson) > 1)
        {
            var extraPlanFulfilment = _services?.GetService<IOfflineOrderFulfilment>()
                ?? throw new InvalidOperationException(
                    "The package fulfilment service is not available, so the other packages of this order cannot be released yet. Nothing was granted.");
            await extraPlanFulfilment.ActivateOrderExtraPlansAsync(quote, ct);
        }

        if (quote is not null)
        {
            quote.Status = BillingQuoteStatus.Completed;
            quote.CheckoutSessionId = gatewayTransactionId;

            // Approval ALWAYS leaves an Applied discount-code redemption (owner handover 2 Nov 2026): the bank-transfer quote's
            // reservation may have been given back after its 15 minutes, and the approval honours it anyway.
            await BillingCouponLedger.FinaliseAppliedAsync(_db, quote, subscription.Id, gatewayTransactionId, now, ct);
            if (!isVerifiedGatewayFulfilment)
            {
                // The amount the proof says was collected, kept beside the quote's original prices and payable total.
                BillingCouponLedger.RecordCollected(
                    quote,
                    row.AmountAmount,
                    row.Currency,
                    row.Method,
                    row.Reference,
                    now,
                    matchesQuote: row.AmountAmount == quote.TotalAmount
                        && string.Equals(row.Currency, quote.Currency, StringComparison.OrdinalIgnoreCase));
            }
        }

        row.Status = "paid";
        row.ReviewedAt = now;
        row.ReviewedByAdminId = adminId;
        row.AdminNotes = TruncateNote(notes);
        row.UpdatedAt = now;
        row.AccessGrantedSubscriptionId = subscription.Id;
        await AddDecisionAuditAsync("manual_payment.approved", row, adminId, adminName, notes, now, ct);

        // Flush the approval first: the evidence verdict below reads the
        // paid proof row from the store, and must see this approval.
        await _db.SaveChangesAsync(ct);

        // Paid-only invoice gate, routed through the single evidence verdict
        // (InvoiceEvidenceResolver): a ManualProof or Gateway payment promotes
        // the order's Pending invoices exactly once, while an unevidenced
        // admin grant leaves them Pending. Pending checkout rows stay Pending
        // until this approval; failed/rejected paths never reach here.
        if (subscription.Status == SubscriptionStatus.Active)
        {
            var evidence = await InvoiceEvidenceResolver.ResolveAsync(_db, subscription, ct);
            if (!string.Equals(evidence.Source, InvoiceSources.AdminGrant, StringComparison.OrdinalIgnoreCase))
            {
                var pendingInvoices = await _db.Invoices
                    .Where(i => i.SubscriptionId == subscription.Id && i.Status == "Pending")
                    .ToListAsync(ct);
                foreach (var pending in pendingInvoices)
                {
                    pending.Status = "Paid";
                }

                await _db.SaveChangesAsync(ct);
            }
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        await DispatchSafeAsync("manual_payment_approved", row, reason: null, ct);
        return row;
    }

    /// <summary>
    /// Records the completed manual transaction for an approved offline payment and runs the shared checkout
    /// completion against its saved quote (see <see cref="IOfflineOrderFulfilment"/>). The transaction carries
    /// the QUOTE's total and currency - the authoritative order the admin approved against - and is linked to
    /// the learner's proof row, so the completion's receipt step finds that row instead of minting a second
    /// one in the admin queue. Idempotent: a re-approval finds the same transaction and an already Completed
    /// quote, which the completion leaves untouched.
    /// </summary>
    private async Task<PaymentTransaction> FulfillOfflineQuoteAsync(
        ManualPaymentRequest row,
        BillingQuote quote,
        bool hasPlanLine,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var fulfilment = _services?.GetService<IOfflineOrderFulfilment>()
            ?? throw new InvalidOperationException(
                "The package fulfilment service is not available, so this payment cannot be approved yet. Nothing was granted.");

        // The learner may have tried a card first (a failed or cancelled attempt cancels the quote) and then
        // paid offline against the same order. An admin approving real money revives the order.
        if (quote.Status == BillingQuoteStatus.Cancelled)
        {
            quote.Status = BillingQuoteStatus.Applied;
        }

        var gatewayTransactionId = $"manual_{row.Id}";
        var firstAddOn = AiPackageOrderPolicy.AddOnCodes(quote.AddOnCodesJson).FirstOrDefault();
        var transaction = await _db.PaymentTransactions
            .FirstOrDefaultAsync(t => t.GatewayTransactionId == gatewayTransactionId, ct);
        if (transaction is null)
        {
            transaction = new PaymentTransaction
            {
                Id = Guid.NewGuid(),
                LearnerUserId = row.UserId,
                Gateway = "manual",
                GatewayTransactionId = gatewayTransactionId,
                TransactionType = hasPlanLine ? "subscription_payment" : "one_time_purchase",
                Status = "completed",
                Amount = quote.TotalAmount,
                Currency = quote.Currency,
                ProductType = hasPlanLine ? "plan" : "addon",
                ProductId = hasPlanLine ? (quote.PlanCode ?? firstAddOn) : firstAddOn,
                QuoteId = quote.Id,
                PlanVersionId = quote.PlanVersionId,
                AddOnVersionIdsJson = quote.AddOnVersionIdsJson,
                CouponVersionId = quote.CouponVersionId,
                CreatedAt = now,
                UpdatedAt = now,
            };
            _db.PaymentTransactions.Add(transaction);
        }
        else
        {
            transaction.Status = "completed";
            transaction.UpdatedAt = now;
        }

        row.PaymentTransactionId = transaction.Id;
        await _db.SaveChangesAsync(ct);

        await fulfilment.FulfillApprovedOfflineOrderAsync(transaction, ct);
        return transaction;
    }

    public async Task<ManualPaymentRequest> RejectAsync(string requestId, string adminId, string reason, CancellationToken ct, string? adminName = null)
    {
        var row = await _db.ManualPaymentRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct)
            ?? throw new InvalidOperationException("Manual payment request not found.");

        // "cancelled" = replaced by a newer proof from the learner; rejecting it would let it be re-opened beside the live one.
        if (row.Status is "approved" or "paid" or "rejected" or "cancelled")
        {
            throw new InvalidOperationException($"Manual payment already {row.Status}.");
        }

        row.Status = "rejected";
        row.ReviewedAt = DateTimeOffset.UtcNow;
        row.ReviewedByAdminId = adminId;
        row.AdminNotes = TruncateNote(reason);
        row.UpdatedAt = row.ReviewedAt.Value;
        await AddDecisionAuditAsync("manual_payment.rejected", row, adminId, adminName, reason, row.ReviewedAt.Value, ct);
        await _db.SaveChangesAsync(ct);

        // A password-less ads-checkout customer cannot sign in to "upload a new proof from your billing page", so they get the
        // reason with a secure replacement-upload link instead (ads funnel spec page 13); everyone else gets the usual email.
        if (!await NotifyAdsRejectedSetupSafeAsync(row, reason, ct))
        {
            await DispatchSafeAsync("manual_payment_rejected", row, reason, ct);
        }
        return row;
    }

    public async Task<ManualPaymentRequest> SetStatusAsync(string requestId, string adminId, string targetStatus, string? notes, CancellationToken ct, string? adminName = null)
    {
        var normalized = (targetStatus ?? string.Empty).Trim().ToLowerInvariant();
        if (normalized is not ("pending" or "needs_review"))
        {
            throw new InvalidOperationException("Status can only be set to 'pending' or 'needs_review'. Use approve or reject for terminal decisions.");
        }

        var row = await _db.ManualPaymentRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct)
            ?? throw new InvalidOperationException("Manual payment request not found.");

        // approved/paid are terminal — the payment is recognised and access granted, so
        // re-opening would leave the two records disagreeing. 'rejected' is reversible:
        // a mis-clicked Reject must not permanently strand a genuine payment.
        if (row.Status is "approved" or "paid" or "cancelled")
        {
            throw new InvalidOperationException($"Manual payment already {row.Status} and cannot be re-opened.");
        }
        if (row.Status == "rejected" && normalized != "pending")
        {
            throw new InvalidOperationException("A rejected payment can only be re-opened to 'pending'.");
        }
        if (row.Status == normalized)
        {
            return row;
        }

        var wasRejected = row.Status == "rejected";
        if (wasRejected
            && !string.IsNullOrWhiteSpace(row.QuoteId)
            && row.Kind == PaymentProofKinds.LearnerUpload
            && await _db.ManualPaymentRequests.AnyAsync(
                r => r.Id != row.Id
                    && r.UserId == row.UserId
                    && r.QuoteId == row.QuoteId
                    && (r.Status == "pending" || r.Status == "needs_review" || r.Status == "processing"
                        || r.Status == "approved" || r.Status == "paid"),
                ct))
        {
            // One order, one live claim: a newer proof (or an approval) already exists for it.
            throw new InvalidOperationException(
                "A newer payment proof already exists for this order, so this rejected one cannot be re-opened.");
        }
        row.Status = normalized;
        row.ReviewedByAdminId = adminId;
        // Leave ReviewedAt null — needs_review / pending are not terminal review outcomes.
        if (wasRejected)
        {
            row.ReviewedAt = null;
        }
        if (!string.IsNullOrWhiteSpace(notes))
        {
            row.AdminNotes = TruncateNote(notes);
        }
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await AddDecisionAuditAsync(
            wasRejected ? "manual_payment.reopened" : "manual_payment.status_changed",
            row, adminId, adminName, string.IsNullOrWhiteSpace(notes) ? $"Status set to {normalized}." : $"Status set to {normalized}. {notes}", row.UpdatedAt, ct);
        await _db.SaveChangesAsync(ct);
        return row;
    }

    public async Task<ManualPaymentRequest> CreateGatewayReceiptAsync(
        string userId,
        PaymentTransaction transaction,
        string courseName,
        string? courseId,
        string? subscriptionId = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        // Idempotent on the transaction: a webhook replay (or a webhook racing the
        // synchronous capture path) must not mint a second receipt for one payment.
        // Checks the change tracker too — the caller batches its writes, so an
        // already-added row is not yet visible to a query.
        var pending = _db.ChangeTracker.Entries<ManualPaymentRequest>()
            .Select(e => e.Entity)
            .FirstOrDefault(e => e.PaymentTransactionId == transaction.Id);
        if (pending is not null)
        {
            if (string.IsNullOrWhiteSpace(pending.AccessGrantedSubscriptionId) && !string.IsNullOrWhiteSpace(subscriptionId))
            {
                pending.AccessGrantedSubscriptionId = subscriptionId;
            }
            return pending;
        }
        var existing = await _db.ManualPaymentRequests
            .FirstOrDefaultAsync(r => r.PaymentTransactionId == transaction.Id, ct);
        if (existing is not null)
        {
            if (string.IsNullOrWhiteSpace(existing.AccessGrantedSubscriptionId) && !string.IsNullOrWhiteSpace(subscriptionId))
            {
                existing.AccessGrantedSubscriptionId = subscriptionId;
            }
            return existing;
        }

        var resolvedSubId = subscriptionId;
        BillingQuote? receiptQuote = null;
        if (!string.IsNullOrWhiteSpace(transaction.QuoteId))
        {
            receiptQuote = await _db.BillingQuotes.AsNoTracking().FirstOrDefaultAsync(q => q.Id == transaction.QuoteId, ct);
        }

        // An order for ANOTHER candidate is not access the buyer received: never link the buyer's subscription to its receipt.
        var heldForCandidate = CartBeneficiary.IsForOther(receiptQuote);
        if (string.IsNullOrWhiteSpace(resolvedSubId) && !heldForCandidate)
        {
            resolvedSubId = receiptQuote?.SubscriptionId;
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        var now = DateTimeOffset.UtcNow;
        var row = new ManualPaymentRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            UserId = userId,
            QuoteId = transaction.QuoteId,
            Kind = PaymentProofKinds.GatewayReceipt,
            Gateway = Truncate(transaction.Gateway, 32),
            PaymentTransactionId = transaction.Id,
            ProfessionId = user?.ActiveProfessionId,
            AmountAmount = transaction.Amount,
            Currency = transaction.Currency.ToUpperInvariant(),
            Method = Truncate(transaction.Gateway, 32),
            Reference = Truncate(transaction.GatewayTransactionId, 128),
            // No file to store, and nothing to dedupe against — the gateway's own
            // transaction id is the evidence.
            ProofUrl = null,
            ProofHashHex = string.Empty,
            CandidateFullName = Truncate(user?.DisplayName ?? string.Empty, 128),
            CandidateEmail = Truncate(user?.Email ?? string.Empty, 256),
            CandidateWhatsApp = string.Empty,
            CourseName = Truncate(courseName ?? string.Empty, 128),
            CourseId = string.IsNullOrWhiteSpace(courseId) ? null : Truncate(courseId.Trim(), 64),
            PaymentCategory = "international",
            // Card money has already cleared at the gateway level.
            Status = "paid",
            AccessGrantedSubscriptionId = resolvedSubId,
            SubmittedAt = transaction.CreatedAt == default ? now : transaction.CreatedAt,
            CreatedAt = now,
            UpdatedAt = now,
        };

        _db.ManualPaymentRequests.Add(row);

        // A card / hosted-gateway payment for another candidate would otherwise leave no trace an admin sees: alert them that
        // a PAID order is waiting to be assigned (a manual transfer already alerts through its proof submission).
        if (heldForCandidate && receiptQuote is not null)
        {
            await NotifyAdminsSafeAsync(
                row,
                ManualPaymentOrder.FromQuote(receiptQuote),
                Truncate(transaction.Gateway, 32),
                receivingAccount: null,
                ct,
                headline: "A PAID order for ANOTHER candidate is waiting to be assigned. The payment cleared; nothing was added to the buyer's account. Assign the items below to the candidate named in the order (Admin > Users > Access).");
        }

        return row;
    }

    public async Task<ManualPaymentRequest> WaiveProofAsync(string requestId, string adminId, string adminName, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new InvalidOperationException("A reason is required when waiving the proof requirement.");
        }

        var row = await _db.ManualPaymentRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct)
            ?? throw new InvalidOperationException("Manual payment request not found.");

        if (row.Status is "approved" or "paid" or "rejected")
        {
            throw new InvalidOperationException($"Manual payment already {row.Status}.");
        }
        if (row.Kind != PaymentProofKinds.LearnerUpload)
        {
            throw new InvalidOperationException("Only a learner-upload proof can be waived; gateway receipts have no upload requirement.");
        }

        var now = DateTimeOffset.UtcNow;
        row.ProofWaivedByAdminId = adminId;
        row.ProofWaivedAt = now;
        row.ProofWaiverReason = Truncate(reason.Trim(), 512);
        row.UpdatedAt = now;

        _db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now,
            ActorId = adminId,
            ActorName = adminName,
            Action = "manual_payment.waive_proof",
            ResourceType = "ManualPaymentRequest",
            ResourceId = row.Id,
            Details = $"Waived the proof-upload requirement for {row.CandidateEmail} / {row.CourseName} ({row.AmountAmount:0.00} {row.Currency}). Reason: {row.ProofWaiverReason}",
        });

        await _db.SaveChangesAsync(ct);
        return row;
    }

    /// <summary>
    /// Ads funnel (1 Dec 2026): a receipt from an ads-checkout account whose registration is not finished also gets the
    /// "receipt received, pending verification" email with the secure link to finish registration (once per order). True when
    /// that email was handed to the dispatcher (the caller then skips the generic email); false = send the usual email.
    /// </summary>
    private async Task<bool> NotifyAdsSetupPendingSafeAsync(ManualPaymentRequest row, CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(row.QuoteId)
                || _services?.GetService<OetLearner.Api.Services.AdsFunnel.IAdsFunnelNotifier>() is not { } adsNotifier
                || !await _db.LearnerRegistrationProfiles.AsNoTracking().AnyAsync(p => p.LearnerUserId == row.UserId && p.AccountSetupPending, ct))
            {
                return false;
            }

            var quote = await _db.BillingQuotes.AsNoTracking().FirstOrDefaultAsync(q => q.Id == row.QuoteId && q.UserId == row.UserId, ct);
            if (quote is null) return false;

            // One per receipt (a replacement receipt after a rejection must still be acknowledged); EventId is varchar(64).
            await adsNotifier.SendAsync(OetLearner.Api.Services.AdsFunnel.AdsFunnelEmails.ReceiptReceivedSetup, quote, ct, await TransferTotalExtraAsync(row, ct), $"received-{row.Id}");
            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Ads funnel receipt email failed for request {RequestId}.", row.Id);
            return false;
        }
    }

    /// <summary>
    /// The e-mail "total" text for a receipt whose method is paid in another currency than the order: the order total plus the locked
    /// amount actually transferred, so the ads e-mails state the same figure as the checkout page (owner, 2 Dec 2026). Null when the
    /// method is paid in the order currency.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>?> TransferTotalExtraAsync(ManualPaymentRequest row, CancellationToken ct)
    {
        if (row.PayableAmount is not { } transfer || string.IsNullOrWhiteSpace(row.PayableCurrency)) return null;
        var order = await LoadOrderAsync(row, ct);
        if (string.Equals(row.PayableCurrency, order.Currency, StringComparison.OrdinalIgnoreCase)) return null;
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["total"] = $"{ManualPaymentOrder.Money(order.TotalAmount, order.Currency)} (amount transferred: {ManualPaymentOrder.Money(transfer, row.PayableCurrency!)})",
        };
    }

    /// <summary>
    /// Ads funnel: rejection email with a secure replacement-upload link for an ads-checkout account whose registration is not
    /// finished. True when that email was handed to the dispatcher (one per rejected receipt); false = send the usual email.
    /// </summary>
    private async Task<bool> NotifyAdsRejectedSetupSafeAsync(ManualPaymentRequest row, string reason, CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(row.QuoteId)
                || _services?.GetService<OetLearner.Api.Services.AdsFunnel.IAdsFunnelNotifier>() is not { } adsNotifier
                || _services?.GetService<OetLearner.Api.Services.AdsFunnel.IAdsResumeLinkService>() is not { } resumeLinks
                || !await _db.LearnerRegistrationProfiles.AsNoTracking().AnyAsync(p => p.LearnerUserId == row.UserId && p.AccountSetupPending, ct))
            {
                return false;
            }

            var quote = await _db.BillingQuotes.AsNoTracking().FirstOrDefaultAsync(q => q.Id == row.QuoteId && q.UserId == row.UserId, ct);
            if (quote is null) return false;

            var path = $"/billing/manual-payment?quoteId={Uri.EscapeDataString(quote.Id)}&method={Uri.EscapeDataString(row.Method ?? string.Empty)}";
            var extra = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["reason"] = string.IsNullOrWhiteSpace(reason) ? "The receipt could not be verified." : reason.Trim(),
                ["uploadUrl"] = await resumeLinks.BuildLinkAsync(row.UserId, path, ct),
            };
            if (await TransferTotalExtraAsync(row, ct) is { } transferTotal)
            {
                foreach (var (key, value) in transferTotal) extra[key] = value;
            }
            await adsNotifier.SendAsync(
                OetLearner.Api.Services.AdsFunnel.AdsFunnelEmails.ReceiptRejectedSetup, quote, ct, extra, $"rejected-{row.Id}"); // EventId column is varchar(64): quote id + request id would not fit.
            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Ads funnel rejection email failed for request {RequestId}.", row.Id);
            return false;
        }
    }

    /// <summary>Best-effort billing notification dispatch. A notification
    /// failure must never roll back the already-persisted payment mutation, so
    /// this swallows and logs any error (matching the webhook fulfillment path).</summary>
    private async Task DispatchSafeAsync(string eventCode, ManualPaymentRequest row, string? reason, CancellationToken ct)
    {
        if (_notifier is null)
        {
            return;
        }
        try
        {
            var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["fullName"] = row.CandidateFullName,
                ["courseName"] = row.CourseName,
                ["amount"] = $"{row.AmountAmount:0.00} {row.Currency}",
                ["method"] = row.Method,
            };
            // Every purchased item of the locked order, so no channel names only one product.
            var order = await LoadOrderAsync(row, ct);
            vars["items"] = string.Join("\n", ManualPaymentOrder.BuildItemLines(order));
            // One line for emails (the email body is sent as HTML, where a line break would collapse).
            vars["itemsInline"] = string.Join("; ", ManualPaymentOrder.BuildItemLines(order));
            // An Egyptian-method order is transferred in EGP: every e-mail states the same locked figure as the checkout page.
            var total = ManualPaymentOrder.Money(order.TotalAmount, order.Currency);
            if (row.PayableAmount is { } transfer && !string.IsNullOrWhiteSpace(row.PayableCurrency)
                && !string.Equals(row.PayableCurrency, order.Currency, StringComparison.OrdinalIgnoreCase))
            {
                total += $" (amount transferred: {ManualPaymentOrder.Money(transfer, row.PayableCurrency!)})";
            }
            vars["total"] = total;
            vars["orderId"] = order.OrderId;
            vars["proofId"] = row.Id;
            if (!string.IsNullOrWhiteSpace(reason))
            {
                vars["reason"] = reason;
            }
            await _notifier.DispatchAsync(new BillingNotificationEvent(eventCode, row.Id, row.UserId, vars), ct);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Manual payment notification '{EventCode}' failed for request {RequestId}.", eventCode, row.Id);
        }
    }

    private async Task CancelReplacedSubscriptionsAsync(
        Subscription activatedSubscription,
        string? orderQuoteId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var replaced = await _db.Subscriptions
            .Where(subscription => subscription.UserId == activatedSubscription.UserId
                && subscription.Id != activatedSubscription.Id
                && SubscriptionStateMachine.CurrentOwnershipStatuses.Contains(subscription.Status))
            .ToListAsync(ct);
        // The other packages bought in the same order are not "replaced" by it.
        // Only a genuine upgrade replaces what the learner already holds, never a package of the same order (PlanReplacement).
        foreach (var subscription in replaced.Where(row => (orderQuoteId is null || !CartPlanOrder.IsExtraOf(row.Id, orderQuoteId))
            && PlanReplacement.Replaces(activatedSubscription.PlanId, row.PlanId)))
        {
            SubscriptionStateMachine.Transition(
                subscription,
                SubscriptionStatus.Cancelled,
                "replaced_by_verified_plan_purchase");
            subscription.ChangedAt = now;
            // An upgrade keeps the Nursing course version the learner is studying: nobody is moved to a new batch.
            activatedSubscription.CourseVersion = subscription.CourseVersion ?? OetLearner.Api.Services.Entitlements.NursingCoursePolicy.G8;
        }
    }

    private async Task<Subscription> ResolveSubscriptionForApprovalAsync(
        ManualPaymentRequest row,
        BillingPlan? plan,
        BillingPlanVersion? planVersion,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var planCode = planVersion?.Code ?? plan?.Code ?? row.CourseId ?? row.CourseName;

        if (!string.IsNullOrWhiteSpace(row.QuoteId))
        {
            var quotedSubscriptionId = await _db.BillingQuotes
                .Where(q => q.Id == row.QuoteId && q.UserId == row.UserId)
                .Select(q => q.SubscriptionId)
                .FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(quotedSubscriptionId))
            {
                var quotedSubscription = await _db.Subscriptions
                    .FirstOrDefaultAsync(s => s.Id == quotedSubscriptionId && s.UserId == row.UserId, ct);
                if (quotedSubscription is not null)
                {
                    quotedSubscription.PlanId = planCode;
                    quotedSubscription.PlanVersionId = planVersion?.Id;
                    quotedSubscription.PriceAmount = planVersion?.Price ?? plan?.Price ?? row.AmountAmount;
                    quotedSubscription.Currency = planVersion?.Currency ?? plan?.Currency ?? row.Currency;
                    quotedSubscription.Interval = planVersion?.Interval ?? plan?.Interval ?? "one_time";
                    if (quotedSubscription.StartedAt == default) quotedSubscription.StartedAt = now;
                    if (quotedSubscription.NextRenewalAt <= now)
                    {
                        quotedSubscription.NextRenewalAt = now.AddMonths(Math.Max(1, planVersion?.DurationMonths ?? plan?.DurationMonths ?? 6));
                    }
                    return quotedSubscription;
                }
            }
        }

        // Match on the plan being approved ONLY. Subscriptions are many-per-user and
        // additive: falling back to "any subscription this user happens to have" would
        // overwrite an unrelated package in place, silently deleting access the learner
        // already paid for. No match ⇒ this is a new package ⇒ new row.
        var subscription = await _db.Subscriptions.FirstOrDefaultAsync(
            s => s.UserId == row.UserId && s.PlanId == planCode, ct);

        if (subscription is not null)
        {
            subscription.PlanId = planCode;
            subscription.PlanVersionId = planVersion?.Id;
            subscription.PriceAmount = planVersion?.Price ?? plan?.Price ?? row.AmountAmount;
            subscription.Currency = planVersion?.Currency ?? plan?.Currency ?? row.Currency;
            subscription.Interval = planVersion?.Interval ?? plan?.Interval ?? "one_time";
            if (subscription.StartedAt == default) subscription.StartedAt = now;
            if (subscription.NextRenewalAt <= now)
            {
                subscription.NextRenewalAt = now.AddMonths(Math.Max(1, planVersion?.DurationMonths ?? plan?.DurationMonths ?? 6));
            }
            return subscription;
        }

        subscription = new Subscription
        {
            Id = $"sub-{Guid.NewGuid():N}",
            UserId = row.UserId,
            PlanId = planCode,
            PlanVersionId = planVersion?.Id,
            // Pending on creation; ApproveAsync decides Active vs pending-manual from
            // the plan's delivery method.
            Status = SubscriptionStatus.Pending,
            StartedAt = now,
            ChangedAt = now,
            NextRenewalAt = now.AddMonths(Math.Max(1, planVersion?.DurationMonths ?? plan?.DurationMonths ?? 6)),
            PriceAmount = planVersion?.Price ?? plan?.Price ?? row.AmountAmount,
            Currency = planVersion?.Currency ?? plan?.Currency ?? row.Currency,
            Interval = planVersion?.Interval ?? plan?.Interval ?? "one_time",
            AccessDurationDays = Math.Max(1, planVersion?.AccessDurationDays ?? plan?.AccessDurationDays ?? 180),
        };
        _db.Subscriptions.Add(subscription);
        return subscription;
    }

    /// <summary>Two proof submissions belong to the same order when they carry the same
    /// quote. Quote-less orders (direct course purchases) fall back to the course id; a
    /// quoted and a quote-less submission are never the same order.</summary>
    private static bool IsSameOrder(string? quoteIdA, string? courseIdA, string? quoteIdB, string? courseIdB)
    {
        var hasQuoteA = !string.IsNullOrWhiteSpace(quoteIdA);
        var hasQuoteB = !string.IsNullOrWhiteSpace(quoteIdB);
        if (hasQuoteA || hasQuoteB)
        {
            return hasQuoteA && hasQuoteB && string.Equals(quoteIdA, quoteIdB, StringComparison.OrdinalIgnoreCase);
        }
        return string.Equals(courseIdA ?? string.Empty, courseIdB ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Clamp to the destination column width. Gateway-supplied values (transaction
    /// ids especially) are wider than the proof row's columns, and a receipt must never be
    /// lost to a length overflow on save.</summary>
    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength];

    /// <summary>Admin notes are varchar(1024): a longer note is clamped instead of failing the decision with a 500.</summary>
    private static string? TruncateNote(string? note)
        => note is null ? null : Truncate(note, 1024);

    private static string NormalizePaymentCategory(string? value)
        => string.Equals(value, "egypt", StringComparison.OrdinalIgnoreCase) || string.Equals(value, "inside_egypt", StringComparison.OrdinalIgnoreCase)
            ? "inside_egypt"
            : "international";
}

/// <summary>
/// Content-type sniffing for manual-payment proof files. Proofs are stored as
/// opaque <c>.bin</c> blobs via <see cref="IFileStorage"/> with no recorded MIME,
/// so the admin proof-viewer endpoint detects the type from magic bytes, and the
/// submit path uses the same logic to reject anything that is not an image or PDF.
/// </summary>
internal static class ManualPaymentProof
{
    /// <summary>Upper bound on proof file size — mirrors the media upload cap.</summary>
    internal static long MaxProofBytes => OetLearner.Api.Services.TunableConfig.Tunables.BillingLeftManualProofMaxMb.Value * 1024L * 1024L;

    /// <summary>Detect the content type of a proof file from its leading bytes.
    /// Returns <c>application/octet-stream</c> when the header matches no allowed
    /// image/PDF signature.</summary>
    internal static string SniffContentType(ReadOnlySpan<byte> bytes)
    {
        // JPEG: FF D8 FF
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return "image/jpeg";
        }
        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
            && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
        {
            return "image/png";
        }
        // GIF: "GIF87a" / "GIF89a"
        if (bytes.Length >= 6 && bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x38
            && (bytes[4] == 0x37 || bytes[4] == 0x39) && bytes[5] == 0x61)
        {
            return "image/gif";
        }
        // WEBP: "RIFF"...."WEBP"
        if (bytes.Length >= 12 && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46
            && bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
        {
            return "image/webp";
        }
        // PDF: "%PDF-"
        if (bytes.Length >= 5 && bytes[0] == 0x25 && bytes[1] == 0x50 && bytes[2] == 0x44 && bytes[3] == 0x46 && bytes[4] == 0x2D)
        {
            return "application/pdf";
        }
        return "application/octet-stream";
    }

    /// <summary>True when the bytes start with an allowed image or PDF signature.</summary>
    internal static bool IsAllowedProof(ReadOnlySpan<byte> bytes)
        => SniffContentType(bytes) != "application/octet-stream";
}
