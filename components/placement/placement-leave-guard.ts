import { useEffect } from 'react';
import { useFocusExitGuard } from '@/components/layout/focus-exit';
import { reportPlacementEvent } from '@/lib/api/placement';

/**
 * Leave guard for an item that is in progress (a timed question, an audio
 * item, a recording, a Writing task). While `active`:
 * - the focus header's Back / Dashboard buttons ask for confirmation
 *   (`useFocusExitGuard`), and
 * - closing the tab, reloading or navigating away asks the browser to confirm
 *   (`beforeunload`).
 * Save & exit is never offered during an active item; it appears only on the
 * transition screens between parts.
 *
 * `telemetryCode` (a short machine string such as "objective") names the item in
 * the `leave_confirm` event sent when the browser's own confirmation appears.
 * The header's in-app confirmation is rendered by the shared focus shell, which
 * offers no hook, so only the browser-level prompt is counted.
 */
export function usePlacementLeaveGuard(active: boolean, description: string, telemetryCode?: string) {
  useFocusExitGuard({
    live: active,
    title: 'Leave this part?',
    description,
    confirmLabel: 'Leave',
    cancelLabel: 'Stay',
  });

  useEffect(() => {
    if (!active) return;
    const onBeforeUnload = (event: BeforeUnloadEvent) => {
      reportPlacementEvent({ type: 'leave_confirm', code: telemetryCode ?? 'item' });
      event.preventDefault();
      // Chrome and Safari still require a returnValue to show their prompt.
      event.returnValue = '';
    };
    window.addEventListener('beforeunload', onBeforeUnload);
    return () => window.removeEventListener('beforeunload', onBeforeUnload);
  }, [active, telemetryCode]);
}
