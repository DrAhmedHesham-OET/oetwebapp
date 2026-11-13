/** Shared display helpers for the Paper-Based Writing admin surface. A missing value is always '-', never a made-up number. */

export const DASH = '-';

export function fmtCount(n: number | null | undefined): string {
  return n === null || n === undefined || Number.isNaN(n) ? DASH : n.toLocaleString();
}

/** USD: 4 decimals below $1 (small per-call costs stay visible), 2 decimals from $1 up. */
export function fmtUsd(n: number | null | undefined): string {
  if (n === null || n === undefined || Number.isNaN(n)) return DASH;
  return `$${n.toFixed(Math.abs(n) >= 1 ? 2 : 4)}`;
}

/** Seconds as m:ss (processing time). */
export function fmtMss(seconds: number | null | undefined): string {
  if (seconds === null || seconds === undefined || Number.isNaN(seconds)) return DASH;
  const total = Math.max(0, Math.round(seconds));
  return `${Math.floor(total / 60)}:${String(total % 60).padStart(2, '0')}`;
}

/** Queue age: m:ss under an hour, otherwise "Hh MMm". */
export function fmtAge(seconds: number | null | undefined): string {
  if (seconds === null || seconds === undefined || Number.isNaN(seconds)) return DASH;
  const total = Math.max(0, Math.round(seconds));
  if (total < 3600) return fmtMss(total);
  return `${Math.floor(total / 3600)}h ${String(Math.floor((total % 3600) / 60)).padStart(2, '0')}m`;
}

/** A length of time given in minutes, in plain words: "12 min", "3 h 05 min", "2 d 4 h". */
export function fmtMinutes(minutes: number | null | undefined): string {
  if (minutes === null || minutes === undefined || Number.isNaN(minutes)) return DASH;
  const total = Math.max(0, Math.round(minutes));
  if (total < 60) return `${total} min`;
  if (total < 1440) return `${Math.floor(total / 60)} h ${String(total % 60).padStart(2, '0')} min`;
  return `${Math.floor(total / 1440)} d ${Math.floor((total % 1440) / 60)} h`;
}

/** Percent of `part` in `whole`; null (shown as '-') when there is nothing to divide by. */
export function percentOf(part: number, whole: number): number | null {
  return whole > 0 ? (part / whole) * 100 : null;
}

export function fmtPercent(n: number | null | undefined): string {
  return n === null || n === undefined || Number.isNaN(n) ? DASH : `${n.toFixed(1)}%`;
}

export function fmtDateTime(iso: string | null | undefined): string {
  if (!iso) return DASH;
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? DASH : d.toLocaleString();
}

export function errorText(err: unknown): string {
  const e = err as { userMessage?: string; message?: string };
  return e?.userMessage || e?.message || 'Something went wrong.';
}

export const STAGE_LABELS: Record<string, string> = {
  upload: 'Upload',
  preflight: 'Preflight (image check)',
  read1: 'Read 1 (handwriting OCR)',
  read2: 'Read 2 (verification read)',
  verification: 'Verification (confidence gate)',
};

export function stageLabel(stage: string): string {
  const key = stage.toLowerCase().replace(/[^a-z0-9]/g, '');
  const hit = Object.keys(STAGE_LABELS).find((k) => key.startsWith(k));
  return hit ? STAGE_LABELS[hit] : stage;
}
