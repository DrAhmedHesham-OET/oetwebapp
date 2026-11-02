'use client';

import { TimeZoneSettingsView } from '@/components/settings/time-zone-settings-view';

/**
 * Settings > Time Zone & Quiet Hours. A static segment, so it takes precedence over the generic `settings/[section]` page.
 */
export default function TimeZoneSettingsPage() {
  return <TimeZoneSettingsView />;
}
