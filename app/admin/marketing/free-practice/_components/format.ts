import type { FreePracticeAudienceMode, FreePracticeCampaignState } from '@/lib/api/admin-free-practice';

// Display helpers for the Free practice campaign manager. The server stores and decides everything in UTC; the administrator sees
// local time with its zone label (Addendum A3 of the 11 Nov 2026 brief), and UTC beside it where the exact instant matters.

// timeStyle 'long' already carries the zone label; timeZoneName cannot be combined with dateStyle/timeStyle (it throws).
const localFormat = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'long' });
const utcFormat = new Intl.DateTimeFormat('en-GB', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'UTC' });

export const SKILL_LABELS: Record<string, string> = {
  listening: 'Listening',
  reading: 'Reading',
  writing: 'Writing',
  speaking: 'Speaking',
};

function parse(value: string | null | undefined): Date | null {
  if (!value) return null;
  const parsed = new Date(value);
  return Number.isNaN(parsed.getTime()) ? null : parsed;
}

/** The administrator's own time zone, with its label ("5 Nov 2026, 14:30 GMT"). */
export function formatLocal(value: string | null | undefined): string {
  const parsed = parse(value);
  return parsed ? localFormat.format(parsed) : '-';
}

export function formatUtc(value: string | null | undefined): string {
  const parsed = parse(value);
  return parsed ? `${utcFormat.format(parsed)} UTC` : '-';
}

/** Local time with its zone label, and the UTC instant the server stores. */
export function formatBoth(value: string | null | undefined): string {
  const parsed = parse(value);
  return parsed ? `${localFormat.format(parsed)} (${utcFormat.format(parsed)} UTC)` : '-';
}

export function audienceLabel(mode: FreePracticeAudienceMode | null | undefined): string {
  switch (mode) {
    case 'NEW_ONLY':
    case 'LATER_NEW_ONLY':
      return 'New registrations only';
    case 'EXISTING_ONLY':
      return 'Existing learners only';
    case 'BOTH':
      return 'Both: existing + new';
    case 'FIRST_ALL':
      return 'Both: existing + new (first activation)';
    default:
      return '-';
  }
}

export const AUDIENCE_CHOICES: Array<{ value: 'NEW_ONLY' | 'EXISTING_ONLY' | 'BOTH'; label: string; help: string }> = [
  {
    value: 'NEW_ONLY',
    label: 'New registrations only',
    help: 'Learner accounts created at or after the activation time. Earlier accounts do not qualify, even if they never used a previous offer. Anonymous visitors qualify after they sign up.',
  },
  {
    value: 'EXISTING_ONLY',
    label: 'Existing learners only',
    help: 'Learner accounts already registered before the activation time. The cohort is fixed at launch: accounts created later never join this campaign.',
  },
  {
    value: 'BOTH',
    label: 'Both: existing + new',
    help: 'Every existing learner account at launch, plus every learner who registers while the campaign is active. Staff and anonymous visitors are never granted free practice.',
  },
];

export function stateVariant(state: FreePracticeCampaignState): 'success' | 'warning' | 'info' | 'muted' | 'outline' {
  switch (state) {
    case 'active':
      return 'success';
    case 'paused':
      return 'warning';
    case 'scheduled':
      return 'info';
    case 'ended':
      return 'outline';
    default:
      return 'muted';
  }
}

export function stateLabel(state: FreePracticeCampaignState): string {
  return state.charAt(0).toUpperCase() + state.slice(1);
}

/** A `datetime-local` value (the administrator's own clock) as the UTC instant the server stores, or null when blank. */
export function localInputToIso(value: string): string | null {
  if (!value) return null;
  const parsed = new Date(value);
  return Number.isNaN(parsed.getTime()) ? null : parsed.toISOString();
}

export function errorMessage(err: unknown, fallback: string): string {
  return err instanceof Error && err.message ? err.message : fallback;
}

/** Saves a text file with the administrator's own session (the export is returned as JSON, so no extra download route is needed). */
export function downloadTextFile(fileName: string, text: string, mime = 'text/csv;charset=utf-8'): void {
  const url = URL.createObjectURL(new Blob([text], { type: mime }));
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
}
