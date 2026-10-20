import { useCallback, useEffect, useRef, useState } from 'react';
import { fetchPlacementSoundCheckUrl } from '@/lib/api/placement';

/**
 * The real sound-check clip (`/v1/placement/audio/sample_tone.mp3`) as a small
 * hook, shared by the readiness check, the tutorial and the Listening audio
 * check. The clip is fetched ahead of time (authorised blob) so the Play tap can
 * start it synchronously: iOS Safari only allows `play()` inside the gesture.
 *
 * `playCount` and `firstPlayingAt` follow the element's real `playing` event
 * (once per Play tap), not the tap itself, so a caller can start a demo timer or
 * count a demo replay at the moment sound actually begins.
 */
export type SoundCheckState = 'loading' | 'ready' | 'playing' | 'ended' | 'error';

export function useSoundCheckClip(): {
  state: SoundCheckState;
  play: () => void;
  retry: () => void;
  /** How many Play taps have reached real playback. */
  playCount: number;
  /** Epoch milliseconds of the first real playback, or null before it. */
  firstPlayingAt: number | null;
} {
  const [state, setState] = useState<SoundCheckState>('loading');
  const [attempt, setAttempt] = useState(0);
  const [playCount, setPlayCount] = useState(0);
  const [firstPlayingAt, setFirstPlayingAt] = useState<number | null>(null);
  const urlRef = useRef<string | null>(null);
  const elementRef = useRef<HTMLAudioElement | null>(null);
  // Set by play(), consumed by the next real `playing` event.
  const awaitingPlayingRef = useRef(false);

  useEffect(() => {
    let cancelled = false;
    fetchPlacementSoundCheckUrl()
      .then((url) => {
        if (cancelled) {
          URL.revokeObjectURL(url);
          return;
        }
        urlRef.current = url;
        const element = new Audio(url);
        element.preload = 'auto';
        element.onended = () => setState('ended');
        element.onerror = () => setState('error');
        element.onplaying = () => {
          if (!awaitingPlayingRef.current) return;
          awaitingPlayingRef.current = false;
          setPlayCount((count) => count + 1);
          setFirstPlayingAt((current) => current ?? Date.now());
        };
        elementRef.current = element;
        setState('ready');
      })
      .catch(() => {
        if (!cancelled) setState('error');
      });
    return () => {
      cancelled = true;
      const element = elementRef.current;
      if (element) {
        element.onended = null;
        element.onerror = null;
        element.onplaying = null;
        element.pause();
      }
      elementRef.current = null;
      if (urlRef.current) {
        URL.revokeObjectURL(urlRef.current);
        urlRef.current = null;
      }
    };
  }, [attempt]);

  const play = useCallback(() => {
    const element = elementRef.current;
    if (!element) return;
    element.currentTime = 0;
    awaitingPlayingRef.current = true;
    setState('playing');
    element.play().catch(() => setState('error'));
  }, []);

  const retry = useCallback(() => {
    setState('loading');
    setAttempt((count) => count + 1);
  }, []);

  return { state, play, retry, playCount, firstPlayingAt };
}
