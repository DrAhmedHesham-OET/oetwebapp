'use client';

import { useCallback, useEffect, useState } from 'react';
import { useParams } from 'next/navigation';
import { ArrowLeft, RefreshCcw } from 'lucide-react';
import Link from 'next/link';

import { AdminOperationsLayout } from '@/components/admin/layout/admin-operations-layout';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { InlineAlert } from '@/components/ui/alert';
import { Skeleton } from '@/components/ui/skeleton';
import { EmptyState } from '@/components/ui/empty-error';
import {
  fetchAdminMockBundleItemAnalysis,
  fetchAdminMockBundleListeningItemAnalysis,
  recomputeAdminMockBundleItemAnalysis,
  type AdminMockItemAnalysisResponse,
} from '@/lib/api';

/**
 * Mocks V2 Wave 3 — Item Analysis dashboard.
 * Shows per-item difficulty / distractor stats for a published mock bundle.
 * Admins click "Recompute" to refresh aggregations from submitted attempts.
 */
export default function MockBundleItemAnalysisPage() {
  const params = useParams<{ bundleId: string }>();
  const bundleId = params?.bundleId ?? '';

  const [data, setData] = useState<AdminMockItemAnalysisResponse | null>(null);
  const [loading, setLoading] = useState<boolean>(true);
  const [refreshing, setRefreshing] = useState<boolean>(false);
  const [error, setError] = useState<string | null>(null);
  const [subtestView, setSubtestView] = useState<'all' | 'listening'>('all');

  const load = useCallback(async () => {
    if (!bundleId) return;
    setLoading(true);
    setError(null);
    try {
      const res = subtestView === 'listening'
        ? await fetchAdminMockBundleListeningItemAnalysis(bundleId)
        : await fetchAdminMockBundleItemAnalysis(bundleId);
      setData(res);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to load item analysis.');
    } finally {
      setLoading(false);
    }
  }, [bundleId, subtestView]);

  useEffect(() => { void load(); }, [load]);

  const recompute = useCallback(async () => {
    if (!bundleId) return;
    setRefreshing(true);
    setError(null);
    try {
      const res = await recomputeAdminMockBundleItemAnalysis(bundleId);
      setData(res);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to recompute item analysis.');
    } finally {
      setRefreshing(false);
    }
  }, [bundleId]);

  const items = data?.items ?? [];

  return (
    <AdminOperationsLayout
      eyebrow="Mock bundle"
      title="Item analysis"
      description="Per-item difficulty and distractor diagnostics aggregated from submitted attempts."
      breadcrumbs={[
        { label: 'Admin', href: '/admin' },
        { label: 'Content', href: '/admin/content' },
        { label: 'Mocks', href: '/admin/content/mocks' },
        { label: 'Item analysis' },
      ]}
      actions={
        <div className="flex items-center gap-2">
          <Link href="/admin/content/mocks" className="inline-flex items-center gap-1 text-sm text-admin-fg-muted hover:text-admin-fg-strong">
            <ArrowLeft className="h-3.5 w-3.5" /> Back
          </Link>
          <Button
            type="button"
            variant="primary"
            onClick={recompute}
            disabled={loading || refreshing}
          >
            <RefreshCcw className={`mr-1 h-4 w-4 ${refreshing ? 'animate-spin' : ''}`} />
            {refreshing ? 'Recomputing…' : 'Recompute'}
          </Button>
        </div>
      }
    >
      <Card>
        <CardContent className="p-5 space-y-4">
          {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

          <div className="flex flex-wrap gap-2">
            <Button type="button" size="sm" variant={subtestView === 'all' ? 'primary' : 'outline'} onClick={() => setSubtestView('all')}>
              All subtests
            </Button>
            <Button type="button" size="sm" variant={subtestView === 'listening' ? 'primary' : 'outline'} onClick={() => setSubtestView('listening')}>
              Listening only
            </Button>
          </div>

          {loading ? (
            <div className="space-y-3">
              <Skeleton className="h-12 w-full rounded-admin" />
              <Skeleton className="h-12 w-full rounded-admin" />
              <Skeleton className="h-12 w-full rounded-admin" />
            </div>
          ) : items.length === 0 ? (
            <EmptyState
              title="No item analysis yet"
              description="Click Recompute once attempts have been submitted on this bundle’s reading paper."
            />
          ) : (
            <div className="overflow-x-auto rounded-admin border border-admin-border bg-admin-bg-surface">
              <table className="min-w-full divide-y divide-admin-border text-sm">
                <thead className="bg-admin-bg-subtle">
                  <tr className="text-left text-admin-fg-muted">
                    <th scope="col" className="px-3 py-2 font-medium">Item</th>
                    <th scope="col" className="px-3 py-2 font-medium">Subtest</th>
                    <th scope="col" className="px-3 py-2 font-medium">N</th>
                    <th scope="col" className="px-3 py-2 font-medium">% correct</th>
                    <th scope="col" className="px-3 py-2 font-medium">Discrimination</th>
                    <th scope="col" className="px-3 py-2 font-medium">Flag</th>
                    <th scope="col" className="px-3 py-2 font-medium">Top distractors</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-admin-border">
                  {items.map((row) => {
                    const pct = Math.round(row.difficulty * 100);
                    let distractors: Array<[string, number]> = [];
                    try {
                      const obj = JSON.parse(row.distractor) as Record<string, number>;
                      distractors = Object.entries(obj).sort((a, b) => b[1] - a[1]).slice(0, 3);
                    } catch {
                      /* ignore malformed JSON */
                    }
                    return (
                      <tr key={row.id} className="text-admin-fg-strong">
                        <td className="px-3 py-2 font-medium">{row.label ?? row.id}</td>
                        <td className="px-3 py-2 capitalize">{row.subtest}</td>
                        <td className="px-3 py-2 tabular-nums">{row.totalAttempts}</td>
                        <td className="px-3 py-2 tabular-nums">{pct}%</td>
                        <td className="px-3 py-2 tabular-nums">{typeof row.discriminationIndex === 'number' ? row.discriminationIndex.toFixed(2) : 'No data'}</td>
                        <td className="px-3 py-2">
                          {row.flag === 'too_easy' ? <Badge variant="warning">Too easy</Badge>
                            : row.flag === 'too_hard' ? <Badge variant="danger">Too hard</Badge>
                            : row.flag === 'tempting_distractor' ? <Badge variant="warning">Tempting distractor</Badge>
                            : <span className="text-admin-fg-muted">None</span>}
                        </td>
                        <td className="px-3 py-2 text-xs text-admin-fg-muted">
                          {distractors.length === 0 ? 'None' : distractors.map(([k, v]) => `${k}: ${v}`).join(' · ')}
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          )}

          {data?.generatedAt ? (
            <p className="text-xs text-admin-fg-muted">Last computed {new Date(data.generatedAt).toLocaleString()}.</p>
          ) : null}
        </CardContent>
      </Card>
    </AdminOperationsLayout>
  );
}
