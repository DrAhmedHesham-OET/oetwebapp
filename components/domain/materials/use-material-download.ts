'use client';

import { useCallback, useRef, useState } from 'react';
import {
  IDLE_DOWNLOAD,
  runMaterialDownload,
  type DownloadRequest,
  type DownloadState,
} from '@/lib/materials-download';

export type DownloadOutcome = 'completed' | 'handed_off' | 'failed' | 'cancelled';

/** One download at a time for one row or folder card, with live state, cancel and retry. */
export function useMaterialDownload() {
  const [state, setState] = useState<DownloadState>(IDLE_DOWNLOAD);
  const controllerRef = useRef<AbortController | null>(null);

  const start = useCallback(async (request: DownloadRequest): Promise<DownloadOutcome> => {
    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;

    const outcome = await runMaterialDownload(
      request,
      (patch) => {
        if (controllerRef.current === controller) setState((current) => ({ ...current, ...patch }));
      },
      controller.signal,
    );

    if (outcome === 'cancelled' && controllerRef.current === controller) setState(IDLE_DOWNLOAD);
    return outcome;
  }, []);

  const cancel = useCallback(() => {
    controllerRef.current?.abort();
    controllerRef.current = null;
    setState(IDLE_DOWNLOAD);
  }, []);

  const dismiss = useCallback(() => setState(IDLE_DOWNLOAD), []);

  // Deliberately no abort on unmount: opening another folder or searching unmounts the card, and a preparing ZIP or a running
  // transfer must still finish (the browser hand-off fires on its own). Only the learner's Cancel stops it.

  const active =
    state.phase === 'queued' || state.phase === 'preparing' || state.phase === 'downloading' || state.phase === 'interrupted';

  return { state, start, cancel, dismiss, active };
}
