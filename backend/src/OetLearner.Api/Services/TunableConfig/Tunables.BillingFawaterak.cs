namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Fawaterk API v2 to v3 migration switches (owner hand-off 11 Dec 2026, section 07). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    public static readonly Tunable<string> BillingFawaterakApiVersion = Choice(
        "billing.fawaterak_api_version", "Billing", "Fawaterk API version for new payments",
        "v2 (default): new Fawaterk payments are created with the old invoice API, which Fawaterk retires on 31 Dec 2026. v3: new payments use the OAuth transaction API; needs the v3 client id and secret saved on Billing > Payment gateways and a sandbox payment proof first. Payments already started on either version keep completing and reconciling whichever value this has. To stop Fawaterk after v2 ends, switch the Fawaterak route off in the gateway priority; never switch back to v2 after that date.",
        "v2", new[] { "v2", "v3" });

    public static readonly Tunable<IReadOnlyList<string>> BillingFawaterakV3PilotUserIds = Csv(
        "billing.fawaterak_v3_pilot_user_ids", "Billing", "Fawaterk v3 test accounts",
        "Learner account ids, comma separated, whose NEW Fawaterk payments use v3 while everyone else follows the version setting above. For a controlled live test; clear it afterwards. Empty (default) = nobody. To roll back to v2 for everyone, set the version to v2 AND clear this list.",
        "");

    public static readonly Tunable<bool> BillingFawaterakV2LookupEnabled = Bool(
        "billing.fawaterak_v2_lookup_enabled", "Billing", "Look up old Fawaterk v2 invoices",
        "On (default): payments that were started on the v2 invoice API are still confirmed and reconciled with Fawaterk. Turn this off only after Fawaterk has retired v2 and every v2 payment has been reconciled; those lookups then stop instead of failing every sweep.",
        true);
}
