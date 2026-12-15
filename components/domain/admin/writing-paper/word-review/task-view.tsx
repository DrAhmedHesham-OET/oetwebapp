'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import Link from 'next/link';
import { ArrowLeft, ChevronLeft, ChevronRight, RefreshCw } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { decideWordReviewItem, getWordReviewTask, reopenWordReviewItem } from '@/lib/writing/word-review-api';
import type {
  WordReviewDecisionRequest,
  WordReviewItemDto,
  WordReviewTaskDetail,
  WordReviewTaskStatus,
} from '@/lib/writing/word-review-types';
import { errorText, fmtDateTime } from '../format';
import { WORD_REVIEW_PAGE } from './routes';
import { usePagePhotos } from './use-page-photos';
import { WordItemCard, type WordReviewBusy } from './word-item-card';

/** Words are shown three at a time, so each crop stays large enough to read. */
const GROUP_SIZE = 3;

const STATUS_BADGE: Record<WordReviewTaskStatus, { label: string; variant: 'warning' | 'success' | 'muted' }> = {
  open: { label: 'Waiting', variant: 'warning' },
  resolved: { label: 'Decided', variant: 'success' },
  cancelled: { label: 'Cancelled', variant: 'muted' },
};

const groupOfFirstOpen = (items: WordReviewItemDto[]) => {
  const first = items.findIndex((item) => item.status === 'open');
  return first >= 0 ? Math.floor(first / GROUP_SIZE) : 0;
};

function GroupNav({
  from,
  to,
  total,
  decided,
  hasPrevious,
  hasNext,
  emphasiseNext,
  onPrevious,
  onNext,
}: {
  from: number;
  to: number;
  total: number;
  decided: number;
  hasPrevious: boolean;
  hasNext: boolean;
  emphasiseNext: boolean;
  onPrevious: () => void;
  onNext: () => void;
}) {
  return (
    <nav aria-label="Word groups" className="flex flex-wrap items-center justify-between gap-2">
      <p className="text-sm text-admin-fg-muted" aria-live="polite">
        Words {from}&ndash;{to} of {total} &middot; {decided} of {total} decided
      </p>
      <div className="flex gap-2">
        <Button variant="outline" size="sm" startIcon={<ChevronLeft className="h-4 w-4" />} disabled={!hasPrevious} onClick={onPrevious}>
          Previous
        </Button>
        <Button
          variant={emphasiseNext ? 'primary' : 'outline'}
          size="sm"
          endIcon={<ChevronRight className="h-4 w-4" />}
          disabled={!hasNext}
          onClick={onNext}
        >
          Next
        </Button>
      </div>
    </nav>
  );
}

/**
 * One letter's words, three at a time. Every decision saves with one click and the card is updated in place from the
 * returned task; when the last word is decided the backend resumes grading by itself, with no extra credit.
 * Shows no letter text and no candidate identity.
 */
export function WordReviewTaskView({ attemptId }: { attemptId: string }) {
  const [detail, setDetail] = useState<WordReviewTaskDetail | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [busy, setBusy] = useState<WordReviewBusy | null>(null);
  const [itemErrors, setItemErrors] = useState<Record<string, string>>({});
  // Chosen once, on the first load: the group of the first undecided word. It never moves by itself after that.
  const [chosenGroup, setChosenGroup] = useState<number | null>(null);
  const alive = useRef(true);

  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
    };
  }, []);

  const load = useCallback(async () => {
    setLoadError(null);
    try {
      const next = await getWordReviewTask(attemptId);
      if (!alive.current) return;
      setDetail(next);
      setChosenGroup((previous) => previous ?? groupOfFirstOpen(next.items));
    } catch (err) {
      if (alive.current) setLoadError(errorText(err));
    }
  }, [attemptId]);

  useEffect(() => {
    void load();
  }, [load]);

  const items = detail?.items ?? [];
  const groupCount = Math.max(1, Math.ceil(items.length / GROUP_SIZE));
  const group = Math.min(chosenGroup ?? 0, groupCount - 1);
  const visible = items.slice(group * GROUP_SIZE, group * GROUP_SIZE + GROUP_SIZE);
  const pageOf = (item: WordReviewItemDto) =>
    detail?.pages.find((page) => (item.pageId ? page.pageId === item.pageId : page.pageNo === item.page)) ?? null;
  const photoPageId = (item: WordReviewItemDto) => pageOf(item)?.pageId ?? item.pageId;
  const { photos, retry } = usePagePhotos(
    attemptId,
    visible.flatMap((item) => photoPageId(item) ?? []),
  );

  const decide = async (item: WordReviewItemDto, request: WordReviewDecisionRequest) => {
    if (busy) return false;
    setBusy({ itemId: item.id, action: request.decision });
    setItemErrors((previous) => {
      const next = { ...previous };
      delete next[item.id];
      return next;
    });
    try {
      const next = await decideWordReviewItem(attemptId, item.id, request);
      if (alive.current) setDetail(next);
      return true;
    } catch (err) {
      if (alive.current) {
        setItemErrors((previous) => ({ ...previous, [item.id]: errorText(err) }));
        // The word may have been decided elsewhere meanwhile: show the real state.
        getWordReviewTask(attemptId)
          .then((fresh) => {
            if (alive.current) setDetail(fresh);
          })
          .catch(() => undefined);
      }
      return false;
    } finally {
      if (alive.current) setBusy(null);
    }
  };

  const reopen = async (item: WordReviewItemDto, reason: string) => {
    if (busy) return false;
    setBusy({ itemId: item.id, action: 'reopen' });
    setItemErrors((previous) => {
      const next = { ...previous };
      delete next[item.id];
      return next;
    });
    try {
      const next = await reopenWordReviewItem(attemptId, item.id, reason || undefined);
      if (alive.current) setDetail(next);
      return true;
    } catch (err) {
      if (alive.current) setItemErrors((previous) => ({ ...previous, [item.id]: errorText(err) }));
      return false;
    } finally {
      if (alive.current) setBusy(null);
    }
  };

  if (!detail) {
    return loadError ? (
      <div className="space-y-3" role="alert">
        <p className="text-sm text-danger-strong">{loadError}</p>
        <div className="flex flex-wrap gap-2">
          <Button variant="outline" size="sm" onClick={() => void load()}>Try again</Button>
          <Button asChild variant="ghost" size="sm"><Link href={WORD_REVIEW_PAGE}>Back to all letters</Link></Button>
        </div>
      </div>
    ) : (
      <div className="space-y-3" aria-busy="true">
        <Skeleton className="h-24 w-full" />
        <Skeleton className="h-64 w-full" />
        <span className="sr-only">Loading the letter</span>
      </div>
    );
  }

  const badge = STATUS_BADGE[detail.status] ?? STATUS_BADGE.open;
  const decidedCount = items.filter((item) => item.status !== 'open').length;
  const from = items.length === 0 ? 0 : group * GROUP_SIZE + 1;
  const to = group * GROUP_SIZE + visible.length;
  const groupDecided = visible.length > 0 && visible.every((item) => item.status !== 'open');
  const hasNext = group < groupCount - 1;
  const nav = (emphasiseNext: boolean) => (
    <GroupNav
      from={from}
      to={to}
      total={items.length}
      decided={decidedCount}
      hasPrevious={group > 0}
      hasNext={hasNext}
      emphasiseNext={emphasiseNext}
      onPrevious={() => setChosenGroup(Math.max(0, group - 1))}
      onNext={() => setChosenGroup(Math.min(groupCount - 1, group + 1))}
    />
  );

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <Button asChild variant="ghost" size="sm">
          <Link href={detail.status === 'resolved' ? `${WORD_REVIEW_PAGE}?view=decided` : WORD_REVIEW_PAGE}>
            <ArrowLeft className="h-4 w-4" aria-hidden="true" />
            All letters
          </Link>
        </Button>
        <Button variant="outline" size="sm" startIcon={<RefreshCw className="h-4 w-4" />} onClick={() => void load()}>
          Refresh
        </Button>
      </div>

      {loadError ? <p role="alert" className="text-sm text-danger-strong">{loadError}</p> : null}

      <Card>
        <CardHeader>
          <div className="min-w-0">
            <CardTitle className="flex flex-wrap items-center gap-2">
              <span>Letter {detail.attemptId.slice(0, 8)}</span>
              <Badge variant={badge.variant} size="sm">{badge.label}</Badge>
            </CardTitle>
            <CardDescription>
              {detail.profession} &middot; waiting since {fmtDateTime(detail.createdAt)}
              {detail.resolvedAt ? ` · decided ${fmtDateTime(detail.resolvedAt)}` : ''}
              {' · letter status: '}{detail.attemptStatus.replace(/_/g, ' ')}
            </CardDescription>
          </div>
        </CardHeader>
        <CardContent className="space-y-3">
          {detail.message ? (
            <p className="rounded-admin border border-admin-border bg-admin-bg-subtle p-3 text-sm text-admin-fg-default">{detail.message}</p>
          ) : null}
          {detail.status === 'resolved' ? (
            <p
              role="status"
              className="rounded-admin border border-[var(--admin-success)] bg-[var(--admin-success-tint)] p-3 text-sm font-medium text-admin-fg-strong"
            >
              All words decided. Grading continued automatically; no extra credit was charged.
            </p>
          ) : null}
          {detail.impacted.length > 0 ? (
            <section
              aria-label="Other letters to re-check"
              className="rounded-admin border border-[var(--admin-warning)] bg-[var(--admin-warning-tint)] p-3 text-sm text-admin-fg-default"
            >
              <p className="font-semibold text-admin-fg-strong">
                {detail.impacted.length === 1 ? 'Another letter was' : 'Other letters were'} settled from a verified entry that has since been
                retracted. Re-check {detail.impacted.length === 1 ? 'it' : 'them'} with Correct and regrade in{' '}
                <Link href="/admin/writing/paper" className="underline underline-offset-2">Paper-Based Writing</Link>.
              </p>
              <ul className="mt-2 space-y-1">
                {detail.impacted.map((impact) => (
                  <li key={impact.attemptId}>
                    <span className="font-mono text-xs">{impact.attemptId}</span> &middot; {impact.attemptStatus.replace(/_/g, ' ')} &mdash; {impact.note}
                  </li>
                ))}
              </ul>
            </section>
          ) : null}
        </CardContent>
      </Card>

      {items.length === 0 ? (
        <p className="text-sm text-admin-fg-muted">There are no words to decide in this letter.</p>
      ) : (
        <>
          {nav(false)}
          <div className="space-y-4">
            {visible.map((item) => {
              const photoId = photoPageId(item);
              return (
                <WordItemCard
                  key={item.id}
                  item={item}
                  page={pageOf(item)}
                  photo={photoId ? photos[photoId] : undefined}
                  onRetryPhoto={() => {
                    if (photoId) retry(photoId);
                  }}
                  busy={busy}
                  error={itemErrors[item.id] ?? null}
                  onDecide={decide}
                  onReopen={reopen}
                />
              );
            })}
          </div>
          {nav(groupDecided && hasNext)}
        </>
      )}
    </div>
  );
}
