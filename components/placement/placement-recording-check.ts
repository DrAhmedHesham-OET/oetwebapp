import { getAudioContextConstructor } from './placement-shared';

/**
 * Local check of a finished Speaking take, run on the candidate's own device BEFORE it is uploaded. An empty,
 * far-too-short or silent capture is a technical problem, not a low-proficiency answer: it is never uploaded,
 * never counted as one of the two recordings and never assessed. Anything the browser cannot decode is simply
 * not judged here (the server still checks it), so this check can only ever say "this is clearly unusable".
 */

/** Smaller than this cannot hold audio: a header with nothing after it. Matches the server's default floor. */
export const MIN_RECORDING_BYTES = 1_500;
/** Shorter than this is a stray tap, not an answer. */
export const MIN_RECORDING_SECONDS = 1;
/** A loudest sample below this (full scale is 1) is silence or noise floor, not speech. */
export const SILENT_PEAK = 0.015;

export interface RecordingAnalysis {
  /** False when the browser could not decode the take: nothing is known about its sound. */
  decoded: boolean;
  /** Real length of the decoded audio, in seconds; null when it could not be decoded. */
  durationSec: number | null;
  /** Loudest sample, 0..1; 0 when it could not be decoded. */
  peak: number;
}

export type RecordingProblem = 'empty' | 'too_short' | 'silent';

type OfflineContextConstructor = new (channels: number, length: number, sampleRate: number) => OfflineAudioContext;

function getOfflineContextConstructor(): OfflineContextConstructor | null {
  if (typeof window === 'undefined') return null;
  const audioWindow = window as unknown as {
    OfflineAudioContext?: OfflineContextConstructor;
    webkitOfflineAudioContext?: OfflineContextConstructor;
  };
  return audioWindow.OfflineAudioContext ?? audioWindow.webkitOfflineAudioContext ?? null;
}

/** A decode that has not answered after this long is treated as "could not be decoded": the take is then judged by
 *  its size and the recorder's own clock, so a stuck decoder can never leave the candidate waiting. */
const DECODE_TIMEOUT_MS = 8_000;

/** Decodes the take and measures its real length and loudest sample. Never throws and never waits for ever. */
export function analyseRecording(blob: Blob): Promise<RecordingAnalysis> {
  const undecoded: RecordingAnalysis = { decoded: false, durationSec: null, peak: 0 };
  const timeout = new Promise<RecordingAnalysis>((resolve) => {
    setTimeout(() => resolve(undecoded), DECODE_TIMEOUT_MS);
  });
  return Promise.race([measureRecording(blob, undecoded), timeout]);
}

async function measureRecording(blob: Blob, undecoded: RecordingAnalysis): Promise<RecordingAnalysis> {
  try {
    const buffer = await blob.arrayBuffer();
    const Offline = getOfflineContextConstructor();
    let decoded: AudioBuffer;
    if (Offline) {
      // An offline context decodes without needing a user gesture or a running audio device.
      decoded = await new Offline(1, 1, 44_100).decodeAudioData(buffer);
    } else {
      const Ctx = getAudioContextConstructor();
      if (!Ctx) return undecoded;
      const context = new Ctx();
      try {
        decoded = await context.decodeAudioData(buffer);
      } finally {
        void context.close().catch(() => undefined);
      }
    }
    let peak = 0;
    for (let channel = 0; channel < decoded.numberOfChannels; channel += 1) {
      const samples = decoded.getChannelData(channel);
      for (let index = 0; index < samples.length; index += 1) {
        const value = Math.abs(samples[index]);
        if (value > peak) peak = value;
      }
    }
    return { decoded: true, durationSec: decoded.duration, peak };
  } catch {
    return undecoded;
  }
}

/**
 * The clear technical fault in a take, or null when it may be uploaded. `elapsedSec` is how long the recorder
 * ran on this device's clock, used for the length when the take could not be decoded.
 */
export function recordingProblem(sizeBytes: number, analysis: RecordingAnalysis, elapsedSec: number): RecordingProblem | null {
  if (sizeBytes < MIN_RECORDING_BYTES) return 'empty';
  const seconds = analysis.decoded && analysis.durationSec !== null ? analysis.durationSec : elapsedSec;
  if (seconds < MIN_RECORDING_SECONDS) return 'too_short';
  if (analysis.decoded && analysis.peak < SILENT_PEAK) return 'silent';
  return null;
}

/** Plain words for the candidate. Every one says the take was not counted, because it never left the device. */
export function recordingProblemMessage(problem: RecordingProblem): string {
  switch (problem) {
    case 'empty':
      return 'Nothing was recorded. Check that your microphone is connected and not muted, then try again. This did not use one of your recordings.';
    case 'too_short':
      return 'That recording was too short to assess. Try again and speak for a little longer. This did not use one of your recordings.';
    default:
      return 'We could not hear any sound in that recording. Check that your microphone is not muted and that the right microphone is selected, then try again. This did not use one of your recordings.';
  }
}
