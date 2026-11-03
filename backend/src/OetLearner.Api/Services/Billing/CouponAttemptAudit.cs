using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Billing;

/// <summary>Keeps a record of a discount code a learner entered that was refused, so the campaign report can count refused attempts by reason.</summary>
public interface ICouponAttemptAudit
{
    /// <summary>Never throws and never blocks the quote for long: any failure is logged and swallowed.</summary>
    Task RecordAsync(string? userId, string? typedCode, string? errorCode, IEnumerable<string?>? productCodes, CancellationToken ct);
}

/// <summary>
/// Writes one <c>AuditEvent</c> (action <see cref="CouponAttemptReasons.AuditAction"/>, resource type <c>DiscountCode</c>, resource id = the typed code,
/// trimmed and lower case) per refused attempt. It writes through its OWN scope and database context, so the half-finished quote that was
/// refused (its unsaved draft subscription, its rolled-back reservation) can never be saved by this write, and the record survives the
/// request failing. A code longer than 64 characters is never stored, and the same learner, code and reason is recorded at most once per
/// window (an admin tunable; a cheap in-memory check first, then the table, so a loop cannot flood it). Both switches are tunables.
/// </summary>
public sealed class CouponAttemptAudit(IServiceScopeFactory scopes, ILogger<CouponAttemptAudit> logger) : ICouponAttemptAudit
{
    private const int MaxRememberedAttempts = 5000;

    private readonly ConcurrentDictionary<string, DateTimeOffset> recent = new(StringComparer.Ordinal);

    public async Task RecordAsync(string? userId, string? typedCode, string? errorCode, IEnumerable<string?>? productCodes, CancellationToken ct)
    {
        var key = string.Empty;
        try
        {
            if (!Tunables.BillingCouponFailedAttemptLogging.Value) return;
            if (string.IsNullOrWhiteSpace(userId) || !CouponAttemptReasons.IsRecordable(errorCode)) return;
            var code = CouponAttemptReasons.NormaliseTypedCode(typedCode);
            if (code is null) return;

            var now = DateTimeOffset.UtcNow;
            var cutoff = now - TimeSpan.FromMinutes(Math.Clamp(Tunables.BillingCouponFailedAttemptWindowMinutes.Value, 1, 1440));
            var actorId = userId.Length > 64 ? userId[..64] : userId;
            key = $"{actorId}|{code}|{errorCode}";
            if (!ClaimSlot(key, now, cutoff))
            {
                key = string.Empty; // someone else holds the slot; nothing to give back
                return;
            }

            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

            // The in-memory check only knows this process; the table also covers a restart and the other deployment slot.
            var earlier = await db.AuditEvents.AsNoTracking()
                .Where(item => item.ActorId == actorId
                    && item.ResourceType == CouponAttemptReasons.AuditResourceType
                    && item.ResourceId == code
                    && item.Action == CouponAttemptReasons.AuditAction
                    && item.OccurredAt >= cutoff)
                .Select(item => item.Details)
                .Take(20)
                .ToListAsync(ct);
            if (earlier.Any(details => CouponAttemptReasons.ReadReason(details) == errorCode)) return;

            var products = (productCodes ?? Array.Empty<string?>())
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Select(item => item!.Trim().ToLowerInvariant())
                .Select(item => item.Length > 64 ? item[..64] : item)
                .Distinct(StringComparer.Ordinal)
                .Take(CouponAttemptReasons.MaxProductCodes)
                .ToList();

            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = now,
                ActorId = actorId,
                ActorAuthAccountId = null,
                ActorName = "learner",
                Action = CouponAttemptReasons.AuditAction,
                ResourceType = CouponAttemptReasons.AuditResourceType,
                ResourceId = code,
                Details = JsonSerializer.Serialize(new
                {
                    reason = errorCode,
                    code,
                    learnerId = actorId,
                    productCodes = products,
                    occurredAtUtc = now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                }),
            });
            await db.SaveChangesAsync(ct);
            key = string.Empty; // recorded: the slot stays claimed until the window passes
        }
        catch (OperationCanceledException)
        {
            GiveBack(key);
        }
        catch (Exception ex)
        {
            GiveBack(key);
            // The text the learner typed is deliberately not logged.
            logger.LogWarning(ex, "A refused discount-code attempt could not be recorded; the quote is not affected.");
        }
    }

    /// <summary>True when this process has not recorded the same learner, code and reason inside the window (and takes the slot).</summary>
    private bool ClaimSlot(string key, DateTimeOffset now, DateTimeOffset cutoff)
    {
        if (recent.Count > MaxRememberedAttempts)
        {
            foreach (var stale in recent.Where(item => item.Value < cutoff).Select(item => item.Key).ToList())
            {
                recent.TryRemove(stale, out _);
            }

            // A flood of distinct keys: start over rather than grow without bound.
            if (recent.Count > MaxRememberedAttempts) recent.Clear();
        }

        while (true)
        {
            if (recent.TryAdd(key, now)) return true;
            if (!recent.TryGetValue(key, out var last)) continue;
            if (last >= cutoff) return false;
            if (recent.TryUpdate(key, now, last)) return true;
        }
    }

    private void GiveBack(string key)
    {
        if (key.Length > 0) recent.TryRemove(key, out _);
    }
}
