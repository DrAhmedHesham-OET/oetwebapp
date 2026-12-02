import { useEffect, useRef, useState, type ComponentProps } from 'react';
import {
  fetchPlacementFullResult,
  isPlacementReportProcessing,
  placementReportNeedsRetry,
  type PlacementResultReport,
} from '@/lib/api/placement';
import { ResultReportCard } from './result-report-card';

/** How often, and for how long, a report that is still being assessed is refreshed. */
export const REPORT_POLL_INTERVAL_MS = 3_000;
export const REPORT_POLL_MAX_POLLS = 60;
/** After the quick polls the page keeps checking, gently, for as long as it is open (the target is 20 minutes). */
const SLOW_REPORT_POLL_INTERVAL_MS = 15_000;
/** This many failed refreshes in a row earn a small "still trying" note. */
const POLL_FAILURES_BEFORE_NOTE = 3;

type CardProps = Omit<ComponentProps<typeof ResultReportCard>, 'report'>;

/**
 * A placement report that keeps itself current. While any skill is still being
 * assessed (`processing`) it refetches the live result every few seconds for about
 * three minutes, then every 15 seconds for as long as the page is open (and says it is
 * taking longer than usual). It stops when a part needs the candidate's own retry. With `refreshOnMount` (a
 * stored report that was partial because Speaking / Writing were still waiting)
 * it refetches once, replaces the stored copy when that works and falls back to
 * the stored copy when it does not.
 */
export function PlacementLiveReport({
  sessionId,
  initial,
  refreshOnMount = false,
  ...cardProps
}: CardProps & {
  sessionId: string | null;
  initial: PlacementResultReport;
  refreshOnMount?: boolean;
}) {
  const [latest, setLatest] = useState<PlacementResultReport | null>(null);
  const [timedOut, setTimedOut] = useState(false);
  const [refreshFailing, setRefreshFailing] = useState(false);
  const initialRef = useRef(initial);
  const [shouldRefresh] = useState(() => refreshOnMount || isPlacementReportProcessing(initial));
  const report = latest ?? initial;
  const processing = isPlacementReportProcessing(report);

  useEffect(() => {
    if (!sessionId || !shouldRefresh) return;
    let cancelled = false;
    let timer = 0;
    let polls = 0;
    let consecutiveFailures = 0;
    let known: PlacementResultReport = initialRef.current;

    const refresh = async () => {
      try {
        const fresh = await fetchPlacementFullResult(sessionId);
        if (cancelled) return;
        known = fresh;
        consecutiveFailures = 0;
        setRefreshFailing(false);
        setLatest(fresh);
      } catch {
        // Fall back to the copy already on screen; keep waiting only if it is still being assessed.
        // Several failures in a row earn a small note instead of silence.
        if (cancelled) return;
        consecutiveFailures += 1;
        if (consecutiveFailures >= POLL_FAILURES_BEFORE_NOTE) setRefreshFailing(true);
      }
      if (!isPlacementReportProcessing(known) || placementReportNeedsRetry(known)) return;
      polls += 1;
      if (polls === REPORT_POLL_MAX_POLLS) setTimedOut(true);
      timer = window.setTimeout(
        () => void refresh(),
        polls >= REPORT_POLL_MAX_POLLS ? SLOW_REPORT_POLL_INTERVAL_MS : REPORT_POLL_INTERVAL_MS,
      );
    };

    void refresh();
    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
  }, [sessionId, shouldRefresh]);

  return (
    <div className="space-y-4">
      {refreshFailing && processing ? (
        <p role="status" className="mx-auto max-w-3xl text-xs text-muted">
          We could not refresh just now - still trying
        </p>
      ) : null}
      {timedOut && processing && !placementReportNeedsRetry(report) ? (
        <p role="status" className="mx-auto max-w-3xl rounded-xl border border-border bg-background-light px-4 py-3 text-sm text-navy">
          This is taking longer than usual. Your responses are saved and we are still working on them automatically. This
          page keeps checking, and the result also appears in your placement history when it is ready.
        </p>
      ) : null}
      <ResultReportCard {...cardProps} report={report} />
    </div>
  );
}
