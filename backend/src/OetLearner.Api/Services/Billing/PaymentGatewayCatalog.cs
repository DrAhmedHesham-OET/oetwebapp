using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services.Billing;

public interface IPaymentGatewayCatalog
{
    Task<IReadOnlyList<PaymentGatewayToggle>> EnsureSeededAsync(CancellationToken ct);

    /// <summary>
    /// The live (enabled + configured) gateways of ONE region, in the admin's order. The first entry
    /// is the MAIN gateway: it carries the MAIN badge and is the checkout's default selection.
    /// </summary>
    Task<IReadOnlyList<LearnerPaymentMethodDto>> ListLearnerMethodsAsync(string region, CancellationToken ct);

    /// <summary>Name of the MAIN gateway of a region, or null when nothing is live there.</summary>
    Task<string?> GetMainGatewayAsync(string region, CancellationToken ct);

    /// <summary>True when the gateway is switched on in at least one region.</summary>
    Task<bool> IsEnabledAsync(string gatewayName, CancellationToken ct);

    Task<IReadOnlyList<AdminPaymentGatewayDto>> ListAdminAsync(CancellationToken ct);
    Task<AdminPaymentGatewayDto> UpdateAsync(string name, AdminPaymentGatewayUpdateRequest request, string? adminId, CancellationToken ct);

    /// <summary>
    /// Saves one region's complete layout (order + ON/OFF) atomically. The listed order becomes the
    /// display order, and the first live gateway becomes MAIN. Never touches credentials or the
    /// other region.
    /// </summary>
    Task<IReadOnlyList<AdminPaymentGatewayDto>> SaveLayoutAsync(
        AdminPaymentGatewayLayoutRequest request, string? adminId, string? adminName, CancellationToken ct);
}

public sealed record LearnerPaymentMethodDto(
    string Name,
    string Label,
    string IconName,
    string Mode,
    string? Badge,
    bool Recommended,
    string Region);

public sealed record AdminPaymentGatewayDto(
    string Name,
    string Label,
    string CandidateLabel,
    string Region,
    string Mode,
    string IconName,
    bool IsEnabled,
    bool IsPrimary,
    int DisplayOrder,
    bool IsConfigured,
    string ApiKeyMasked,
    string HashKeyMasked,
    string? ProviderKey,
    string WebhookSecretMasked,
    string? CompanyId,
    string? V3ClientId = null,
    string V3SecretMasked = "",
    string? V3ApiBaseUrl = null);

public sealed record AdminPaymentGatewayUpdateRequest(
    bool? IsEnabled,
    bool? IsPrimary,
    int? DisplayOrder,
    string? ApiKey,
    string? HashApiKey,
    string? ProviderKey,
    string? WebhookSecret,
    string? CompanyId,
    string? Region = null,
    string? V3ClientId = null,
    string? V3ClientSecret = null,
    string? V3ApiBaseUrl = null);

public sealed record AdminPaymentGatewayLayoutItem(string Name, bool IsEnabled);

public sealed record AdminPaymentGatewayLayoutRequest(string Region, IReadOnlyList<AdminPaymentGatewayLayoutItem> Items);

public sealed class PaymentGatewayCatalog : IPaymentGatewayCatalog
{
    public const string SecretMask = "********";

    /// <summary>Shown instead of the mask when a saved Whop signing secret cannot be decrypted. Never a value: an echo of it is ignored on save.</summary>
    public const string UnreadableSecretDisplay = "Unreadable, re-enter";

    private readonly LearnerDbContext _db;
    private readonly IRuntimeSettingsProvider _runtimeSettings;
    private readonly IOptions<BillingOptions> _billing;
    private readonly ILogger<PaymentGatewayCatalog>? _logger;

    public PaymentGatewayCatalog(
        LearnerDbContext db,
        IRuntimeSettingsProvider runtimeSettings,
        IOptions<BillingOptions> billing,
        ILogger<PaymentGatewayCatalog>? logger = null)
    {
        _db = db;
        _runtimeSettings = runtimeSettings;
        _billing = billing;
        _logger = logger;
    }

    public async Task<IReadOnlyList<PaymentGatewayToggle>> EnsureSeededAsync(CancellationToken ct)
    {
        var rows = await _db.PaymentGatewayToggles.ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var added = false;
        foreach (var seed in DefaultCatalog())
        {
            // Seeded by gateway NAME so a gateway the admin has already placed (in any region) is never
            // re-created; extra regional placements exist only because an admin saved them.
            if (rows.Any(row => string.Equals(row.Name, seed.Name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            seed.CreatedAt = now;
            seed.UpdatedAt = now;
            _db.PaymentGatewayToggles.Add(seed);
            rows.Add(seed);
            added = true;
        }

        if (added)
        {
            await _db.SaveChangesAsync(ct);
        }

        return rows.OrderBy(r => r.DisplayOrder).ThenBy(r => r.Name).ToList();
    }

    public async Task<IReadOnlyList<LearnerPaymentMethodDto>> ListLearnerMethodsAsync(string region, CancellationToken ct)
    {
        var rows = await EnsureSeededAsync(ct);
        var effective = await _runtimeSettings.GetAsync(ct);
        var sandbox = _billing.Value.AllowSandboxFallbacks;
        var wanted = NormalizeRegion(region);

        var live = LiveInOrder(rows, wanted, effective, sandbox);
        if (live.Count == 0)
        {
            // Monitoring signal (checkout incident 2026-10-25): a region with gateways the admin switched ON but
            // none usable means missing credentials. The candidate must be told card payment is unavailable
            // there, and operations must see why - this line is the alert to filter on.
            var enabledButNotLive = rows
                .Where(row => IsPlacedIn(row.Region, wanted) && row.IsEnabled)
                .Select(row => row.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (enabledButNotLive.Count > 0)
            {
                _logger?.LogWarning(
                    "Checkout: region {Region} has gateways switched ON ({Gateways}) but none is configured, so no online payment method is offered there.",
                    wanted,
                    string.Join(", ", enabledButNotLive));
            }
        }

        return live
            .Select((row, index) => new LearnerPaymentMethodDto(
                row.Name,
                row.CandidateLabel,
                row.IconName,
                row.Mode,
                index == 0 ? "MAIN" : null,
                index == 0,
                wanted))
            .ToList();
    }

    public async Task<string?> GetMainGatewayAsync(string region, CancellationToken ct)
        => (await ListLearnerMethodsAsync(region, ct)).FirstOrDefault()?.Name;

    public async Task<bool> IsEnabledAsync(string gatewayName, CancellationToken ct)
    {
        var rows = await EnsureSeededAsync(ct);
        var name = gatewayName.Trim();
        return rows.Any(candidate => candidate.IsEnabled
            && string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<IReadOnlyList<AdminPaymentGatewayDto>> ListAdminAsync(CancellationToken ct)
    {
        var rows = await EnsureSeededAsync(ct);
        var effective = await _runtimeSettings.GetAsync(ct);
        return BuildAdminList(rows, effective);
    }

    public async Task<AdminPaymentGatewayDto> UpdateAsync(string name, AdminPaymentGatewayUpdateRequest request, string? adminId, CancellationToken ct)
    {
        var rows = await EnsureSeededAsync(ct);
        var wantedRegion = string.IsNullOrWhiteSpace(request.Region) ? null : SectionOf(request.Region);
        var row = rows
            .Where(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase))
            .Where(r => wantedRegion is null || SectionOf(r.Region) == wantedRegion)
            .OrderBy(r => SectionOf(r.Region) == PaymentGatewayRegions.Global ? 0 : 1)
            .FirstOrDefault()
            ?? throw new KeyNotFoundException($"Unknown payment gateway '{name}'.");

        var now = DateTimeOffset.UtcNow;
        if (request.IsEnabled.HasValue) row.IsEnabled = request.IsEnabled.Value;
        if (request.DisplayOrder.HasValue) row.DisplayOrder = request.DisplayOrder.Value;
        if (request.IsPrimary == true)
        {
            // MAIN is "first in the region's order": making a gateway MAIN moves it to the top.
            MoveToTop(rows, row);
        }

        row.UpdatedAt = now;
        row.UpdatedByAdminId = adminId;

        var settingsChanged = await ApplySecretsAsync(row.Name, request, ct);
        var effective = await _runtimeSettings.GetAsync(ct);
        SyncPrimaryMirror(rows, effective, _billing.Value.AllowSandboxFallbacks, now);
        await _db.SaveChangesAsync(ct);
        if (settingsChanged)
        {
            _runtimeSettings.Invalidate();
            effective = await _runtimeSettings.GetAsync(ct);
        }

        var mainIds = MainIds(rows, effective, _billing.Value.AllowSandboxFallbacks);
        return ToAdminDto(row, effective, mainIds.Contains(row.Id));
    }

    public async Task<IReadOnlyList<AdminPaymentGatewayDto>> SaveLayoutAsync(
        AdminPaymentGatewayLayoutRequest request, string? adminId, string? adminName, CancellationToken ct)
    {
        var region = (request.Region ?? string.Empty).Trim().ToLowerInvariant();
        if (region != PaymentGatewayRegions.Global && region != PaymentGatewayRegions.Egypt)
        {
            throw new ArgumentException("Region must be 'global' or 'egypt'.");
        }

        var items = request.Items ?? Array.Empty<AdminPaymentGatewayLayoutItem>();
        var requestedNames = items.Select(i => (i.Name ?? string.Empty).Trim().ToLowerInvariant()).ToList();
        if (requestedNames.Any(n => n.Length == 0) || requestedNames.Distinct().Count() != requestedNames.Count)
        {
            throw new ArgumentException("Each gateway can appear only once in a region.");
        }

        var rows = await EnsureSeededAsync(ct);
        var all = rows.ToList();
        var placed = all.Where(r => SectionOf(r.Region) == region).ToList();
        var now = DateTimeOffset.UtcNow;

        var ordered = new List<PaymentGatewayToggle>();
        foreach (var item in items)
        {
            var name = item.Name.Trim();
            var row = placed.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
            if (row is null)
            {
                // First time this gateway is placed in this region: copy its presentation from an existing
                // placement of the same gateway. It starts exactly as the admin set it in the draft.
                var template = all.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new KeyNotFoundException($"Unknown payment gateway '{name}'.");
                row = new PaymentGatewayToggle
                {
                    Id = $"pgt-{template.Name}-{region}",
                    Name = template.Name,
                    Label = template.Label,
                    CandidateLabel = template.CandidateLabel,
                    Region = region,
                    Mode = template.Mode,
                    IconName = template.IconName,
                    CreatedAt = now,
                };
                _db.PaymentGatewayToggles.Add(row);
                all.Add(row);
                placed.Add(row);
            }

            row.IsEnabled = item.IsEnabled;
            ordered.Add(row);
        }

        // Placements the draft did not mention keep their relative order after the listed ones.
        var rest = placed
            .Where(r => !ordered.Contains(r))
            .OrderBy(r => r.DisplayOrder)
            .ThenBy(r => r.Name)
            .ToList();
        var finalOrder = ordered.Concat(rest).ToList();
        for (var i = 0; i < finalOrder.Count; i++)
        {
            finalOrder[i].DisplayOrder = (i + 1) * 10;
            finalOrder[i].UpdatedAt = now;
            finalOrder[i].UpdatedByAdminId = adminId;
        }

        var effective = await _runtimeSettings.GetAsync(ct);
        SyncPrimaryMirror(all, effective, _billing.Value.AllowSandboxFallbacks, now);

        _db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now,
            ActorId = adminId ?? "unknown",
            ActorName = string.IsNullOrWhiteSpace(adminName) ? "Admin" : adminName,
            Action = "billing.payment_gateways.layout_saved",
            ResourceType = "PaymentGatewayLayout",
            ResourceId = region,
            Details = JsonSerializer.Serialize(new
            {
                region,
                gateways = finalOrder.Select((row, index) => new
                {
                    position = index + 1,
                    name = row.Name,
                    enabled = row.IsEnabled,
                }).ToList(),
            }),
        });

        await _db.SaveChangesAsync(ct);
        return BuildAdminList(all, effective);
    }

    private async Task<bool> ApplySecretsAsync(string gatewayName, AdminPaymentGatewayUpdateRequest request, CancellationToken ct)
    {
        if (!NeedsSecretWrite(request))
        {
            return false;
        }

        var row = await _db.RuntimeSettings.FirstOrDefaultAsync(r => r.Id == "default", ct);
        var now = DateTimeOffset.UtcNow;
        if (row is null)
        {
            row = new RuntimeSettingsRow { Id = "default", UpdatedAt = now };
            _db.RuntimeSettings.Add(row);
        }

        var changed = false;
        if (string.Equals(gatewayName, PaymentGatewayNames.Whop, StringComparison.OrdinalIgnoreCase))
        {
            changed |= TryProtect(request.ApiKey, value => row.WhopApiKeyEncrypted = value);
            changed |= TryProtect(request.WebhookSecret, value => row.WhopWebhookSecretEncrypted = value);
            if (request.CompanyId is not null && request.CompanyId != SecretMask)
            {
                row.WhopCompanyId = string.IsNullOrWhiteSpace(request.CompanyId) ? null : request.CompanyId.Trim();
                changed = true;
            }
        }
        else if (string.Equals(gatewayName, PaymentGatewayNames.Fawaterak, StringComparison.OrdinalIgnoreCase))
        {
            changed |= TryProtect(request.HashApiKey ?? request.ApiKey, value => row.FawaterakHashApiKeyEncrypted = value);
            if (request.ProviderKey is not null && request.ProviderKey != SecretMask)
            {
                row.FawaterakProviderKey = string.IsNullOrWhiteSpace(request.ProviderKey) ? null : request.ProviderKey.Trim();
                changed = true;
            }
            if (request.V3ClientId is not null && request.V3ClientId != SecretMask)
            {
                row.FawaterakV3ClientId = string.IsNullOrWhiteSpace(request.V3ClientId) ? null : request.V3ClientId.Trim();
                changed = true;
            }
            if (request.V3ApiBaseUrl is not null)
            {
                if (!string.IsNullOrWhiteSpace(request.V3ApiBaseUrl)
                    && !OetLearner.Api.Services.Billing.Gateways.FawaterakGateway.IsAllowedV3Host(request.V3ApiBaseUrl.Trim()))
                {
                    throw ApiException.Validation(
                        "fawaterak_v3_host_not_allowed",
                        "The Fawaterk v3 base URL must be https://app.fawaterak.com (live) or https://staging.fawaterk.com (sandbox).",
                        [new ApiFieldError("v3ApiBaseUrl", "invalid", "Use an approved Fawaterk host.")]);
                }

                row.FawaterakV3ApiBaseUrl = string.IsNullOrWhiteSpace(request.V3ApiBaseUrl) ? null : request.V3ApiBaseUrl.Trim();
                changed = true;
            }
            changed |= TryProtect(request.V3ClientSecret, value => row.FawaterakV3ClientSecretEncrypted = value);
        }

        if (changed)
        {
            row.UpdatedAt = now;
            row.UpdatedByUserId = null;
        }

        return changed;
    }

    private bool TryProtect(string? input, Action<string?> setter)
    {
        if (input is null || input == SecretMask || input == UnreadableSecretDisplay)
        {
            return false;
        }

        var trimmed = input.Trim();
        setter(trimmed.Length == 0 ? null : _runtimeSettings.Protect(trimmed));
        return true;
    }

    private static bool NeedsSecretWrite(AdminPaymentGatewayUpdateRequest request)
        => request.ApiKey is not null
           || request.HashApiKey is not null
           || request.ProviderKey is not null
           || request.WebhookSecret is not null
           || request.V3ClientId is not null
           || request.V3ClientSecret is not null
           || request.V3ApiBaseUrl is not null
           || request.CompanyId is not null;

    private IReadOnlyList<AdminPaymentGatewayDto> BuildAdminList(IEnumerable<PaymentGatewayToggle> rows, EffectiveSettings effective)
    {
        var list = rows.ToList();
        var mainIds = MainIds(list, effective, _billing.Value.AllowSandboxFallbacks);
        return list
            .OrderBy(row => SectionOf(row.Region) == PaymentGatewayRegions.Global ? 0 : 1)
            .ThenBy(row => row.DisplayOrder)
            .ThenBy(row => row.Name)
            .Select(row => ToAdminDto(row, effective, mainIds.Contains(row.Id)))
            .ToList();
    }

    private AdminPaymentGatewayDto ToAdminDto(PaymentGatewayToggle row, EffectiveSettings effective, bool isMain)
        => new(
            row.Name,
            row.Label,
            row.CandidateLabel,
            SectionOf(row.Region),
            row.Mode,
            row.IconName,
            row.IsEnabled,
            isMain,
            row.DisplayOrder,
            IsConfigured(row.Name, effective, sandbox: false),
            Mask(row.Name is PaymentGatewayNames.Whop ? effective.Whop.ApiKey : null),
            Mask(row.Name is PaymentGatewayNames.Fawaterak ? effective.Fawaterak.HashApiKey : null),
            row.Name is PaymentGatewayNames.Fawaterak ? effective.Fawaterak.ProviderKey : row.Name is PaymentGatewayNames.Whop ? effective.Whop.CompanyId : null,
            row.Name is PaymentGatewayNames.Whop ? WhopWebhookSecretDisplay(effective.Whop.WebhookSecret) : string.Empty,
            row.Name is PaymentGatewayNames.Whop ? effective.Whop.CompanyId : null,
            row.Name is PaymentGatewayNames.Fawaterak ? effective.Fawaterak.V3ClientId : null,
            Mask(row.Name is PaymentGatewayNames.Fawaterak ? effective.Fawaterak.V3ClientSecret : null),
            row.Name is PaymentGatewayNames.Fawaterak ? effective.Fawaterak.V3ApiBaseUrl : null);

    private static string Mask(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : SecretMask;

    /// <summary>
    /// Masked secret, or an "unreadable" label when a saved Whop webhook secret cannot be decrypted (the key ring
    /// changed or was lost), so a missing signature check is visible to the admin. Display only; no value is shown.
    /// </summary>
    private string WhopWebhookSecretDisplay(string? effectiveSecret)
    {
        var cipher = _runtimeSettings.CurrentSnapshot?.Raw.WhopWebhookSecretEncrypted;
        // Unreadable only while nothing else (a deployment fallback) is verifying signatures either.
        return !string.IsNullOrEmpty(cipher) && _runtimeSettings.Unprotect(cipher) is null && string.IsNullOrWhiteSpace(effectiveSecret)
            ? UnreadableSecretDisplay
            : Mask(effectiveSecret);
    }

    /// <summary>The admin screens have two sections; any legacy region value other than egypt sits in global.</summary>
    private static string SectionOf(string? rowRegion)
        => string.Equals(rowRegion?.Trim(), PaymentGatewayRegions.Egypt, StringComparison.OrdinalIgnoreCase)
            ? PaymentGatewayRegions.Egypt
            : PaymentGatewayRegions.Global;

    private static string NormalizeRegion(string? region) => SectionOf(region);

    /// <summary>A row is offered in a region when it was placed there (a legacy "all" row is offered in both).</summary>
    private static bool IsPlacedIn(string rowRegion, string wanted)
        => string.Equals(rowRegion, PaymentGatewayRegions.All, StringComparison.OrdinalIgnoreCase)
           || string.Equals(rowRegion, wanted, StringComparison.OrdinalIgnoreCase);

    private static List<PaymentGatewayToggle> LiveInOrder(
        IEnumerable<PaymentGatewayToggle> rows, string region, EffectiveSettings effective, bool sandbox)
        => LiveInOrder(rows, region, name => IsConfigured(name, effective, sandbox));

    /// <summary>
    /// The live (enabled + configured) gateways of ONE region, in the admin's order; the first is MAIN.
    /// The single rule the candidate checkout, the admin screen and the checkout self-check all share. The
    /// order and the MAIN gateway are the ONLY things the priority setting controls: which gateways exist in
    /// a region is decided by placement, the ON/OFF switch and configuration, never by priority.
    /// </summary>
    public static List<PaymentGatewayToggle> LiveInOrder(
        IEnumerable<PaymentGatewayToggle> rows, string region, Func<string, bool> isConfigured)
        => rows
            .Where(row => IsPlacedIn(row.Region, region))
            .Where(row => row.IsEnabled)
            .Where(row => isConfigured(row.Name))
            .OrderBy(row => row.DisplayOrder)
            .ThenBy(row => row.Name)
            .DistinctBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Ids of the MAIN placement of each region: the first live gateway in that region's order.</summary>
    private static HashSet<string> MainIds(IEnumerable<PaymentGatewayToggle> rows, EffectiveSettings effective, bool sandbox)
    {
        var list = rows.ToList();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var region in new[] { PaymentGatewayRegions.Global, PaymentGatewayRegions.Egypt })
        {
            var main = LiveInOrder(list, region, effective, sandbox).FirstOrDefault();
            if (main is not null)
            {
                ids.Add(main.Id);
            }
        }

        return ids;
    }

    /// <summary>
    /// Keeps the stored IsPrimary flag equal to "first live gateway of the region", so anything that still
    /// reads the column sees the same MAIN the candidate checkout derives.
    /// </summary>
    private static void SyncPrimaryMirror(
        IEnumerable<PaymentGatewayToggle> rows, EffectiveSettings effective, bool sandbox, DateTimeOffset now)
    {
        var list = rows.ToList();
        var mainIds = MainIds(list, effective, sandbox);
        foreach (var row in list)
        {
            var shouldBeMain = mainIds.Contains(row.Id);
            if (row.IsPrimary != shouldBeMain)
            {
                row.IsPrimary = shouldBeMain;
                row.UpdatedAt = now;
            }
        }
    }

    private static void MoveToTop(IEnumerable<PaymentGatewayToggle> rows, PaymentGatewayToggle target)
    {
        var section = SectionOf(target.Region);
        var siblings = rows
            .Where(r => SectionOf(r.Region) == section && !ReferenceEquals(r, target))
            .OrderBy(r => r.DisplayOrder)
            .ThenBy(r => r.Name)
            .ToList();
        target.DisplayOrder = 10;
        for (var i = 0; i < siblings.Count; i++)
        {
            siblings[i].DisplayOrder = (i + 2) * 10;
        }
    }

    private static bool IsConfigured(string name, EffectiveSettings effective, bool sandbox)
        => name switch
        {
            PaymentGatewayNames.Whop => sandbox || effective.Whop.IsConfigured,
            PaymentGatewayNames.Fawaterak => sandbox || effective.Fawaterak.IsConfigured,
            PaymentGatewayNames.Stripe => sandbox || !string.IsNullOrWhiteSpace(effective.Billing.StripeSecretKey),
            PaymentGatewayNames.PayPal => sandbox || (!string.IsNullOrWhiteSpace(effective.Billing.PayPalClientId)
                                                       && !string.IsNullOrWhiteSpace(effective.Billing.PayPalClientSecret)),
            PaymentGatewayNames.Paymob => sandbox || effective.Paymob.IsConfigured,
            PaymentGatewayNames.PayTabs => sandbox || effective.PayTabs.IsConfigured,
            PaymentGatewayNames.EasyKash => sandbox || effective.EasyKash.IsConfigured,
            PaymentGatewayNames.CheckoutCom => sandbox || effective.CheckoutCom.IsConfigured,
            _ => false,
        };

    public static IReadOnlyList<PaymentGatewayToggle> DefaultCatalog()
    {
        var now = DateTimeOffset.UtcNow;
        return
        [
            New("pgt-fawaterak", PaymentGatewayNames.Fawaterak, "Fawaterak", "Pay with Fawaterak", PaymentGatewayRegions.Global, PaymentGatewayModes.Iframe, "wallet", enabled: true, primary: true, order: 10, now),
            New("pgt-whop", PaymentGatewayNames.Whop, "Whop", "Pay with Whop", PaymentGatewayRegions.Global, PaymentGatewayModes.Embedded, "credit-card", enabled: true, primary: false, order: 20, now),
            New("pgt-stripe", PaymentGatewayNames.Stripe, "Stripe", "Pay with Stripe", PaymentGatewayRegions.Global, PaymentGatewayModes.Redirect, "credit-card", enabled: false, primary: false, order: 30, now),
            New("pgt-paypal", PaymentGatewayNames.PayPal, "PayPal", "Pay with PayPal", PaymentGatewayRegions.Global, PaymentGatewayModes.Embedded, "paypal", enabled: false, primary: false, order: 40, now),
            New("pgt-checkoutcom", PaymentGatewayNames.CheckoutCom, "Checkout.com", "Pay with Checkout.com", PaymentGatewayRegions.Egypt, PaymentGatewayModes.Redirect, "credit-card", enabled: false, primary: false, order: 45, now),
            New("pgt-paymob", PaymentGatewayNames.Paymob, "Paymob", "Pay with Paymob", PaymentGatewayRegions.Egypt, PaymentGatewayModes.Redirect, "wallet", enabled: false, primary: false, order: 50, now),
            New("pgt-paytabs", PaymentGatewayNames.PayTabs, "PayTabs", "Pay with PayTabs", PaymentGatewayRegions.Egypt, PaymentGatewayModes.Redirect, "credit-card", enabled: false, primary: false, order: 60, now),
            New("pgt-easykash", PaymentGatewayNames.EasyKash, "Easy Cash", "Pay with Easy Cash", PaymentGatewayRegions.Egypt, PaymentGatewayModes.Redirect, "wallet", enabled: false, primary: false, order: 70, now),
        ];
    }

    private static PaymentGatewayToggle New(
        string id,
        string name,
        string label,
        string candidateLabel,
        string region,
        string mode,
        string icon,
        bool enabled,
        bool primary,
        int order,
        DateTimeOffset now)
        => new()
        {
            Id = id,
            Name = name,
            Label = label,
            CandidateLabel = candidateLabel,
            Region = region,
            Mode = mode,
            IconName = icon,
            IsEnabled = enabled,
            IsPrimary = primary,
            DisplayOrder = order,
            CreatedAt = now,
            UpdatedAt = now,
        };
}
