import { formatInTimeZone, isValidTimeZone, utcToZonedParts, zonedLocalToUtc } from '@/lib/domain/local-time';

export { errorMessage, formatLondon } from '@/components/admin/marketing/email-campaigns/shared';

export const WEBINARS_PATH = '/admin/webinars';

export type Tone = 'default' | 'success' | 'warning' | 'danger' | 'info';

export const PHASE_LABEL: Record<string, { label: string; tone: Tone }> = {
  draft: { label: 'Draft', tone: 'default' },
  upcoming: { label: 'Upcoming', tone: 'info' },
  live: { label: 'Live', tone: 'danger' },
  completed: { label: 'Completed', tone: 'success' },
  cancelled: { label: 'Cancelled', tone: 'warning' },
  archived: { label: 'Archived', tone: 'default' },
};

export const REGISTRATION_STATUS_LABEL: Record<string, { label: string; tone: Tone }> = {
  confirmed: { label: 'Confirmed', tone: 'success' },
  pending_approval: { label: 'Pending approval (Zoom)', tone: 'warning' },
  provisioning: { label: 'Creating Zoom link', tone: 'info' },
  failed: { label: 'Zoom failed', tone: 'danger' },
  cancelled: { label: 'Cancelled', tone: 'default' },
};

export const ATTENDANCE_LABEL: Record<string, { label: string; tone: Tone }> = {
  registered: { label: 'Not synced yet', tone: 'default' },
  attended: { label: 'Attended', tone: 'success' },
  not_attended: { label: 'Not attended', tone: 'default' },
  unverified: { label: 'Unverified', tone: 'warning' },
};

export const EMAIL_LABEL: Record<string, { label: string; tone: Tone }> = {
  sent: { label: 'Sent', tone: 'success' },
  pending: { label: 'Pending', tone: 'info' },
  failed: { label: 'Failed', tone: 'danger' },
  not_applicable: { label: 'Not sent', tone: 'default' },
};

export const MESSAGE_STATUS_LABEL: Record<string, { label: string; tone: Tone }> = {
  queued: { label: 'Queued', tone: 'info' },
  sending: { label: 'Sending', tone: 'info' },
  sent: { label: 'Accepted by provider', tone: 'success' },
  failed: { label: 'Failed', tone: 'danger' },
  unconfirmed: { label: 'Unconfirmed', tone: 'warning' },
  skipped: { label: 'Skipped', tone: 'default' },
};

export const SYNC_LABEL: Record<string, { label: string; tone: Tone }> = {
  not_synced: { label: 'Not synced yet', tone: 'default' },
  complete: { label: 'Complete', tone: 'success' },
  partial: { label: 'Partial (some unverified)', tone: 'warning' },
  unavailable: { label: 'Report unavailable', tone: 'warning' },
  failed: { label: 'Failed', tone: 'danger' },
};

export function labelOf(map: Record<string, { label: string; tone: Tone }>, key: string | null | undefined) {
  return (key && map[key]) || { label: key ?? 'Not set', tone: 'default' as Tone };
}

/** An instant shown in the event's own zone with its abbreviation, e.g. "Sat 6 Dec 2026, 18:00 GMT". */
export function formatInZone(value: string | null | undefined, zone: string): string {
  return formatInTimeZone(value, zone, 'dateTimeZone', 'No date');
}

/** Split an instant into the date and time inputs of the editor, in the event's zone. */
export function toZoneInputs(iso: string | null | undefined, zone: string): { date: string; time: string } {
  // A stored zone the browser does not know must not crash the editor.
  const parts = iso && isValidTimeZone(zone) ? utcToZonedParts(iso, zone) : null;
  return parts ? { date: parts.date, time: parts.time } : { date: '', time: '' };
}

/** Date + time typed in the event's zone to an ISO instant (DST-correct). Null when incomplete or impossible. */
export function fromZoneInputs(date: string, time: string, zone: string): string | null {
  if (!date || !time) return null;
  return zonedLocalToUtc(date, time, zone)?.toISOString() ?? null;
}

export function formatDuration(seconds: number | null | undefined): string {
  if (seconds === null || seconds === undefined) return 'Not recorded';
  const minutes = Math.round(seconds / 60);
  if (minutes < 60) return `${minutes} min`;
  return `${Math.floor(minutes / 60)} h ${minutes % 60} min`;
}

export function percent(value: number | null | undefined): string {
  return value === null || value === undefined ? 'n/a' : `${value}%`;
}
