'use client';

import { useCallback, useEffect, useState } from 'react';
import { Sparkles } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { apiClient } from '@/lib/api';

/** One learner's effective Sami state plus the manual override behind it (GET .../users/{id}). */
interface SamiAccess {
  userId: string;
  effective: boolean;
  source: string | null;
  reason: string;
  planCode: string | null;
  planName: string | null;
  overrideEnabled: boolean | null;
  overrideSource: string | null;
  overrideExpiresAt: string | null;
  overrideNote: string | null;
  updatedByAdminId: string | null;
  updatedAt: string | null;
  packageIncludesCompanion?: boolean;
  /** The Free Sami Trial (10 text-only messages); null for a learner who never used it and is not eligible. */
  freeTrial?: {
    state: 'active' | 'exhausted' | 'converted' | string;
    used: number;
    limit: number;
    remaining: number;
    fullSami: boolean;
    fullAccessSource: string | null;
  } | null;
}

const TRIAL_STATE_LABELS: Record<string, string> = {
  active: 'Active',
  exhausted: 'Exhausted',
  converted: 'Converted',
};

const SOURCE_LABELS: Record<string, string> = {
  free_trial: 'Free Sami trial (10 text-only messages)',
  package_included: 'Included automatically through the learner’s package',
  admin_enabled: 'Switched on manually by an admin',
  promotional: 'Promotional grant',
  manually_disabled: 'Switched off manually by an admin',
  expired: 'A manual grant has expired',
  none: 'Not included in the learner’s package',
};

const REASON_LABELS: Record<string, string> = {
  free_trial_exhausted: 'The 10 free messages are used up',
  package_required: 'No package includes Sami',
  plan_excludes_companion: 'The AI quota plan excludes Sami',
  ai_disabled: 'AI is disabled for this account',
  kill_switch: 'The emergency AI kill switch is on',
  policy_unavailable: 'AI policy could not be read',
  companion_disabled: 'Sami is switched off platform-wide',
};

function formatWhen(value: string | null | undefined) {
  if (!value) return null;
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? null : date.toLocaleString();
}

/**
 * Per-candidate Sami switch for the admin user profile. It writes the per-user companion override
 * only (audited server-side); it never touches the learner's packages, modules or course access.
 */
export function SamiAccessCard({ userId }: { userId: string }) {
  const [data, setData] = useState<SamiAccess | null>(null);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const path = `/v1/admin/companion/access/users/${encodeURIComponent(userId)}`;

  const load = useCallback(async () => {
    try {
      setLoading(true);
      setError(null);
      setData(await apiClient.get<SamiAccess>(path));
    } catch (err) {
      setData(null);
      setError(err instanceof Error ? err.message : 'Could not read this learner’s Sami access.');
    } finally {
      setLoading(false);
    }
  }, [path]);

  useEffect(() => {
    void load();
  }, [load]);

  const apply = useCallback(
    async (body: { enabled: boolean } | null) => {
      try {
        setSaving(true);
        setError(null);
        const next = body === null
          ? await apiClient.delete<SamiAccess>(path)
          : await apiClient.post<SamiAccess>(path, { ...body, source: 'admin_enabled' });
        setData(next);
      } catch (err) {
        setError(err instanceof Error ? err.message : 'The change could not be saved.');
      } finally {
        setSaving(false);
      }
    },
    [path],
  );

  if (loading) return <p className="text-sm text-admin-fg-muted">Loading Sami access…</p>;

  if (!data) {
    return (
      <div className="space-y-2">
        <p className="text-sm text-admin-fg-muted">{error ?? 'Sami access is not available for this learner.'}</p>
        <Button size="sm" variant="outline" onClick={() => void load()}>Retry</Button>
      </div>
    );
  }

  const hasOverride = data.overrideEnabled !== null;
  const sourceLabel = SOURCE_LABELS[data.source ?? 'none'] ?? data.source ?? 'Unknown';
  const blockedReason = !data.effective && data.reason ? REASON_LABELS[data.reason] : null;
  const updated = formatWhen(data.updatedAt);

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-3">
        <span className="flex h-9 w-9 items-center justify-center rounded-xl bg-primary/10 text-primary">
          <Sparkles className="h-4 w-4" aria-hidden="true" />
        </span>
        <div className="min-w-0">
          <p className="text-sm font-bold text-admin-fg-strong">Sami enabled</p>
          <p className="text-xs text-admin-fg-muted">{sourceLabel}</p>
        </div>
        <Badge variant={data.effective ? 'success' : 'danger'} intensity="tinted" className="ml-auto">
          {data.effective ? 'ON' : 'OFF'}
        </Badge>
      </div>

      <dl className="grid grid-cols-1 gap-2 text-xs sm:grid-cols-2">
        <div className="rounded-lg border border-border/60 bg-admin-bg-subtle px-3 py-2">
          <dt className="text-admin-fg-muted">Package</dt>
          <dd className="font-medium text-admin-fg-strong">{data.planName ?? data.planCode ?? 'No active package'}</dd>
        </div>
        <div className="rounded-lg border border-border/60 bg-admin-bg-subtle px-3 py-2">
          <dt className="text-admin-fg-muted">Package includes Sami</dt>
          <dd className="font-medium text-admin-fg-strong">{data.packageIncludesCompanion ? 'Yes' : 'No'}</dd>
        </div>
        {data.freeTrial ? (
          <div
            className="rounded-lg border border-border/60 bg-admin-bg-subtle px-3 py-2 sm:col-span-2"
            data-testid="sami-free-trial"
          >
            <dt className="text-admin-fg-muted">Free Sami trial</dt>
            <dd className="font-medium text-admin-fg-strong">
              {TRIAL_STATE_LABELS[data.freeTrial.state] ?? data.freeTrial.state} · Messages {data.freeTrial.used} / {data.freeTrial.limit}
            </dd>
            <dd className="text-admin-fg-muted">
              Full Sami: {data.freeTrial.fullSami ? 'Yes' : 'No'}
              {data.freeTrial.fullSami && data.freeTrial.fullAccessSource
                ? ` · Full access source: ${data.freeTrial.fullAccessSource}`
                : ''}
            </dd>
          </div>
        ) : null}
        <div className="rounded-lg border border-border/60 bg-admin-bg-subtle px-3 py-2 sm:col-span-2">
          <dt className="text-admin-fg-muted">Manual override</dt>
          <dd className="font-medium text-admin-fg-strong">
            {hasOverride
              ? `${data.overrideEnabled ? 'Switched ON' : 'Switched OFF'} by an admin${updated ? ` on ${updated}` : ''}`
              : 'None — following the package'}
          </dd>
          {data.overrideNote ? <dd className="mt-1 text-admin-fg-muted">{data.overrideNote}</dd> : null}
        </div>
      </dl>

      {blockedReason ? <p className="text-xs text-admin-fg-muted">Why it is off: {blockedReason}.</p> : null}
      {error ? <p className="text-xs text-danger">{error}</p> : null}

      <div className="flex flex-wrap items-center gap-2">
        <Button
          size="sm"
          variant="primary"
          disabled={saving || (data.effective && data.overrideEnabled === true)}
          onClick={() => void apply({ enabled: true })}
        >
          Turn Sami ON
        </Button>
        <Button
          size="sm"
          variant="outline"
          disabled={saving || data.overrideEnabled === false}
          onClick={() => void apply({ enabled: false })}
        >
          Turn Sami OFF
        </Button>
        {hasOverride ? (
          <Button size="sm" variant="ghost" disabled={saving} onClick={() => void apply(null)}>
            Use package default
          </Button>
        ) : null}
      </div>

      <p className="text-xs text-admin-fg-muted">
        This only changes Sami. The learner&apos;s courses, packages and credits are not affected.
      </p>
    </div>
  );
}
