/**
 * Candidate-local time (owner handover 2 Nov 2026, section 04).
 *
 * Candidates see every session, reminder, exam date and quiet-hours window in THEIR IANA time zone. Admin scheduling stays
 * Europe/London (`lib/domain/datetime.ts`). All stored instants are UTC; these helpers only change how an instant is shown
 * or how a London wall-clock entry (admin coupon schedule, instructor session) is turned back into an instant.
 *
 * Pure functions with no React or network dependency, so any screen (or a native webview) can use them.
 */

export const LONDON_TIME_ZONE = 'Europe/London';
const DISPLAY_LOCALE = 'en-GB';

export type LocalTimeInput = string | number | Date | null | undefined;

function toValidDate(value: LocalTimeInput): Date | null {
  if (value == null || value === '') return null;
  const date = value instanceof Date ? value : new Date(value);
  return Number.isNaN(date.getTime()) ? null : date;
}

/** True when the runtime knows the IANA zone id (for example Africa/Cairo). */
export function isValidTimeZone(timeZone: string | null | undefined): boolean {
  if (!timeZone || !timeZone.trim()) return false;
  try {
    new Intl.DateTimeFormat(DISPLAY_LOCALE, { timeZone: timeZone.trim() });
    return true;
  } catch {
    return false;
  }
}

/** The device's IANA zone, or `UTC` when the runtime will not say. Never trusts an IP address. */
export function resolveDeviceTimeZone(): string {
  try {
    const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
    return isValidTimeZone(zone) ? zone : 'UTC';
  } catch {
    return 'UTC';
  }
}

/**
 * The zone to display in: a valid saved/manual zone wins, otherwise the device zone. `mode` follows the Settings choice:
 * `auto` always follows the device (so it follows the candidate when they travel), `manual` always uses the saved zone.
 */
export function resolveDisplayTimeZone(
  saved: string | null | undefined,
  mode: 'auto' | 'manual' = 'manual',
): string {
  if (mode === 'auto') return resolveDeviceTimeZone();
  return isValidTimeZone(saved) ? saved!.trim() : resolveDeviceTimeZone();
}

const FALLBACK_ZONES = [
  'UTC',
  'Europe/London',
  'Europe/Dublin',
  'Europe/Paris',
  'Europe/Berlin',
  'Europe/Istanbul',
  'Africa/Cairo',
  'Africa/Lagos',
  'Africa/Johannesburg',
  'Asia/Riyadh',
  'Asia/Dubai',
  'Asia/Karachi',
  'Asia/Kolkata',
  'Asia/Dhaka',
  'Asia/Manila',
  'Asia/Singapore',
  'Asia/Hong_Kong',
  'Asia/Tokyo',
  'Australia/Perth',
  'Australia/Sydney',
  'Pacific/Auckland',
  'America/New_York',
  'America/Chicago',
  'America/Denver',
  'America/Los_Angeles',
  'America/Toronto',
];

/** Every IANA zone the runtime supports (sorted), or a short fallback list on a runtime without `supportedValuesOf`. */
export function listTimeZones(): string[] {
  try {
    const intl = Intl as unknown as { supportedValuesOf?: (key: string) => string[] };
    const zones = intl.supportedValuesOf?.('timeZone');
    if (zones && zones.length > 0) return Array.from(new Set(['UTC', ...zones])).sort();
  } catch {
    // fall through to the static list
  }
  return [...FALLBACK_ZONES];
}

/** Minutes the zone is ahead of UTC at the given instant (daylight saving aware). */
export function zoneOffsetMinutes(utcMs: number, timeZone: string): number {
  const parts = new Intl.DateTimeFormat('en-US', {
    timeZone,
    hourCycle: 'h23',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
  }).formatToParts(new Date(utcMs));
  const part = (type: string) => Number(parts.find((entry) => entry.type === type)?.value);
  const asUtc = Date.UTC(part('year'), part('month') - 1, part('day'), part('hour'), part('minute'), part('second'));
  return Math.round((asUtc - Math.floor(utcMs / 1000) * 1000) / 60000);
}

/** Short zone label at an instant, for example `GMT`, `BST`, `GMT+2`. */
export function zoneAbbreviation(value: LocalTimeInput, timeZone: string): string {
  const date = toValidDate(value);
  if (!date) return '';
  const part = new Intl.DateTimeFormat(DISPLAY_LOCALE, { timeZone, timeZoneName: 'short' })
    .formatToParts(date)
    .find((entry) => entry.type === 'timeZoneName');
  return part?.value ?? '';
}

export type LocalTimeKind = 'date' | 'dateTime' | 'time' | 'dateTimeZone';

const KIND_OPTIONS: Record<LocalTimeKind, Intl.DateTimeFormatOptions> = {
  date: { day: '2-digit', month: 'short', year: 'numeric' },
  dateTime: { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false },
  time: { hour: '2-digit', minute: '2-digit', hour12: false },
  dateTimeZone: {
    day: '2-digit',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    hour12: false,
    timeZoneName: 'short',
  },
};

/** Format an instant in the given IANA zone (en-GB). A bad zone falls back to the device zone, never to a silent UTC shift. */
export function formatInTimeZone(
  value: LocalTimeInput,
  timeZone: string | null | undefined,
  kind: LocalTimeKind = 'dateTime',
  fallback = 'Not set',
): string {
  const date = toValidDate(value);
  if (!date) return fallback;
  const zone = isValidTimeZone(timeZone) ? timeZone!.trim() : resolveDeviceTimeZone();
  return new Intl.DateTimeFormat(DISPLAY_LOCALE, { ...KIND_OPTIONS[kind], timeZone: zone }).format(date);
}

/** Which of `toLocaleDateString` (date), `toLocaleString` (dateTime) or `toLocaleTimeString` (time) a caller used before. */
export type NativeFormatKind = 'date' | 'dateTime' | 'time';

/**
 * Show an instant in the candidate's zone while keeping the caller's OWN locale and options, so only the zone changes and the
 * wording and layout stay exactly what `new Date(x).toLocaleDateString(locale, options)` (and `toLocaleString` / `toLocaleTimeString`)
 * produced before. Use this to convert an existing per-screen `toLocale*` call; use `formatInTimeZone` for new en-GB displays.
 *
 * An unparseable value returns `fallback` (never "Invalid Date", never throws). A bad zone falls back to the device zone.
 * Do not use it for a calendar date that has no time (an exam date, a study-plan day): those must not shift.
 */
export function formatLocaleInTimeZone(
  value: LocalTimeInput,
  timeZone: string | null | undefined,
  kind: NativeFormatKind = 'dateTime',
  locale?: string | string[],
  options?: Intl.DateTimeFormatOptions,
  fallback = 'Not set',
): string {
  const date = toValidDate(value);
  if (!date) return fallback;
  const zone = isValidTimeZone(timeZone) ? timeZone!.trim() : resolveDeviceTimeZone();
  const withZone: Intl.DateTimeFormatOptions = { ...options, timeZone: zone };
  if (kind === 'date') return date.toLocaleDateString(locale, withZone);
  if (kind === 'time') return date.toLocaleTimeString(locale, withZone);
  return date.toLocaleString(locale, withZone);
}

/**
 * "Originally scheduled" line for an instructor-created session: `19:00 UK time` when the session was set in Europe/London.
 * Shown beside the candidate-local time, for example "21:00 Africa/Cairo (originally 19:00 UK time)".
 */
export function formatOriginalSchedule(value: LocalTimeInput, originalTimeZone: string | null | undefined): string | null {
  const date = toValidDate(value);
  if (!date || !isValidTimeZone(originalTimeZone)) return null;
  const zone = originalTimeZone!.trim();
  const label = zone === LONDON_TIME_ZONE ? 'UK time' : zone;
  return `${formatInTimeZone(date, zone, 'time')} ${label}`;
}

export interface ZonedParts {
  /** `YYYY-MM-DD` */
  date: string;
  /** `HH:mm` (24h) */
  time: string;
  /** `GMT`, `BST`, ... at that instant */
  abbreviation: string;
}

/** The wall-clock date and time an instant shows in a zone. Used to fill a date and a time input. */
export function utcToZonedParts(value: LocalTimeInput, timeZone: string): ZonedParts | null {
  const date = toValidDate(value);
  if (!date) return null;
  const parts = new Intl.DateTimeFormat('en-CA', {
    timeZone,
    hourCycle: 'h23',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
  }).formatToParts(date);
  const part = (type: string) => parts.find((entry) => entry.type === type)?.value ?? '';
  return {
    date: `${part('year')}-${part('month')}-${part('day')}`,
    time: `${part('hour')}:${part('minute')}`,
    abbreviation: zoneAbbreviation(date, timeZone),
  };
}

/**
 * Turn a wall-clock date + time typed in a named zone into the real UTC instant, with that zone's daylight-saving rules.
 * Returns null for an unparseable entry or a time that does not exist (the hour skipped when UK clocks go forward).
 * An ambiguous time (the hour repeated when UK clocks go back) resolves to the first occurrence.
 */
export function zonedLocalToUtc(dateText: string, timeText: string, timeZone: string): Date | null {
  const dateMatch = /^(\d{4})-(\d{2})-(\d{2})$/.exec(dateText.trim());
  const timeMatch = /^(\d{2}):(\d{2})$/.exec(timeText.trim());
  if (!dateMatch || !timeMatch || !isValidTimeZone(timeZone)) return null;
  const [year, month, day] = [Number(dateMatch[1]), Number(dateMatch[2]), Number(dateMatch[3])];
  const [hour, minute] = [Number(timeMatch[1]), Number(timeMatch[2])];
  const naive = Date.UTC(year, month - 1, day, hour, minute, 0);
  const first = zoneOffsetMinutes(naive, timeZone);
  let utcMs = naive - first * 60000;
  const second = zoneOffsetMinutes(utcMs, timeZone);
  if (second !== first) utcMs = naive - second * 60000;
  // Round trip: a wall-clock time that falls in a daylight-saving gap does not come back as the same date and time.
  const back = utcToZonedParts(new Date(utcMs), timeZone);
  if (!back || back.date !== dateText.trim() || back.time !== timeText.trim()) return null;
  return new Date(utcMs);
}

/** Convenience: a wall-clock Europe/London entry (admin schedules) to its UTC instant. */
export function londonLocalToUtc(dateText: string, timeText: string): Date | null {
  return zonedLocalToUtc(dateText, timeText, LONDON_TIME_ZONE);
}

export interface RemainingTime {
  expired: boolean;
  days: number;
  hours: number;
  /** Whole seconds left, never negative. */
  totalSeconds: number;
}

/** Time left until an instant. Pure arithmetic on instants, so it is the same in every zone and across daylight-saving changes. */
export function remainingUntil(until: LocalTimeInput, now: LocalTimeInput = new Date()): RemainingTime | null {
  const end = toValidDate(until);
  const current = toValidDate(now);
  if (!end || !current) return null;
  const totalSeconds = Math.max(0, Math.floor((end.getTime() - current.getTime()) / 1000));
  return {
    expired: end.getTime() <= current.getTime(),
    days: Math.floor(totalSeconds / 86400),
    hours: Math.floor((totalSeconds % 86400) / 3600),
    totalSeconds,
  };
}

/** `360 days 4 hours left` / `Expired`. */
export function describeRemaining(remaining: RemainingTime | null): string {
  if (!remaining) return 'Unknown';
  if (remaining.expired) return 'Expired';
  if (remaining.days >= 1) {
    return `${remaining.days} ${remaining.days === 1 ? 'day' : 'days'} left`;
  }
  return `${remaining.hours} ${remaining.hours === 1 ? 'hour' : 'hours'} left`;
}

/** `UTC+02:00`, `UTC-05:00` or `UTC`: the offset a zone has at an instant (daylight-saving aware). Empty for an unknown zone. */
export function formatUtcOffset(timeZone: string, at: LocalTimeInput = new Date()): string {
  const date = toValidDate(at);
  if (!date || !isValidTimeZone(timeZone)) return '';
  const minutes = zoneOffsetMinutes(date.getTime(), timeZone.trim());
  if (minutes === 0) return 'UTC';
  const absolute = Math.abs(minutes);
  const hours = String(Math.floor(absolute / 60)).padStart(2, '0');
  const rest = String(absolute % 60).padStart(2, '0');
  return `UTC${minutes > 0 ? '+' : '-'}${hours}:${rest}`;
}

/**
 * A readable zone label for a picker or a settings line, for example `Africa/Cairo (UTC+02:00)` or, for the UK in summer,
 * `Europe/London (UTC+01:00, BST)`. A zone whose short name is only an offset shows the offset once.
 */
export function describeTimeZone(timeZone: string, at: LocalTimeInput = new Date()): string {
  if (!isValidTimeZone(timeZone)) return timeZone;
  const offset = formatUtcOffset(timeZone, at);
  const abbreviation = zoneAbbreviation(at, timeZone.trim());
  const named = /^[A-Za-z]{2,5}$/.test(abbreviation) && abbreviation !== 'UTC';
  return `${timeZone.trim().replace(/_/g, ' ')} (${offset}${named ? `, ${abbreviation}` : ''})`;
}
