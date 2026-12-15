'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { useRouter } from 'next/navigation';
import { Headphones, Search } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { InlineAlert } from '@/components/ui/alert';
import { Badge } from '@/components/ui/badge';
import { Skeleton } from '@/components/ui/skeleton';
import { Tabs, type Tab } from '@/components/ui/tabs';
import { isApiError } from '@/lib/api';
import { getListeningExpertAttempts, getListeningExpertMyReviews } from '@/lib/expert-listening-api';
import type { ListeningExpertAttemptSummary, ListeningExpertMyReviewSummary } from '@/lib/types/expert';

const PAGE_SIZE = 20;

type ListeningTab = 'attempts' | 'my-reviews';

const LISTENING_TABS: Tab[] = [
  { id: 'attempts', label: 'Attempts' },
  { id: 'my-reviews', label: 'My reviews' },
];

export default function ExpertListeningAttemptsPage() {
  const router = useRouter();
  const [tab, setTab] = useState<ListeningTab>('attempts');
  const [items, setItems] = useState<ListeningExpertAttemptSummary[]>([]);
  const [reviews, setReviews] = useState<ListeningExpertMyReviewSummary[]>([]);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(1);
  const [search, setSearch] = useState('');
  const [debouncedSearch, setDebouncedSearch] = useState('');
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const debounceRef = useRef<ReturnType<typeof setTimeout> | null>(null);

  // Debounce search
  useEffect(() => {
    if (debounceRef.current) clearTimeout(debounceRef.current);
    debounceRef.current = setTimeout(() => {
      setDebouncedSearch(search);
      setPage(1);
    }, 350);
    return () => {
      if (debounceRef.current) clearTimeout(debounceRef.current);
    };
  }, [search]);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      if (tab === 'attempts') {
        const result = await getListeningExpertAttempts({
          page,
          ...(debouncedSearch ? { search: debouncedSearch } : {}),
        });
        setItems(result.items);
        setTotal(result.total);
      } else {
        const result = await getListeningExpertMyReviews({ page, pageSize: PAGE_SIZE });
        setReviews(result.items);
        setTotal(result.total);
      }
    } catch (err) {
      setError(
        isApiError(err) ? err.userMessage : tab === 'attempts' ? 'Failed to load attempts.' : 'Failed to load your reviews.',
      );
    } finally {
      setLoading(false);
    }
  }, [debouncedSearch, page, tab]);

  useEffect(() => {
    void load();
  }, [load]);

  const switchTab = (next: ListeningTab) => {
    if (next === tab) return;
    setTab(next);
    setPage(1);
  };

  const totalPages = Math.max(1, Math.ceil(total / PAGE_SIZE));

  return (
    <div className="mx-auto max-w-5xl space-y-6 p-6">
      {/* Header */}
      <div className="flex flex-col gap-4 sm:flex-row sm:items-center sm:justify-between">
        <div className="flex items-center gap-3">
          <div className="flex h-10 w-10 items-center justify-center rounded-xl bg-primary/10 text-primary">
            <Headphones className="h-5 w-5" aria-hidden="true" />
          </div>
          <div>
            <h1 className="text-xl font-bold text-navy">
              Listening Attempts
            </h1>
            <p className="text-sm tabular-nums text-muted">
              {total} submitted {tab === 'attempts' ? 'attempt' : 'review'}{total !== 1 ? 's' : ''}
            </p>
          </div>
        </div>

        {/* Search (attempts view only — my-reviews is unfiltered) */}
        {tab === 'attempts' && (
          <div className="relative w-full sm:w-72">
            <Search className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted" aria-hidden="true" />
            <input
              type="text"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Search by learner name..."
              aria-label="Search by learner name"
              className="w-full rounded-xl border border-border bg-surface py-2 pl-9 pr-3 text-sm text-navy placeholder:text-muted focus:border-primary/40 focus:outline-none focus:ring-2 focus:ring-primary/20"
            />
          </div>
        )}
      </div>

      {/* Tabs */}
      <Tabs
        tabs={LISTENING_TABS}
        activeTab={tab}
        onChange={(id) => switchTab(id as ListeningTab)}
        ariaLabel="Listening review views"
        scrollable={false}
      />

      {error && (
        <InlineAlert
          variant="error"
          action={<Button type="button" variant="outline" size="sm" onClick={() => void load()}>Retry</Button>}
        >
          {error}
        </InlineAlert>
      )}

      {/* Table */}
      <div
        role="tabpanel"
        id={`tabpanel-${tab}`}
        aria-labelledby={`tab-${tab}`}
        className="overflow-x-auto rounded-2xl border border-border bg-surface shadow-sm"
      >
        {tab === 'attempts' ? (
        <table className="w-full text-sm">
          <thead>
            <tr className="border-b border-border text-left text-xs font-semibold uppercase tracking-wide text-muted">
              <th scope="col" className="px-4 py-3">Learner</th>
              <th scope="col" className="px-4 py-3">Paper</th>
              <th scope="col" className="px-4 py-3">Submitted</th>
              <th scope="col" className="px-4 py-3">Score</th>
              <th scope="col" className="px-4 py-3">Feedback</th>
              <th scope="col" className="px-4 py-3"><span className="sr-only">Actions</span></th>
            </tr>
          </thead>
          <tbody>
            {loading
              ? Array.from({ length: 5 }).map((_, i) => (
                  <tr key={i} className="border-b border-border">
                    {Array.from({ length: 6 }).map((__, j) => (
                      <td key={j} className="px-4 py-3">
                        <Skeleton className="h-4 rounded" />
                      </td>
                    ))}
                  </tr>
                ))
              : items.map((item) => (
                  <tr
                    key={item.attemptId}
                    className="border-b border-border transition-colors hover:bg-background-light"
                  >
                    <td className="px-4 py-3 font-medium text-navy">
                      {item.learnerDisplayName}
                    </td>
                    <td className="px-4 py-3 text-muted">
                      {item.paperTitle}
                    </td>
                    <td className="px-4 py-3 text-muted">
                      {new Date(item.submittedAt).toLocaleDateString(
                        undefined,
                        {
                          year: 'numeric',
                          month: 'short',
                          day: 'numeric',
                        },
                      )}
                    </td>
                    <td className="px-4 py-3">
                      <span className="font-semibold tabular-nums text-navy">
                        {item.rawScore}/{item.maxRawScore}
                      </span>
                      <span className="ml-2 text-xs text-muted">
                        ({item.scaledScore} scaled)
                      </span>
                      {item.requiresAdminReview && (
                        <Badge variant="warning" className="ml-2">
                          Admin review
                        </Badge>
                      )}
                    </td>
                    <td className="px-4 py-3">
                      {item.hasFeedback ? (
                        <Badge variant="success">Done</Badge>
                      ) : (
                        <Badge variant="warning">Pending</Badge>
                      )}
                    </td>
                    <td className="px-4 py-3">
                      <Button
                        size="sm"
                        variant={item.hasFeedback ? 'outline' : 'primary'}
                        onClick={() =>
                          router.push(
                            `/expert/review/listening/${item.attemptId}`,
                          )
                        }
                      >
                        {item.hasFeedback ? 'View' : 'Review'}
                      </Button>
                    </td>
                  </tr>
                ))}

            {!loading && items.length === 0 && (
              <tr>
                <td
                  colSpan={6}
                  className="px-4 py-12 text-center text-muted"
                >
                  No listening attempts found.
                </td>
              </tr>
            )}
          </tbody>
        </table>
        ) : (
        <table className="w-full text-sm">
          <thead>
            <tr className="border-b border-border text-left text-xs font-semibold uppercase tracking-wide text-muted">
              <th scope="col" className="px-4 py-3">Learner</th>
              <th scope="col" className="px-4 py-3">Paper</th>
              <th scope="col" className="px-4 py-3">Reviewed</th>
              <th scope="col" className="px-4 py-3">Score override</th>
              <th scope="col" className="px-4 py-3"><span className="sr-only">Actions</span></th>
            </tr>
          </thead>
          <tbody>
            {loading
              ? Array.from({ length: 5 }).map((_, i) => (
                  <tr key={i} className="border-b border-border">
                    {Array.from({ length: 5 }).map((__, j) => (
                      <td key={j} className="px-4 py-3">
                        <Skeleton className="h-4 rounded" />
                      </td>
                    ))}
                  </tr>
                ))
              : reviews.map((review) => (
                  <tr
                    key={review.feedbackId}
                    className="border-b border-border transition-colors hover:bg-background-light"
                  >
                    <td className="px-4 py-3 font-medium text-navy">
                      {review.learnerDisplayName}
                    </td>
                    <td className="px-4 py-3 text-muted">
                      {review.paperTitle}
                    </td>
                    <td className="px-4 py-3 text-muted">
                      {new Date(review.updatedAt ?? review.submittedAt).toLocaleDateString(
                        undefined,
                        {
                          year: 'numeric',
                          month: 'short',
                          day: 'numeric',
                        },
                      )}
                    </td>
                    <td className="px-4 py-3">
                      {review.rawScoreOverride != null ? (
                        <Badge variant="warning">{review.rawScoreOverride} (manual)</Badge>
                      ) : (
                        <span className="text-xs text-muted">None</span>
                      )}
                    </td>
                    <td className="px-4 py-3">
                      <Button
                        size="sm"
                        variant="outline"
                        onClick={() =>
                          router.push(
                            `/expert/review/listening/${review.attemptId}`,
                          )
                        }
                      >
                        View
                      </Button>
                    </td>
                  </tr>
                ))}

            {!loading && reviews.length === 0 && (
              <tr>
                <td
                  colSpan={5}
                  className="px-4 py-12 text-center text-muted"
                >
                  You have not submitted any listening reviews yet.
                </td>
              </tr>
            )}
          </tbody>
        </table>
        )}
      </div>

      {/* Pagination */}
      {totalPages > 1 && (
        <div className="flex items-center justify-between text-sm text-muted">
          <span className="tabular-nums">
            Page {page} of {totalPages}
          </span>
          <div className="flex gap-2">
            <Button
              size="sm"
              variant="outline"
              disabled={page <= 1}
              onClick={() => setPage((p) => p - 1)}
            >
              Previous
            </Button>
            <Button
              size="sm"
              variant="outline"
              disabled={page >= totalPages}
              onClick={() => setPage((p) => p + 1)}
            >
              Next
            </Button>
          </div>
        </div>
      )}
    </div>
  );
}
