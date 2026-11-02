using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services;

/// <summary>
/// Candidate notification groups (NotificationGroups): the group state shown in Settings is DERIVED from the stored per-event
/// choices on every read, and a group switch is a fan-out to those same per-event choices. Nothing new is stored, so event-level
/// routing, admin policy and every earlier opt-out or opt-in keep working exactly as before.
/// </summary>
public sealed partial class NotificationService
{
    private static IReadOnlyList<NotificationGroupPreferencePayload> BuildGroupPayloads(NotificationPreference preference)
    {
        var overrides = ReadStoredEventPreferences(preference.EventOverridesJson);
        var groups = new List<NotificationGroupPreferencePayload>();

        foreach (var info in NotificationGroups.All)
        {
            var members = NotificationGroups.Members(info.Group);
            var editable = members.Where(key => !NotificationCatalog.IsPolicyProtected(key)).ToArray();
            var stateMembers = editable.Where(key => !NotificationGroups.IsGroupStateNeutral(key)).ToArray();
            if (stateMembers.Length == 0)
            {
                stateMembers = editable;
            }

            // A locked group is always delivered in the notification centre and by email, whatever was chosen before.
            var inApp = info.Locked
                ? new NotificationGroupChannelPayload(true, false)
                : DeriveGroupChannel(stateMembers, overrides, preference.GlobalInAppEnabled, NotificationChannel.InApp);
            var email = info.Locked
                ? new NotificationGroupChannelPayload(true, false)
                : DeriveGroupChannel(stateMembers, overrides, preference.GlobalEmailEnabled, NotificationChannel.Email);
            var push = info.Locked
                ? new NotificationGroupChannelPayload(false, false)
                : DeriveGroupChannel(stateMembers, overrides, preference.GlobalPushEnabled, NotificationChannel.Push);

            groups.Add(new NotificationGroupPreferencePayload(
                info.Key,
                info.Label,
                info.Description,
                info.Example,
                info.Locked,
                info.LockedNote,
                info.DefaultEnabled,
                members.Count,
                members.Count - editable.Length,
                inApp,
                email,
                push));
        }

        return groups;
    }

    /// <summary>
    /// On when ANY event in the group delivers on the channel. Customised when the candidate stored an individual choice that
    /// disagrees with that group state (for example an old opt-out of one event inside a group that is otherwise on).
    /// </summary>
    private static NotificationGroupChannelPayload DeriveGroupChannel(
        IReadOnlyList<NotificationEventKey> members,
        IReadOnlyDictionary<string, StoredNotificationEventPreference> overrides,
        bool globalEnabled,
        NotificationChannel channel)
    {
        var enabled = false;
        foreach (var key in members)
        {
            if (IsMemberDelivering(key, overrides, globalEnabled, channel))
            {
                enabled = true;
                break;
            }
        }

        var customised = false;
        foreach (var key in members)
        {
            if (overrides.TryGetValue(NotificationCatalog.GetKey(key), out var stored)
                && ReadStoredChannel(stored, channel) is { } storedValue
                && storedValue != enabled)
            {
                customised = true;
                break;
            }
        }

        return new NotificationGroupChannelPayload(enabled, customised);
    }

    private static bool IsMemberDelivering(
        NotificationEventKey key,
        IReadOnlyDictionary<string, StoredNotificationEventPreference> overrides,
        bool globalEnabled,
        NotificationChannel channel)
    {
        var entry = NotificationCatalog.Get(key);
        var defaultEnabled = channel switch
        {
            NotificationChannel.InApp => entry.DefaultChannels.InAppEnabled,
            NotificationChannel.Email => entry.DefaultChannels.EmailEnabled,
            _ => entry.DefaultChannels.PushEnabled
        };

        var delivering = ResolveStoredChannelPreference(overrides, NotificationCatalog.GetKey(key), globalEnabled, defaultEnabled, channel);

        // An event whose stored e-mail mode is "off" sends no e-mail even when its e-mail flag is on.
        if (delivering
            && channel == NotificationChannel.Email
            && overrides.TryGetValue(NotificationCatalog.GetKey(key), out var stored)
            && string.Equals(stored.EmailMode, "off", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return delivering;
    }

    private static bool? ReadStoredChannel(StoredNotificationEventPreference stored, NotificationChannel channel)
        => channel switch
        {
            NotificationChannel.InApp => stored.InAppEnabled,
            NotificationChannel.Email => stored.EmailEnabled,
            _ => stored.PushEnabled
        };

    /// <summary>
    /// Fans a group switch out to the stored per-event choices of every event in the group that is not policy-protected.
    /// Protected events (booking confirmations, receipts, security) are skipped: they are always delivered. A locked group
    /// (Essential) cannot be changed at all.
    /// </summary>
    private static void ApplyGroupPreferences(
        Dictionary<string, StoredNotificationEventPreference> overrides,
        IReadOnlyDictionary<string, NotificationGroupChannelPatch> patches)
    {
        foreach (var (groupKey, patch) in patches)
        {
            if (patch is null)
            {
                continue; // a JSON null for a group changes nothing
            }

            if (!NotificationGroups.TryParseKey(groupKey, out var group))
            {
                throw ApiException.Validation(
                    "invalid_notification_group",
                    $"Unsupported notification group '{groupKey}'.",
                    [new ApiFieldError("groupPreferences", "invalid_group", "Use essential, results, classes, motivation or offers.")]);
            }

            if (NotificationGroups.Info(group).Locked)
            {
                throw ApiException.Validation(
                    "locked_notification_group",
                    "Essential account and security notifications are always delivered and cannot be changed.",
                    [new ApiFieldError("groupPreferences", "locked_group", "Choose one of the optional groups instead.")]);
            }

            foreach (var key in NotificationGroups.Members(group))
            {
                if (NotificationCatalog.IsPolicyProtected(key))
                {
                    continue;
                }

                var eventKey = NotificationCatalog.GetKey(key);
                overrides.TryGetValue(eventKey, out var current);

                // Switching e-mail back on also lifts an old "off" mode, otherwise the switch would look on but send nothing.
                var emailMode = patch.EmailEnabled == true && string.Equals(current?.EmailMode, "off", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : current?.EmailMode;

                var updated = new StoredNotificationEventPreference(
                    patch.InAppEnabled ?? current?.InAppEnabled,
                    patch.EmailEnabled ?? current?.EmailEnabled,
                    patch.PushEnabled ?? current?.PushEnabled,
                    emailMode);

                if (updated.InAppEnabled is null
                    && updated.EmailEnabled is null
                    && updated.PushEnabled is null
                    && updated.EmailMode is null)
                {
                    overrides.Remove(eventKey);
                }
                else
                {
                    overrides[eventKey] = updated;
                }
            }
        }
    }
}
