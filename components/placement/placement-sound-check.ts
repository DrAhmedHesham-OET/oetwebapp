import { useCallback, useEffect, useRef, useState } from 'react';
import { fetchPlacementSoundCheckUrl } from '@/lib/api/placement';

/**
 * The real sound-check clip (`/v1/placement/audio/sample_tone.mp3`) as a small
 * hook, shared by the readiness check, the tutorial and the Listening audio
 * check. The clip is fetched ahead of time (authorised blob) so the Play tap can
 * start it synchronously: iOS Safari only allows `play()` inside the gesture.
 */
export type SoundCheckState = 'loading' | 'ready' | 'playing' | 'ended' | 'error';

export function useSoundCheckClip(): {
  state: SoundCheckState;
  play: () => void;
  retry: () => void;
} {
  const [state, setState] = useState<SoundCheckState>('loading');
  const [attempt, setAttempt] = useState(0);
  const urlRef = useRef<string | null>(null);
  const elementRef = useRef<HTMLAudioElement | null>(null);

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
    setState('playing');
    element.play().catch(() => setState('error'));
  }, []);

  const retry = useCallback(() => {
    setState('loading');
    setAttempt((count) => count + 1);
  }, []);

  return { state, play, retry };
}
