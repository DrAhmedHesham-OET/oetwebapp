'use client';

import { useCallback, useRef, useState } from 'react';
import { analytics } from '@/lib/analytics';
import {
  IDLE_DOWNLOAD,
  reshareSavedFile,
  runMaterialDownload,
  type DownloadRequest,
  type DownloadState,
} from '@/lib/materials-download';
import { getAppRuntimeKind, getCapacitorPlatform } from '@/lib/runtime-signals';

export type DownloadOutcome = 'completed' | 'handed_off' | 'failed' | 'cancelled';

/** Where the failure happened, so a report names the device family and not only the reason. */
function runtimeLabel(): string {
  const kind = getAppRuntimeKind();
  if (kind === 'capacitor-native') return `app-${getCapacitorPlatform() ?? 'mobile'}`;
  return kind === 'desktop' ? 'app-desktop' : 'browser';
}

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
        // The real reason a download failed on a real device, kept with the other product events (no link, no account detail).
        if (patch.phase === 'failed' && patch.failure) {
          analytics.track('material_download_failed', {
            code: patch.failure.code,
            detail: patch.failure.detail ?? null,
            runtime: runtimeLabel(),
            target: request.kind,
            sizeMb: request.sizeBytes ? Math.round(request.sizeBytes / (1024 * 1024)) : null,
          });
        }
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

  // Phone / tablet app: open the Save / Share sheet again for the file already on the device.
  const shareAgain = useCallback(async () => {
    if (!state.savedUri) return;
    const notice = await reshareSavedFile(state.savedUri, state.fileName);
    setState((current) => ({ ...current, notice }));
  }, [state.savedUri, state.fileName]);

  // Deliberately no abort on unmount: opening another folder or searching unmounts the card, and a preparing ZIP or a running
  // transfer must still finish (the browser hand-off fires on its own). Only the learner's Cancel stops it.

  const active =
    state.phase === 'queued' || state.phase === 'preparing' || state.phase === 'downloading' || state.phase === 'interrupted';

  return { state, start, cancel, dismiss, shareAgain, active };
}
