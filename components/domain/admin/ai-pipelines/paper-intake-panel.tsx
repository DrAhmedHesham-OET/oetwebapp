'use client';

/**
 * Read-only "Paper-Based Intake & OCR" summary for the AI Pipelines page.
 * It is NOT a pipeline stage: it calls no pipeline-write endpoint and never changes a provider order.
 * Controls live on /admin/writing/paper. It fails soft - an error here never affects the rest of the page.
 */

import { useEffect, useState } from 'react';
import Link from 'next/link';
import { SettingsSection } from '@/components/admin/layout/admin-settings-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { InlineAlert } from '@/components/ui/alert';
import { getWritingPaperAdminOverview, getWritingPaperAdminSettings } from '@/lib/writing/paper-api';
import type { WritingPaperOverview, WritingPaperSettings } from '@/lib/writing/paper-types';

function count(n: number | null | undefined): string {
  return n === null || n === undefined ? '-' : n.toLocaleString();
}

function Stat({ label, value }: { label: string; value: string }) {
  return (
    <div className="min-w-0">
      <dt className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">{label}</dt>
      <dd className="mt-1 text-lg font-semibold tabular-nums text-admin-fg-strong">{value}</dd>
    </div>
  );
}

export function PaperIntakePanel() {
  const [overview, setOverview] = useState<WritingPaperOverview | null>(null);
  const [settings, setSettings] = useState<WritingPaperSettings | null>(null);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    let cancelled = false;
    Promise.all([getWritingPaperAdminOverview('7d'), getWritingPaperAdminSettings()])
      .then(([o, s]) => {
        if (cancelled) return;
        setOverview(o);
        setSettings(s);
      })
      .catch(() => {
        if (!cancelled) setFailed(true);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  return (
    <SettingsSection
      id="paper-intake"
      title="Paper-Based Intake & OCR"
      description="Handwritten Writing letters are read by OCR before they reach the Writing grader. This is not a pipeline stage and nothing here changes a provider order; it is a read-only summary of the last 7 days."
      actions={
        <Link
          href="/admin/writing/paper"
          className="text-sm font-medium text-[var(--admin-primary)] underline-offset-4 hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--admin-primary)]"
        >
          Open Paper-Based Writing
        </Link>
      }
    >
      {failed ? (
        <InlineAlert variant="warning" live="polite">
          Paper-Based intake figures could not be loaded. The rest of this page is unaffected.
        </InlineAlert>
      ) : !overview || !settings ? (
        <Skeleton className="h-20 w-full" />
      ) : (
        <div className="space-y-4">
          <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            <Stat label="Uploads" value={count(overview.uploads)} />
            <Stat label="OCR passed" value={count(overview.ocrPassed)} />
            <Stat label="Retakes" value={count(overview.retakes)} />
            <Stat label="Held for review" value={count(overview.heldForReview)} />
          </dl>
          <dl className="grid gap-4 border-t border-admin-border pt-3 sm:grid-cols-2 lg:grid-cols-4">
            <div>
              <dt className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Paper-Based</dt>
              <dd className="mt-1">
                {settings.globalEnabled ? <Badge variant="success">Enabled</Badge> : <Badge variant="danger">Disabled</Badge>}
              </dd>
            </div>
            <div>
              <dt className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Handwriting OCR provider</dt>
              <dd className="mt-1 text-sm text-admin-fg-strong">{settings.ocrProvider || '-'}</dd>
            </div>
            <div>
              <dt className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Second read provider</dt>
              <dd className="mt-1 text-sm text-admin-fg-strong">
                {settings.secondReadProvider || '-'}
                {settings.secondReadEnabled && !settings.secondReadConfigured ? (
                  <span className="ml-2"><Badge variant="warning" size="sm">Not configured</Badge></span>
                ) : null}
              </dd>
            </div>
          </dl>
          <p className="text-xs text-admin-fg-muted">
            OCR failure is not a grading failure - stages are reported separately.
          </p>
        </div>
      )}
    </SettingsSection>
  );
}
