'use client';

// Listening V2 — audio transport bar. Renders play/pause control,
// scrub-or-progress, save-state indicator, and the optional whole-attempt
// policy-defined countdown chip. Visual-only; the parent owns the timer & save
// state. Extracted from the monolithic player so the chrome can be
// Storybook'd in isolation.
//
// In-flow (NOT sticky) so it never floats over the question/notes content as
// an overlay on scroll (owner directive 2026-07-05).

import { Clock, Loader2, Pause, Play, Save, Send, WifiOff } from 'lucide-react';
import { formatReviewSeconds } from '@/lib/listening-sections';

export interface ListeningAudioTransportProps {
  isPlaying: boolean;
  progressSeconds: number;
  durationSeconds: number;
  /** When false (exam/home), the scrub slider is hidden. */
  canScrub: boolean;
  /** When false, audio is non-pausable: the control is disabled while playing
   *  so it visibly reflects that playback can't be stopped. */
  canPause: boolean;
  /** Disables the play/pause button while the FSM is in preview phase. */
  isPreviewPhase: boolean;
  /** Audio failed during the scored attempt; playback and seeking are halted. */
  isHalted: boolean;
  audioState: 'idle' | 'buffering' | 'ready' | 'error';
  saveState: 'idle' | 'saving' | 'saved' | 'offline-saved' | 'conflict' | 'error';
  answeredCount: number;
  totalQuestions: number;
  /** Optional whole-attempt countdown (seconds). `null` hides the chip. */
  attemptSecondsRemaining: number | null;
  /** Owner-configured warning thresholds, in seconds, descending. */
  warningThresholdsSeconds?: number[];
  onTogglePlayPause: () => void;
  onScrub: (event: React.ChangeEvent<HTMLInputElement>) => void;
  onSubmit?: () => void;
  submitDisabled?: boolean;
}

function formatTime(seconds: number) {
  if (!seconds || Number.isNaN(seconds)) return '00:00';
  const minutes = Math.floor(seconds / 60);
  const secs = Math.floor(seconds % 60);
  return `${minutes.toString().padStart(2, '0')}:${secs.toString().padStart(2, '0')}`;
}

export function ListeningAudioTransport(props: ListeningAudioTransportProps) {
  const {
    isPlaying,
    progressSeconds,
    durationSeconds,
    canScrub,
    canPause,
    isPreviewPhase,
    isHalted,
    audioState,
    saveState,
    answeredCount,
    totalQuestions,
    attemptSecondsRemaining,
    warningThresholdsSeconds,
    onTogglePlayPause,
    onScrub,
    onSubmit,
    submitDisabled,
  } = props;

  const widthPercent =
    durationSeconds > 0 ? (progressSeconds / durationSeconds) * 100 : 0;

  // Non-pausable audio: once playing, the control is locked so the learner
  // cannot stop it. It stays interactive before playback (to press Play) and
  // is also disabled during the pre-audio reading window.
  const controlDisabled = isHalted || isPreviewPhase || (!canPause && isPlaying);
  const thresholds = (warningThresholdsSeconds === undefined ? [120, 30] : warningThresholdsSeconds)
    .filter((value) => Number.isFinite(value) && value > 0)
    .sort((a, b) => b - a);
  const warningThreshold = thresholds[0] ?? -1;
  const dangerThreshold = thresholds[thresholds.length - 1] ?? -1;

  return (
    <div
      data-testid="listening-audio-transport"
      className="flex flex-wrap items-center gap-3 sm:gap-4 rounded-2xl bg-navy dark:bg-surface p-3.5 sm:p-5 text-white shadow-xl shadow-navy/10 sm:flex-nowrap"
    >
      <button
        type="button"
        onClick={onTogglePlayPause}
        disabled={controlDisabled}
        aria-label={isHalted
          ? 'Audio halted for administrator review'
          : isPlaying
            ? (canPause ? 'Pause audio' : 'Audio cannot be paused')
            : 'Play audio'}
        className={`flex h-11 w-11 sm:h-12 sm:w-12 shrink-0 items-center justify-center rounded-full transition-colors ${
          controlDisabled
            ? 'cursor-not-allowed bg-white/10 text-white/30'
            : 'bg-surface text-navy hover:bg-background-light active:scale-95'
        }`}
      >
        {isPlaying ? <Pause className="h-5 w-5 sm:h-6 sm:w-6" /> : <Play className="ml-0.5 sm:ml-1 h-5 w-5 sm:h-6 sm:w-6" />}
      </button>

      <div className="flex min-w-[120px] flex-1 flex-col gap-1.5 order-2 sm:order-none w-full sm:w-auto">
        <div className="flex justify-between font-mono text-xs font-bold text-white/70">
          <span>{formatTime(progressSeconds)}</span>
          <span>{formatTime(durationSeconds)}</span>
        </div>
        <div className="relative h-2.5 w-full overflow-hidden rounded-full bg-white/20">
          <div
            className="absolute left-0 top-0 h-full w-full origin-left bg-info transition-transform duration-100 ease-linear"
            style={{ transform: `scaleX(${Math.max(0, Math.min(100, widthPercent)) / 100})` }}
          />
          {canScrub && !isHalted ? (
            <input
              type="range"
              min="0"
              max={durationSeconds || 100}
              value={progressSeconds}
              onChange={onScrub}
              className="absolute left-0 top-0 h-full w-full cursor-pointer opacity-0"
              aria-label="Scrub audio"
            />
          ) : null}
        </div>
      </div>

      <div className="hidden items-center gap-2 text-xs font-bold text-white/60 md:flex">
        {audioState === 'buffering' ? (
          <Loader2 className="h-4 w-4 animate-spin" />
        ) : audioState === 'error' ? (
          <WifiOff className="h-4 w-4" />
        ) : (
          <Save className="h-4 w-4" />
        )}
        {saveState === 'saving'
          ? 'Saving'
          : saveState === 'offline-saved'
            ? 'Saved offline'
            : saveState === 'conflict'
              ? 'Sync conflict'
              : saveState === 'error'
                ? 'Save issue'
                : `${answeredCount}/${totalQuestions} saved`}
      </div>

      <div className="flex items-center gap-2 shrink-0 ml-auto sm:ml-0">
        {attemptSecondsRemaining !== null ? (
          <div
            data-testid="listening-attempt-timer"
            className={`flex shrink-0 items-center gap-1.5 rounded-xl px-2.5 py-1.5 sm:px-3 sm:py-2 font-mono text-xs sm:text-sm font-black ${
              attemptSecondsRemaining === 0
                ? 'bg-danger/20 text-danger-strong'
                : attemptSecondsRemaining <= dangerThreshold
                  ? 'bg-danger/20 text-danger-strong'
                  : attemptSecondsRemaining <= warningThreshold
                    ? 'bg-warning/20 text-warning-strong'
                    : 'bg-white/10 text-white'
            }`}
            aria-label={`Attempt time remaining ${formatReviewSeconds(attemptSecondsRemaining)}`}
          >
            <Clock className="h-3.5 w-3.5 sm:h-4 sm:w-4" />
            {attemptSecondsRemaining === 0 ? 'Time up' : formatReviewSeconds(attemptSecondsRemaining)}
          </div>
        ) : null}
        {onSubmit ? (
          <button
            type="button"
            onClick={onSubmit}
            disabled={submitDisabled}
            data-testid="listening-submit-exam"
            className={`inline-flex min-h-11 shrink-0 items-center gap-1.5 rounded-xl px-3 py-2 sm:min-h-0 sm:px-3 sm:py-2 text-xs sm:text-sm font-black transition-colors ${
              submitDisabled
                ? 'cursor-not-allowed bg-white/10 text-white/30'
                : 'bg-white text-navy hover:bg-background-light active:scale-95'
            }`}
          >
            <Send className="h-3.5 w-3.5 sm:h-4 sm:w-4" />
            Submit
          </button>
        ) : null}
      </div>
    </div>
  );
}
