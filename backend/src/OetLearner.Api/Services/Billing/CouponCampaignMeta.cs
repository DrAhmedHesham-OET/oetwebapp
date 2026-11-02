using System.Text.Json;
using System.Text.Json.Nodes;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// The tracking fields of a discount-code campaign that are not pricing terms: its purpose and its owner. They live under one key of the
/// campaign's existing <c>VariantMetadataJson</c> bag, beside whatever other settings that bag holds, so they need no new column and are
/// never part of an immutable pricing version.
/// </summary>
public static class CouponCampaignMeta
{
    private const string Key = "campaign";

    public static (string? Purpose, string? OwnerName) Read(string? variantMetadataJson)
    {
        if (string.IsNullOrWhiteSpace(variantMetadataJson)) return (null, null);
        try
        {
            if (JsonNode.Parse(variantMetadataJson) is JsonObject root && root[Key] is JsonObject campaign)
            {
                return (ReadText(campaign, "purpose"), ReadText(campaign, "owner"));
            }
        }
        catch (JsonException)
        {
            // An unreadable bag simply has no campaign notes.
        }

        return (null, null);
    }

    /// <summary>The bag with the campaign notes set (or removed when both are blank); every other key is kept untouched.</summary>
    public static string Write(string? existingVariantMetadataJson, string? purpose, string? ownerName)
    {
        JsonObject root;
        try
        {
            root = string.IsNullOrWhiteSpace(existingVariantMetadataJson)
                ? new JsonObject()
                : JsonNode.Parse(existingVariantMetadataJson) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            root = new JsonObject();
        }

        if (string.IsNullOrWhiteSpace(purpose) && string.IsNullOrWhiteSpace(ownerName))
        {
            root.Remove(Key);
        }
        else
        {
            root[Key] = new JsonObject
            {
                ["purpose"] = string.IsNullOrWhiteSpace(purpose) ? null : purpose.Trim(),
                ["owner"] = string.IsNullOrWhiteSpace(ownerName) ? null : ownerName.Trim(),
            };
        }

        return root.ToJsonString();
    }

    private static string? ReadText(JsonObject campaign, string name)
    {
        if (campaign[name] is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        return null;
    }
}
