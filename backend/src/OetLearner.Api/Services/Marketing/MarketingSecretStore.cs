using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Marketing;

/// <summary>
/// Write-only store for the marketing secrets (Meta Conversions API token, Google Analytics API secret, TikTok Events API token). Values are encrypted
/// with ASP.NET Data Protection and kept in an <c>AdminTunables</c> row no tunable declares, so they never show on the tunables page,
/// are never returned by any endpoint, and need no migration. Managed from Admin > Marketing analytics.
/// </summary>
public sealed class MarketingSecretStore(LearnerDbContext db, IDataProtectionProvider protection, TimeProvider clock)
{
    public const string MetaCapiToken = "meta_capi_token";
    public const string Ga4ApiSecret = "ga4_api_secret";
    public const string TikTokEventsToken = "tiktok_events_token";
    public static readonly IReadOnlyList<string> Names = [MetaCapiToken, Ga4ApiSecret, TikTokEventsToken];

    private const string Purpose = "Marketing.Secret.v1";

    private static string KeyOf(string name) => "marketing.secret." + name;

    public async Task<string?> GetAsync(string name, CancellationToken ct)
    {
        var row = await db.AdminTunables.AsNoTracking().FirstOrDefaultAsync(t => t.Key == KeyOf(name), ct);
        if (row is null || string.IsNullOrEmpty(row.ValueJson)) return null;
        try
        {
            return protection.CreateProtector(Purpose).Unprotect(row.ValueJson);
        }
        catch (Exception)
        {
            // A value written under a lost key ring reads as "not set", never as an error that blocks the sender.
            return null;
        }
    }

    public async Task<IReadOnlyList<(string Name, bool Configured, DateTimeOffset? UpdatedAt, string? UpdatedBy)>> StatusAsync(CancellationToken ct)
    {
        var keys = Names.Select(KeyOf).ToList();
        var rows = await db.AdminTunables.AsNoTracking().Where(t => keys.Contains(t.Key)).ToListAsync(ct);
        return Names.Select(name =>
        {
            var row = rows.FirstOrDefault(r => r.Key == KeyOf(name));
            return (name, row is not null && !string.IsNullOrEmpty(row.ValueJson), (DateTimeOffset?)row?.UpdatedAt, row?.UpdatedBy);
        }).ToList();
    }

    /// <summary>Saves the secret, or clears it when <paramref name="value"/> is blank.</summary>
    public async Task SetAsync(string name, string? value, string actorName, CancellationToken ct)
    {
        var key = KeyOf(name);
        var row = await db.AdminTunables.FirstOrDefaultAsync(t => t.Key == key, ct);
        if (string.IsNullOrWhiteSpace(value))
        {
            if (row is not null) db.AdminTunables.Remove(row);
        }
        else
        {
            var cipher = protection.CreateProtector(Purpose).Protect(value.Trim());
            if (row is null)
            {
                row = new AdminTunable { Key = key };
                db.AdminTunables.Add(row);
            }

            row.ValueJson = cipher;
            row.UpdatedBy = actorName.Length <= 128 ? actorName : actorName[..128];
            row.UpdatedAt = clock.GetUtcNow();
        }

        await db.SaveChangesAsync(ct);
    }
}
