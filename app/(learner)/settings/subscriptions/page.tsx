'use client';

import { SubscriptionsSettingsView } from '@/components/settings/subscriptions-settings-view';

/**
 * Settings > My Subscriptions & Packages (owner handover 2 Nov 2026). A static segment, so it takes precedence over the
 * generic `settings/[section]` page. It also holds the one-time freeze and Resume My Subscriptions.
 */
export default function SubscriptionsSettingsPage() {
  return <SubscriptionsSettingsView />;
}
