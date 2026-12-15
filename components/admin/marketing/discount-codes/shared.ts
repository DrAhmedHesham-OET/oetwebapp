import type { BadgeTone } from '@/components/admin/ui/badge';
import type { DiscountMode, DiscountStatus } from '@/lib/api/admin-discount-codes';
import { LONDON_TIME_ZONE, formatInTimeZone, londonLocalToUtc, utcToZonedParts, zoneAbbreviation } from '@/lib/domain/local-time';

/** Plain-language names of the campaign statuses an admin sees. */
export const STATUS_LABEL: Record<DiscountStatus, string> = {
  draft: 'Draft',
  scheduled: 'Scheduled',
  active: 'Active',
  paused: 'Paused',
  expired: 'Ended',
  exhausted: 'Used up',
  archived: 'Archived',
};

export function statusLabel(status: string): string {
  return STATUS_LABEL[status as DiscountStatus] ?? status;
}

export function statusTone(status: string): BadgeTone {
  switch (status) {
    case 'active':
      return 'success';
    case 'scheduled':
      return 'info';
    case 'paused':
      return 'warning';
    case 'draft':
      return 'default';
    default:
      return 'secondary';
  }
}

export const MODE_OPTIONS: ReadonlyArray<{ value: DiscountMode; title: string; help: string }> = [
  { value: 'percentage', title: 'Percentage off', help: 'Takes a percentage off each selected product.' },
  { value: 'fixed', title: 'GBP amount off', help: 'Takes a fixed GBP amount off the selected products (never below GBP 0).' },
  { value: 'final_price', title: 'Set a final price', help: 'Sets a new GBP selling price for each selected product (only ever lowers the price).' },
];

export function formatMoney(amount: number | null | undefined, currency = 'GBP'): string {
  if (amount == null || Number.isNaN(amount)) return 'Not available';
  try {
    return new Intl.NumberFormat('en-GB', { style: 'currency', currency }).format(amount);
  } catch {
    return `${currency} ${amount.toFixed(2)}`;
  }
}

/** UK date and time with GMT or BST, for example `27 Nov 2026, 00:00 GMT`. */
export function formatLondon(value: string | null | undefined): string {
  return formatInTimeZone(value, LONDON_TIME_ZONE, 'dateTimeZone', 'No date');
}

/** What a GBP 100 product costs under the offer: the worked example shown beside the discount fields. */
export function sampleOffer(mode: DiscountMode, value: number, original = 100): { save: number; pay: number } | null {
  if (!Number.isFinite(value) || value < 0) return null;
  let pay = original;
  if (mode === 'percentage') pay = original - Math.round(original * Math.min(value, 100)) / 100;
  else if (mode === 'fixed') pay = Math.max(0, original - value);
  else pay = Math.min(original, value);
  const rounded = Math.round(pay * 100) / 100;
  return { save: Math.round((original - rounded) * 100) / 100, pay: rounded };
}

/** The form keeps the London wall-clock date and time as typed; the instant is worked out only when it is needed. */
export interface LondonEntry {
  date: string;
  time: string;
}

export function entryFromInstant(value: string | null | undefined, fallbackTime: string): LondonEntry {
  const parts = value ? utcToZonedParts(value, LONDON_TIME_ZONE) : null;
  return parts ? { date: parts.date, time: parts.time } : { date: '', time: fallbackTime };
}

/** An end time entered as 23:59 stays valid through the last second of that minute. */
const END_MINUTE_INCLUSIVE_MS = 59_999;

export type InstantResult = { iso: string | null; error?: string };

export function instantFromEntry(entry: LondonEntry, kind: 'start' | 'end'): InstantResult {
  if (!entry.date.trim()) return { iso: null };
  const utc = londonLocalToUtc(entry.date, entry.time.trim() || (kind === 'start' ? '00:00' : '23:59'));
  if (!utc) {
    return { iso: null, error: 'That date and time does not exist in the UK (the clocks go forward that hour). Pick a different time.' };
  }
  const ms = utc.getTime() + (kind === 'end' ? END_MINUTE_INCLUSIVE_MS : 0);
  return { iso: new Date(ms).toISOString() };
}

/** `GMT` or `BST` for the entry, plus the UTC instant it becomes. Null while the entry is empty or invalid. */
export function describeEntry(entry: LondonEntry, kind: 'start' | 'end'): { zone: string; utc: string } | null {
  const result = instantFromEntry(entry, kind);
  if (!result.iso) return null;
  return { zone: zoneAbbreviation(result.iso, LONDON_TIME_ZONE), utc: result.iso };
}
