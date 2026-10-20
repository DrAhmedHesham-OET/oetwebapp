'use client';

import { useEffect, useState } from 'react';
import Link from 'next/link';
import { useParams } from 'next/navigation';
import { AlertTriangle, ArrowLeft, RotateCcw } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { EmptyState, ErrorState } from '@/components/ui/empty-error';
import { Skeleton } from '@/components/ui/skeleton';
import { PlacementLiveReport } from '@/components/placement/placement-live-report';
import {
  fetchPlacementStoredResult,
  isPlacementNotFoundError,
  isPlacementReportProcessing,
  type PlacementResultReport,
} from '@/lib/api/placement';
import { readErrorMessage } from '@/lib/read-error-message';

/** A stored report that was saved while Speaking / Writing were still being
 *  assessed (or waiting): the live result may hold the finished picture. */
function storedReportMayBeOutdated(report: PlacementResultReport): boolean {
  return (
    isPlacementReportProcessing(report) ||
    (report.skills ?? []).some((skill) => (skill.skill === 'SPK' || skill.skill === 'WRT') && skill.status !== 'measured')
  );
}

/**
 * Standalone view of one stored placement result. The result id maps to an
 * OET-owned `PlacementResults` row; the API enforces learner ownership, so
 * another account's result is indistinguishable from a missing one. A result
 * that is still being assessed refreshes itself from the live session and falls
 * back to the stored copy.
 */
export default function PlacementResultPage() {
  const params = useParams<{ resultId: string }>();
  const resultId = params?.resultId;
  const [report, setReport] = useState<PlacementResultReport | null>(null);
  const [notFound, setNotFound] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // Bumped by the error state's Retry button to load the result again.
  const [loadRun, setLoadRun] = useState(0);

  useEffect(() => {
    if (!resultId) return;
    let cancelled = false;
    fetchPlacementStoredResult(resultId)
      .then((report) => {
        if (!cancelled) setReport(report);
      })
      .catch((err) => {
        if (cancelled) return;
        const message = readErrorMessage(err, 'Could not load this result.');
        // The API answers 404 `placement_result_not_found` for a missing or foreign result.
        if (isPlacementNotFoundError(err) || /not_found|not found|404/i.test(message)) {
          setNotFound(true);
        } else {
          setError(message);
        }
      });
    return () => {
      cancelled = true;
    };
  }, [loadRun, resultId]);

  if (!report) {
    if (notFound) {
      return (
        <EmptyState
          icon={<AlertTriangle className="h-7 w-7 text-warning-strong" aria-hidden="true" />}
          title="That result does not exist or belongs to another account."
          action={{ label: 'Back to your placement history', href: '/placement-test/history' }}
        />
      );
    }
    if (error) {
      return (
        <ErrorState
          title="Result unavailable"
          message={error}
          retryLabel="Try again"
          onRetry={() => {
            setError(null);
            setLoadRun((count) => count + 1);
          }}
        />
      );
    }
    return (
      <div role="status" aria-busy="true" aria-label="Loading result…">
        <Skeleton className="h-96 rounded-2xl" />
      </div>
    );
  }

  return (
    <>
      {/* The result is the page's h1 block. */}
      <Card padding="lg">
        <PlacementLiveReport
          sessionId={report.session_id || null}
          initial={report}
          refreshOnMount={storedReportMayBeOutdated(report)}
          title="Your placement result"
          embedded
          headingLevel={1}
        />
      </Card>
      <div className="flex flex-col gap-3 sm:flex-row sm:items-center">
        <Button asChild>
          <Link href="/placement-test">
            <RotateCcw className="h-4 w-4" aria-hidden="true" />
            Retake the placement test
          </Link>
        </Button>
        <Button asChild variant="outline">
          <Link href="/placement-test/history">
            <ArrowLeft className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
            Back to your placement history
          </Link>
        </Button>
      </div>
      <p className="text-xs text-muted">
        Retest after focused study. A retake gives you a fresh attempt, and your history keeps every attempt.
      </p>
    </>
  );
}
