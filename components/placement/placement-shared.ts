import type { PlacementModule, PlacementSubmitStatus } from '@/lib/api/placement';

// ── Parts ────────────────────────────────────────────────────────────

export type PartKey = PlacementModule | 'SPK' | 'WRT';

export interface PartInfo {
  key: PartKey;
  name: string;
  measures: string;
  count: string;
  time: string;
}

export const PARTS: PartInfo[] = [
  { key: 'LS', name: 'Language Systems', measures: 'Grammar and vocabulary', count: 'Approx. 12–18 items', time: '8–12 min' },
  { key: 'RD', name: 'Reading', measures: 'Notices, messages and longer texts', count: 'Approx. 12–18 items', time: '10–15 min' },
  { key: 'LSN', name: 'Listening', measures: 'Conversations, announcements and talks', count: 'Approx. 12–18 items', time: '10–15 min' },
  { key: 'SPK', name: 'Speaking', measures: 'Recorded spoken responses', count: '8 recorded responses', time: '10–15 min' },
  { key: 'WRT', name: 'Writing', measures: 'Short and extended written tasks', count: '3 tasks', time: '20–30 min' },
];

export function partIndex(key: PartKey): number {
  return PARTS.findIndex((part) => part.key === key);
}

/** The Writing part is exactly three tasks. */
export const WRITING_TASK_COUNT = 3;

/** Recording attempts per Speaking task when the server does not say. */
export const DEFAULT_SPEAKING_MAX_ATTEMPTS = 2;

export const PRIMARY_BUTTON =
  'inline-flex min-h-11 w-full items-center justify-center gap-2 rounded-xl bg-primary px-5 py-2.5 text-sm font-semibold text-white transition hover:opacity-90 disabled:opacity-60 sm:w-auto';
export const SECONDARY_BUTTON =
  'inline-flex min-h-11 w-full items-center justify-center gap-2 rounded-xl border border-border bg-surface px-5 py-2.5 text-sm font-semibold text-navy transition hover:border-primary/60 disabled:opacity-60 sm:w-auto';

// ── Copy ─────────────────────────────────────────────────────────────

/** Shown on every transition where the candidate may stop and come back. */
export const SAVE_AND_EXIT_NOTE = 'Your progress is saved. Come back any time from your dashboard.';

/** The learner dashboard, where Save & exit lands and the Continue card lives. */
export const PLACEMENT_EXIT_HREF = '/';

/** Banner after a Speaking / Writing response is accepted. 'assessing' is the
 *  normal state and never reads as a problem; human review is mentioned only
 *  when the server says the response was queued for it. */
export function submissionNotice(status: PlacementSubmitStatus): string {
  switch (status) {
    case 'rated':
      return 'Response saved.';
    case 'pending_review':
      return 'Response saved. It is queued for human review.';
    case 'unusable_queued_for_review':
      return 'Response saved. It could not be assessed automatically, so it is queued for human review.';
    default:
      return 'Response saved. It is being assessed.';
  }
}

// ── Result formatting ────────────────────────────────────────────────

export const PRIMARY_SKILLS = ['RD', 'LSN', 'SPK', 'WRT'] as const;

export const SKILL_LABELS: Record<string, string> = {
  RD: 'Reading',
  LSN: 'Listening',
  SPK: 'Speaking',
  WRT: 'Writing',
};

/** Confidence is Low or Moderate only; anything else reads as Low. */
export function confidenceLabel(value: string | null | undefined): string {
  return String(value ?? '').toLowerCase() === 'moderate' ? 'Moderate' : 'Low';
}

export function bandText(band: string | null | undefined, range: readonly [string, string] | null | undefined): string | null {
  if (range && range[0] && range[1] && range[0] !== range[1]) return `${range[0]}–${range[1]}`;
  return band ?? null;
}

/** Headline sentence for a report or a history row; null when there is none. */
export function headlineText(kind: string | null | undefined, band: string | null | undefined, rangeLabel: string | null | undefined): string | null {
  if (kind === 'indicative_overall' && band) return `Indicative overall profile: ${band}`;
  if (kind === 'uneven' && rangeLabel) return `Uneven profile: ${rangeLabel}`;
  return null;
}

// ── Microphone level meter ───────────────────────────────────────────

export interface LevelMeter {
  /** Loudest level seen so far, 0..1. */
  peak: () => number;
  stop: () => void;
}

type AudioContextWindow = { AudioContext?: typeof AudioContext; webkitAudioContext?: typeof AudioContext };

/** The AudioContext constructor, including Safari's prefixed one. */
export function getAudioContextConstructor(): typeof AudioContext | null {
  if (typeof window === 'undefined') return null;
  const audioWindow = window as unknown as AudioContextWindow;
  return audioWindow.AudioContext ?? audioWindow.webkitAudioContext ?? null;
}

/**
 * Live input level (0..1) for a microphone stream, reported on every frame
 * until stopped. Shared by the readiness check and the Speaking microphone
 * check. It never stops the stream's tracks: the caller owns the stream.
 */
export function startLevelMeter(stream: MediaStream, onLevel: (level: number) => void): LevelMeter {
  const Ctx = getAudioContextConstructor();
  let peak = 0;
  let stopped = false;
  let frame = 0;
  let context: AudioContext | null = null;
  if (Ctx) {
    try {
      context = new Ctx();
      void context.resume().catch(() => undefined);
      const analyser = context.createAnalyser();
      analyser.fftSize = 512;
      context.createMediaStreamSource(stream).connect(analyser);
      const samples = new Uint8Array(analyser.fftSize);
      const tick = () => {
        if (stopped) return;
        analyser.getByteTimeDomainData(samples);
        let max = 0;
        for (const value of samples) max = Math.max(max, Math.abs(value - 128));
        const current = max / 128;
        peak = Math.max(peak, current);
        onLevel(current);
        frame = requestAnimationFrame(tick);
      };
      frame = requestAnimationFrame(tick);
    } catch {
      context = null;
    }
  }
  return {
    peak: () => peak,
    stop: () => {
      if (stopped) return;
      stopped = true;
      cancelAnimationFrame(frame);
      onLevel(0);
      if (context) void context.close().catch(() => undefined);
    },
  };
}

/** A level above this over the check counts as "we heard you". */
export const MIC_HEARD_PEAK = 0.05;
