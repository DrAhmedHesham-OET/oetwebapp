'use client';

import { Suspense, useCallback, useEffect, useRef, useState } from 'react';
import { useSearchParams } from 'next/navigation';
import {
  CheckCircle2,
  Layers,
  Percent,
  Search,
  Shield,
  Tag,
  ToggleLeft,
  ToggleRight,
} from 'lucide-react';

import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { KpiStrip } from '@/components/admin/layout/admin-operations-layout';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { Input } from '@/components/admin/ui/input';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import { cn } from '@/lib/utils';
import { analytics } from '@/lib/analytics';
import { apiClient } from '@/lib/api';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';

/* ── types ─────────────────────────────────────── */
interface FeatureFlag {
  id: string;
  name: string;
  key: string;
  flagType: string | null;
  enabled: boolean;
  rolloutPercentage: number;
  description: string | null;
  owner: string | null;
  createdAt: string;
  updatedAt: string;
}

interface FreeTierProfession {
  professionId: string;
  professionLabel: string;
  writingItems: Array<{ id: string; title: string; letterType: string; difficulty: number }>;
  selectedWritingScenarioId: string | null;
  resolvedWritingScenarioId: string | null;
  speakingItems: Array<{ id: string; title: string; category: string | null }>;
  selectedSpeakingCardId: string | null;
  resolvedSpeakingCardId: string | null;
}

interface FreeTierContentResponse {
  configId: string;
  updatedAt: string;
  professions: FreeTierProfession[];
}

/* ── api helper ───────────────────────────────── */
const apiRequest = apiClient.request;

// Rollout changes save this long after the last slider move (mouse, touch or arrow keys).
const ROLLOUT_SAVE_DELAY_MS = 500;

function normalizeFlagType(value: string | null | undefined): string {
  return value?.trim().toLowerCase() || 'release';
}

function toSearchableText(value: string | null | undefined): string {
  return value?.toLowerCase() ?? '';
}

function FreeTierStrategyPageInner() {
  useAdminAuth();
  // The sticky save bar belongs to the Featured tab only (Featured is the default tab).
  const onFlagsTab = useSearchParams()?.get('tab') === 'flags';
  /* state */
  const [flags, setFlags] = useState<FeatureFlag[]>([]);
  const [loading, setLoading] = useState(true);
  const [flagsError, setFlagsError] = useState(false);
  const [search, setSearch] = useState('');
  const [filterType, setFilterType] = useState<string | null>(null);
  const [toggling, setToggling] = useState<string | null>(null);
  const [freeContent, setFreeContent] = useState<FreeTierContentResponse | null>(null);
  const [freeContentLoading, setFreeContentLoading] = useState(true);
  const [freeContentError, setFreeContentError] = useState(false);
  const [freeContentSaving, setFreeContentSaving] = useState(false);

  // Last rollout value the server accepted per flag, so a failed save can roll the slider back.
  const savedRollout = useRef<Record<string, number>>({});
  const rolloutTimers = useRef<Record<string, ReturnType<typeof setTimeout>>>({});
  // Latest slider move per flag: a failed save rolls back only if no newer move exists,
  // and a move still waiting when the page closes is saved instead of dropped.
  const rolloutSeq = useRef<Record<string, number>>({});
  const pendingRollout = useRef<Record<string, () => void>>({});

  /* load flags */
  const loadFlags = useCallback(() => {
    setLoading(true);
    setFlagsError(false);
    apiRequest<FeatureFlag[]>('/v1/admin/flags')
      .then(data => {
        setFlags(data);
        savedRollout.current = Object.fromEntries(data.map(f => [f.id, f.rolloutPercentage]));
      })
      .catch(() => setFlagsError(true))
      .finally(() => setLoading(false));
  }, []);

  const loadFreeContent = useCallback(() => {
    setFreeContentLoading(true);
    setFreeContentError(false);
    apiRequest<FreeTierContentResponse>('/v1/admin/free-tier/content')
      .then(setFreeContent)
      .catch(() => setFreeContentError(true))
      .finally(() => setFreeContentLoading(false));
  }, []);

  useEffect(() => {
    analytics.track('admin_free_tier_viewed');
    loadFlags();
    loadFreeContent();
  }, [loadFlags, loadFreeContent]);

  useEffect(() => {
    const timers = rolloutTimers.current;
    const pending = pendingRollout.current;
    return () => {
      Object.values(timers).forEach(clearTimeout);
      Object.values(pending).forEach(save => save());
    };
  }, []);

  /* toggle flag on/off */
  const toggleFlag = async (flag: FeatureFlag) => {
    setToggling(flag.id);
    try {
      const endpoint = flag.enabled ? 'deactivate' : 'activate';
      await apiRequest(`/v1/admin/flags/${flag.id}/${endpoint}`, { method: 'POST' });
      setFlags(prev => prev.map(f => f.id === flag.id ? { ...f, enabled: !f.enabled } : f));
      analytics.track('admin_flag_toggled', { flagId: flag.id, enabled: !flag.enabled });
    } catch {
      toast.error(`Could not ${flag.enabled ? 'disable' : 'enable'} "${flag.name}". Nothing was changed.`);
    }
    setToggling(null);
  };

  /* update rollout % */
  const updateRollout = async (flagId: string, flagName: string, pct: number, seq: number) => {
    try {
      await apiRequest(`/v1/admin/flags/${flagId}`, {
        method: 'PUT',
        body: JSON.stringify({ rolloutPercentage: pct }),
      });
      savedRollout.current[flagId] = pct;
    } catch {
      if (rolloutSeq.current[flagId] !== seq) return;
      const previous = savedRollout.current[flagId];
      if (previous !== undefined) {
        setFlags(prev => prev.map(f => f.id === flagId ? { ...f, rolloutPercentage: previous } : f));
      }
      toast.error(`Could not save the rollout for "${flagName}". It is back to the last saved value.`);
    }
  };

  const changeRollout = (flag: FeatureFlag, pct: number) => {
    setFlags(prev => prev.map(f => f.id === flag.id ? { ...f, rolloutPercentage: pct } : f));
    clearTimeout(rolloutTimers.current[flag.id]);
    const seq = (rolloutSeq.current[flag.id] ?? 0) + 1;
    rolloutSeq.current[flag.id] = seq;
    const save = () => {
      delete pendingRollout.current[flag.id];
      void updateRollout(flag.id, flag.name, pct, seq);
    };
    pendingRollout.current[flag.id] = save;
    rolloutTimers.current[flag.id] = setTimeout(save, ROLLOUT_SAVE_DELAY_MS);
  };

  const updateFeaturedSelection = (
    professionId: string,
    kind: 'writing' | 'speaking',
    value: string,
  ) => {
    setFreeContent(previous => previous ? {
      ...previous,
      professions: previous.professions.map(profession => profession.professionId === professionId
        ? kind === 'writing'
          ? { ...profession, selectedWritingScenarioId: value || null }
          : { ...profession, selectedSpeakingCardId: value || null }
        : profession),
    } : previous);
  };

  const saveFeaturedContent = async () => {
    if (!freeContent) return;
    setFreeContentSaving(true);
    try {
      const saved = await apiRequest<FreeTierContentResponse>('/v1/admin/free-tier/content', {
        method: 'PUT',
        body: JSON.stringify({
          writingScenarioByProfession: Object.fromEntries(
            freeContent.professions.map(profession => [profession.professionId, profession.selectedWritingScenarioId]),
          ),
          speakingCardByProfession: Object.fromEntries(
            freeContent.professions.map(profession => [profession.professionId, profession.selectedSpeakingCardId]),
          ),
        }),
      });
      setFreeContent(saved);
    } catch {
      toast.error('Could not save the featured content. Your selections are kept here, so you can try again.');
    } finally {
      setFreeContentSaving(false);
    }
  };

  /* filter + search */
  const filtered = flags
    .filter(f => !filterType || normalizeFlagType(f.flagType) === filterType)
    .filter(f => !search || toSearchableText(f.name).includes(search.toLowerCase()) || toSearchableText(f.key).includes(search.toLowerCase()));

  const flagTypes = Array.from(new Set(flags.map(f => normalizeFlagType(f.flagType))));

  /* counts */
  const enabledCount = flags.filter(f => f.enabled).length;

  const breadcrumbs = [
    { label: 'Admin', href: '/admin' },
    { label: 'Free Tier Strategy' },
  ];
  const description = 'Feature access for free-tier and premium learners.';

  /* ── render ────────────────────────────────── */
  if (loading) {
    return (
      <AdminTableLayout
        title="Free Tier Strategy"
        description={description}
        breadcrumbs={breadcrumbs}
        banner={
          <KpiStrip>
            {[0, 1].map((i) => (
              <Skeleton key={i} className="h-24" variant="bare" />
            ))}
          </KpiStrip>
        }
      >
        <div className="space-y-3 p-4">
          {[0, 1, 2, 3].map((i) => (
            <Skeleton key={i} className="h-28" variant="bare" />
          ))}
        </div>
      </AdminTableLayout>
    );
  }

  // Tabs: Featured (free Writing/Speaking picks) and Flags (on/off and rollout). All state,
  // loading and handlers stay in this one component; the panels below only group the JSX.
  const featuredPanel = (
    <Card>
      <CardContent className="space-y-4 p-4 pt-4">
        <div className="flex items-center gap-1">
          <h2 className="text-sm font-semibold text-admin-fg-strong">Featured activities</h2>
          <InfoTip label="About featured activities">
            One published Writing case note and one published Speaking card per profession. Left blank, the first eligible item is used.
          </InfoTip>
        </div>
        {freeContentLoading ? (
          <Skeleton className="h-32" variant="bare" />
        ) : freeContentError ? (
          <InlineAlert
            variant="error"
            title="Featured activities could not be loaded"
            action={<Button variant="secondary" size="sm" onClick={loadFreeContent}>Retry</Button>}
          >
            The saved selections were not changed.
          </InlineAlert>
        ) : !freeContent || freeContent.professions.length === 0 ? (
          <p className="text-sm text-admin-fg-muted">No professions or published activities available.</p>
        ) : (
          <div className="space-y-3">
            {freeContent.professions.map(profession => (
              <div key={profession.professionId} className="grid gap-3 rounded-admin-sm border border-admin-border p-3 lg:grid-cols-2">
                <div className="lg:col-span-2">
                  <p className="text-sm font-medium text-admin-fg-strong">{profession.professionLabel}</p>
                  <p className="text-2xs uppercase tracking-wider text-admin-fg-muted">{profession.professionId}</p>
                </div>
                <label className="text-xs text-admin-fg-muted">
                  Free Writing case note
                  <select
                    value={profession.selectedWritingScenarioId ?? ''}
                    onChange={event => updateFeaturedSelection(profession.professionId, 'writing', event.target.value)}
                    className="mt-1 w-full rounded-admin-sm border border-admin-border bg-admin-bg-subtle px-2 py-2 text-sm text-admin-fg-default"
                  >
                    <option value="">Auto: first eligible</option>
                    {profession.writingItems.map(item => (
                      <option key={item.id} value={item.id}>{item.title}</option>
                    ))}
                  </select>
                  <span className="mt-1 block text-2xs text-admin-fg-muted">
                    Resolved: {profession.writingItems.find(item => item.id === profession.resolvedWritingScenarioId)?.title ?? 'None'}
                  </span>
                </label>
                <label className="text-xs text-admin-fg-muted">
                  Free Speaking card
                  <select
                    value={profession.selectedSpeakingCardId ?? ''}
                    onChange={event => updateFeaturedSelection(profession.professionId, 'speaking', event.target.value)}
                    className="mt-1 w-full rounded-admin-sm border border-admin-border bg-admin-bg-subtle px-2 py-2 text-sm text-admin-fg-default"
                  >
                    <option value="">Auto: first eligible</option>
                    {profession.speakingItems.map(item => (
                      <option key={item.id} value={item.id}>{item.title}</option>
                    ))}
                  </select>
                  <span className="mt-1 block text-2xs text-admin-fg-muted">
                    Resolved: {profession.speakingItems.find(item => item.id === profession.resolvedSpeakingCardId)?.title ?? 'None'}
                  </span>
                </label>
              </div>
            ))}
          </div>
        )}
      </CardContent>
    </Card>
  );

  const flagsPanel = (
    <div className="space-y-4">
      <Card surface="tinted-warning">
        <CardContent className="p-4 pt-4 text-sm text-admin-fg-default">
          Toggles and rollout changes apply immediately.
        </CardContent>
      </Card>

      {flagsError ? (
        <InlineAlert
          variant="error"
          title="Feature flags could not be loaded"
          action={<Button variant="secondary" size="sm" onClick={loadFlags}>Retry</Button>}
        >
          No flag was changed.
        </InlineAlert>
      ) : null}

      {/* search + filters */}
      <div className="flex flex-col gap-3 sm:flex-row">
        <div className="relative flex-1">
          <Search
            className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-admin-fg-muted"
            aria-hidden="true"
          />
          <Input
            type="text"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            placeholder="Search flags…"
            aria-label="Search flags"
            className="pl-9"
          />
        </div>
        <div className="flex flex-wrap gap-2">
          <Button
            variant={!filterType ? 'primary' : 'secondary'}
            size="sm"
            onClick={() => setFilterType(null)}
          >
            All
          </Button>
          {flagTypes.map((t) => (
            <Button
              key={t}
              variant={filterType === t.toLowerCase() ? 'primary' : 'secondary'}
              size="sm"
              onClick={() =>
                setFilterType(filterType === t.toLowerCase() ? null : t.toLowerCase())
              }
              className="capitalize"
            >
              {t}
            </Button>
          ))}
        </div>
      </div>

      {/* flags list */}
      {flagsError ? null : filtered.length === 0 ? (
        <EmptyState illustration={<Tag />} title="No flags match" size="sm" />
      ) : (
        <div className="space-y-3">
          {filtered.map((flag) => {
            const flagType = normalizeFlagType(flag.flagType);
            return (
              <Card key={flag.id}>
                <CardContent className="p-4 pt-4">
                  <div className="mb-3 flex items-start justify-between gap-4">
                    <div className="min-w-0 flex-1">
                      <div className="mb-1 flex items-center gap-2">
                        <span className="text-sm font-medium text-admin-fg-strong">
                          {flag.name}
                        </span>
                        <Badge
                          variant="default"
                          intensity="tinted"
                          size="sm"
                          className="capitalize"
                        >
                          {flagType}
                        </Badge>
                      </div>
                      <p className="truncate text-xs text-admin-fg-muted">
                        {flag.description || flag.key}
                      </p>
                    </div>
                    <button
                      type="button"
                      onClick={() => toggleFlag(flag)}
                      disabled={toggling === flag.id}
                      className={cn(
                        'touch-expand shrink-0 rounded-admin-sm focus-visible:outline-none focus-visible:ring-2',
                        'focus-visible:ring-[var(--admin-primary)] focus-visible:ring-offset-2',
                        'focus-visible:ring-offset-[var(--admin-bg-surface)]',
                      )}
                      aria-label={flag.enabled ? 'Disable flag' : 'Enable flag'}
                    >
                      {flag.enabled ? (
                        <ToggleRight className="h-7 w-7 text-[var(--admin-success)]" />
                      ) : (
                        <ToggleLeft className="h-7 w-7 text-admin-fg-muted" />
                      )}
                    </button>
                  </div>

                  {/* rollout */}
                  <div className="flex items-center gap-2 border-t border-admin-border pt-3 sm:max-w-sm">
                    <Percent
                      className="h-3.5 w-3.5 shrink-0 text-admin-fg-muted"
                      aria-hidden="true"
                    />
                    <div className="flex-1">
                      <p className="mb-1 text-3xs uppercase tracking-wider text-admin-fg-muted">
                        Rollout %
                      </p>
                      <input
                        type="range"
                        min={0}
                        max={100}
                        value={flag.rolloutPercentage}
                        onChange={(e) => changeRollout(flag, Number(e.target.value))}
                        className="h-1.5 w-full accent-[var(--admin-primary)]"
                        aria-label={`Rollout percentage for ${flag.name}`}
                      />
                      <span className="text-3xs text-admin-fg-muted">
                        {flag.rolloutPercentage}%
                      </span>
                    </div>
                  </div>
                </CardContent>
              </Card>
            );
          })}
        </div>
      )}
    </div>
  );

  const tabs: HubTab[] = [
    { id: 'featured', label: 'Featured', render: () => featuredPanel },
    { id: 'flags', label: 'Flags', render: () => flagsPanel },
  ];

  return (
    <AdminTableLayout
      title="Free Tier Strategy"
      description={description}
      breadcrumbs={breadcrumbs}
      banner={
        <KpiStrip>
          <KpiTile
            label="Total Flags"
            value={flagsError ? 'Unavailable' : flags.length}
            icon={<Layers className="h-4 w-4" />}
            tone="primary"
          />
          <KpiTile
            label="Active"
            value={flagsError ? 'Unavailable' : enabledCount}
            icon={<CheckCircle2 className="h-4 w-4" />}
            tone="success"
          />
        </KpiStrip>
      }
      footer={
        onFlagsTab ? undefined : (
          <div className="sticky bottom-0 -mx-4 border-t border-admin-border bg-admin-bg-surface/95 px-4 py-4 backdrop-blur">
            <div className="mx-auto flex max-w-5xl items-center justify-end gap-3">
              <Button variant="primary" onClick={saveFeaturedContent} disabled={!freeContent || freeContentSaving}>
                {freeContentSaving ? 'Saving…' : 'Save featured content'}
              </Button>
            </div>
          </div>
        )
      }
    >
      <div className="p-4">
        <HubTabs tabs={tabs} param="tab" />
      </div>
    </AdminTableLayout>
  );
}

export default function FreeTierStrategyPage() {
  // HubTabs and useSearchParams read the ?tab= deep link, which needs a Suspense boundary.
  return (
    <Suspense fallback={null}>
      <FreeTierStrategyPageInner />
    </Suspense>
  );
}
