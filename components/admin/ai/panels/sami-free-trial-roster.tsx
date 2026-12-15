'use client';

import { useCallback, useEffect, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { apiClient } from '@/lib/api';

interface TrialRow {
  userId: string;
  displayName: string | null;
  email: string | null;
  state: 'active' | 'exhausted' | 'converted' | string;
  used: number;
  limit: number;
  fullSami: boolean;
  fullAccessSource: string | null;
  firstMessageAt: string | null;
  exhaustedAt: string | null;
  convertedAt: string | null;
}

interface TrialResponse {
  summary: { active: number; exhausted: number; converted: number; messagesUsed: number };
  total: number;
  items: TrialRow[];
}

const STATE_FILTERS = [
  { id: '', label: 'All' },
  { id: 'active', label: 'Active' },
  { id: 'exhausted', label: 'Exhausted' },
  { id: 'converted', label: 'Converted' },
] as const;

const STATE_LABELS: Record<string, string> = { active: 'Active', exhausted: 'Exhausted', converted: 'Converted' };

function stateVariant(state: string): 'success' | 'warning' | 'default' {
  if (state === 'converted') return 'success';
  if (state === 'exhausted') return 'warning';
  return 'default';
}

/**
 * The Free Sami Trial roster (owner order D-016): every learner who used the 10 free text-only messages, with the
 * trial state, messages used, whether they now have Full Sami and which package provides it. Read-only: the counter
 * is a message count in its own table, never a token quota, and nothing here can change it.
 */
export function SamiFreeTrialRoster() {
  const [filter, setFilter] = useState<string>('');
  const [data, setData] = useState<TrialResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);

  const load = useCallback(async () => {
    try {
      setLoading(true);
      setError(null);
      const query = filter ? `?state=${encodeURIComponent(filter)}` : '';
      setData(await apiClient.get<TrialResponse>(`/v1/admin/companion/access/trial${query}`));
    } catch (err) {
      setData(null);
      setError(err instanceof Error ? err.message : 'Could not read the free trial roster.');
    } finally {
      setLoading(false);
    }
  }, [filter]);

  useEffect(() => {
    void load();
  }, [load]);

  return (
    <div className="space-y-4" data-testid="sami-free-trial-roster">
      <p className="text-xs text-admin-fg-muted">
        Every Candidate who has never bought a paid package gets 10 lifetime text-only Sami messages (the learner&apos;s
        message counts once; Sami&apos;s reply does not). It is a trial, not a quota. Buying a package that includes Sami
        activates Full Sami automatically.
      </p>

      {data ? (
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          <KpiTile size="sm" label="Active" value={String(data.summary.active)} />
          <KpiTile size="sm" tone="warning" label="Exhausted" value={String(data.summary.exhausted)} />
          <KpiTile size="sm" tone="success" label="Converted" value={String(data.summary.converted)} />
          <KpiTile size="sm" label="Free messages used" value={String(data.summary.messagesUsed)} />
        </div>
      ) : null}

      <div className="flex flex-wrap items-center gap-2" role="group" aria-label="Filter by trial state">
        {STATE_FILTERS.map((f) => (
          <Button
            key={f.id || 'all'}
            size="sm"
            variant={filter === f.id ? 'primary' : 'outline'}
            onClick={() => setFilter(f.id)}
          >
            {f.label}
          </Button>
        ))}
        <Button size="sm" variant="ghost" onClick={() => void load()} disabled={loading}>
          Refresh
        </Button>
      </div>

      {error ? <p className="text-sm text-danger-strong">{error}</p> : null}
      {loading && !data ? <p className="text-sm text-admin-fg-muted">Loading the roster…</p> : null}

      {data ? (
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <caption className="sr-only">Free Sami trial learners</caption>
            <thead>
              <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
                <th scope="col" className="px-3 py-2 text-start">Learner</th>
                <th scope="col" className="px-3 py-2 text-start">Free Sami trial</th>
                <th scope="col" className="px-3 py-2 text-start">Messages</th>
                <th scope="col" className="px-3 py-2 text-start">Full Sami</th>
                <th scope="col" className="px-3 py-2 text-start">Full access source</th>
              </tr>
            </thead>
            <tbody>
              {data.items.length === 0 ? (
                <tr>
                  <td colSpan={5} className="px-3 py-6 text-center text-admin-fg-muted">No learners match.</td>
                </tr>
              ) : (
                data.items.map((row) => (
                  <tr key={row.userId} className="border-t border-border/60">
                    <td className="px-3 py-2">
                      <div className="font-medium text-admin-fg-strong">{row.displayName ?? row.userId}</div>
                      {row.email ? <div className="text-xs text-admin-fg-muted">{row.email}</div> : null}
                    </td>
                    <td className="px-3 py-2">
                      <Badge variant={stateVariant(row.state)} intensity="tinted" size="sm">
                        {STATE_LABELS[row.state] ?? row.state}
                      </Badge>
                    </td>
                    <td className="px-3 py-2 tabular-nums">{row.used} / {row.limit}</td>
                    <td className="px-3 py-2">{row.fullSami ? 'Yes' : 'No'}</td>
                    <td className="px-3 py-2 text-admin-fg-muted">{row.fullAccessSource ?? 'None'}</td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      ) : null}
    </div>
  );
}
