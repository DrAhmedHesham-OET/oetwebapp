import type {
  FreePracticeAudienceMode,
  FreePracticeCampaignState,
  FreePracticeCohort,
  FreePracticePeriod,
  FreePracticePeriodChoice,
} from '@/lib/api/admin-free-practice';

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
  return parsed ? localFormat.format(parsed) : 'No date';
}

export function formatUtc(value: string | null | undefined): string {
  const parsed = parse(value);
  return parsed ? `${utcFormat.format(parsed)} UTC` : 'No date';
}

/** Local time with its zone label, and the UTC instant the server stores. */
export function formatBoth(value: string | null | undefined): string {
  const parsed = parse(value);
  return parsed ? `${localFormat.format(parsed)} (${utcFormat.format(parsed)} UTC)` : 'No date';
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
      return 'Not set';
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

/** The window lengths an administrator may pick (5 Dec 2026 brief). The window is rolling: it starts at each learner's own first use. */
export const PERIOD_CHOICES: Array<{ value: FreePracticePeriodChoice; label: string; help: string }> = [
  {
    value: 'day',
    label: 'Per day',
    help: "From the learner's own first use; the next window opens one day later (Tuesday 09:00 to Wednesday 09:00).",
  },
  {
    value: 'week',
    label: 'Per week',
    help: "From the learner's own first use; the next window opens one week later (Tuesday to the following Tuesday).",
  },
  {
    value: 'month',
    label: 'Per month',
    help: "From the learner's own first use; the next window opens one month later (12 Oct to 12 Nov; 31 Jan to the last day of February).",
  },
];

/** "day", "week", "month", or a legacy fixed length ("36 h"): how a policy's window reads in a list or a sentence. */
export function periodLabel(period: FreePracticePeriod | null | undefined, windowHours?: number | null): string {
  switch (period) {
    case 'day':
    case 'week':
    case 'month':
      return period;
    default:
      if (windowHours === 24) return 'day';
      if (windowHours === 168) return 'week';
      return windowHours ? `${windowHours} h` : 'period';
  }
}

/** The period to pre-select when editing a policy: its own, or the nearest choice for a legacy fixed length. */
export function periodChoiceOf(period: FreePracticePeriod | null | undefined, windowHours?: number | null): FreePracticePeriodChoice {
  if (period === 'day' || period === 'week' || period === 'month') return period;
  if (windowHours === 168) return 'week';
  if (windowHours && windowHours >= 672) return 'month';
  return 'day';
}

export function cohortLabel(cohort: FreePracticeCohort | string | null | undefined): string {
  switch (cohort) {
    case 'NEW':
      return 'New registrations';
    case 'EXISTING':
      return 'Existing learners';
    case 'BOTH':
      return 'Everyone (campaign default)';
    default:
      return 'Not set';
  }
}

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

/** A UTC instant as the `datetime-local` value of the administrator's own clock (blank when there is none). */
export function isoToLocalInput(value: string | null | undefined): string {
  const parsed = parse(value);
  if (!parsed) return '';
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${parsed.getFullYear()}-${pad(parsed.getMonth() + 1)}-${pad(parsed.getDate())}T${pad(parsed.getHours())}:${pad(parsed.getMinutes())}`;
}

/** Saves a base64 file (an export returned as JSON) with the administrator's own session. */
export function downloadBase64File(fileName: string, mime: string, base64: string): void {
  const bytes = Uint8Array.from(atob(base64), (char) => char.charCodeAt(0));
  const url = URL.createObjectURL(new Blob([bytes], { type: mime }));
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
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
