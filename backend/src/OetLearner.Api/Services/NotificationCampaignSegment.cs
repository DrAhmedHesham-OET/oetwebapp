using System.Text.Json;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services;

/// <summary>
/// The audience filter saved on a notification campaign. "{}" means no filter. Accepted keys, each a text or a list of texts:
/// role/roles, profession/professions, subscriptionStatus/subscriptionStatuses, plan/plans. Different filters combine with AND,
/// values inside one filter with OR. A filter that cannot be understood is refused, never ignored, because ignoring it would
/// silently widen the audience.
/// </summary>
public sealed record NotificationCampaignSegment(
    List<string> Roles,
    List<string> Professions,
    List<SubscriptionStatus> SubscriptionStatuses,
    List<string> Plans)
{
    private static readonly string[] KnownRoles =
    [
        ApplicationUserRoles.Learner,
        ApplicationUserRoles.Expert,
        ApplicationUserRoles.Admin,
        ApplicationUserRoles.Sponsor,
    ];

    public static NotificationCampaignSegment Parse(string? json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json ?? string.Empty);
        }
        catch (JsonException)
        {
            throw Invalid("The segment is not valid JSON. Use {} for everyone, or for example {\"professions\":[\"nursing\"]}.");
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw Invalid("The segment must be a JSON object. Use {} for everyone, or for example {\"professions\":[\"nursing\"]}.");
            }

            var roles = new List<string>();
            var professions = new List<string>();
            var statuses = new List<SubscriptionStatus>();
            var plans = new List<string>();

            foreach (var property in document.RootElement.EnumerateObject())
            {
                switch (property.Name.Trim().ToLowerInvariant())
                {
                    case "role":
                    case "roles":
                        roles.AddRange(ReadValues(property).Select(ParseRole));
                        break;
                    case "profession":
                    case "professions":
                        professions.AddRange(ReadValues(property).Select(value => value.ToLowerInvariant()));
                        break;
                    case "subscriptionstatus":
                    case "subscriptionstatuses":
                        statuses.AddRange(ReadValues(property).Select(ParseStatus));
                        break;
                    case "plan":
                    case "plans":
                        plans.AddRange(ReadValues(property));
                        break;
                    default:
                        throw Invalid($"Unknown segment filter \"{property.Name}\". Use roles, professions, subscriptionStatus or plans.");
                }
            }

            return new NotificationCampaignSegment(
                roles.Distinct().ToList(),
                professions.Distinct().ToList(),
                statuses.Distinct().ToList(),
                plans.Distinct().ToList());
        }
    }

    internal static ApiException Invalid(string message)
        => ApiException.Validation(
            "campaign_segment_invalid",
            message,
            [new ApiFieldError("segmentJson", "invalid", message)]);

    private static List<string> ReadValues(JsonProperty property)
    {
        var elements = new List<JsonElement>();
        if (property.Value.ValueKind == JsonValueKind.Array)
        {
            elements.AddRange(property.Value.EnumerateArray());
        }
        else
        {
            elements.Add(property.Value);
        }

        var values = new List<string>();
        foreach (var element in elements)
        {
            var value = element.ValueKind == JsonValueKind.String ? element.GetString()?.Trim() : null;
            if (string.IsNullOrEmpty(value))
            {
                throw Invalid($"Segment filter \"{property.Name}\" must be a text or a list of texts.");
            }

            values.Add(value);
        }

        // An empty list could mean nobody or everybody, so it is refused rather than guessed.
        if (values.Count == 0)
        {
            throw Invalid($"Segment filter \"{property.Name}\" is empty. Remove it, or give at least one value.");
        }

        return values;
    }

    private static string ParseRole(string value)
    {
        var role = value.ToLowerInvariant();
        if (!KnownRoles.Contains(role))
        {
            throw Invalid($"Unknown role \"{value}\". Use learner, expert, admin or sponsor.");
        }

        return role;
    }

    private static SubscriptionStatus ParseStatus(string value)
    {
        var normalized = value.Replace("_", string.Empty).Replace("-", string.Empty);
        var name = Enum.GetNames<SubscriptionStatus>().FirstOrDefault(candidate =>
            candidate != nameof(SubscriptionStatus.Draft)
            && string.Equals(candidate, normalized, StringComparison.OrdinalIgnoreCase));
        if (name is null)
        {
            throw Invalid($"Unknown subscription status \"{value}\". Use trial, pending, active, past_due, suspended, cancelled, expired, paused, freeze_requested or frozen.");
        }

        return Enum.Parse<SubscriptionStatus>(name);
    }
}
