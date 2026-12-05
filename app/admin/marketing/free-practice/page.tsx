'use client';

import { useCallback, useEffect, useState } from 'react';
import { Download, Gift, Pause, Play, Plus, RefreshCw, Rocket, Square } from 'lucide-react';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { PageHeader } from '@/components/admin/ui/page-header';
import { InlineAlert } from '@/components/ui/alert';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import {
  endFreePracticeCampaign,
  exportFreePracticeCsv,
  fetchFreePracticeCampaign,
  fetchFreePracticeOverview,
  pauseFreePracticeCampaign,
  removeFreePracticeCohortPolicy,
  removeFreePracticeExclusion,
  resumeFreePracticeCampaign,
  rollbackFreePracticePolicy,
  type FreePracticeCampaignDetail,
  type FreePracticeCohort,
  type FreePracticeOverview,
} from '@/lib/api/admin-free-practice';
import { ActivationDialog, ConfirmDialog, CreateCampaignDialog, PolicyDialog, type PolicyDialogBase } from './_components/campaign-dialogs';
import {
  AccountAuditPanel,
  AuditPanel,
  CommercialPanel,
  DiagnosticsPanel,
  ExclusionsPanel,
  LedgerPanel,
  PaidTrainingPanel,
  PolicyPanel,
  SelfCheckPanel,
  WavesPanel,
} from './_components/campaign-panels';
import {
  audienceLabel,
  cohortLabel,
  downloadTextFile,
  errorMessage,
  formatBoth,
  formatUtc,
  periodLabel,
  stateLabel,
  stateVariant,
} from './_components/format';

type ConfirmKind =
  | { kind: 'pause' }
  | { kind: 'resume' }
  | { kind: 'end' }
  | { kind: 'rollback'; version: number }
  | { kind: 'removeCohort'; cohort: 'NEW' | 'EXISTING' }
  | { kind: 'unblock'; userId: string; label: string };

function confirmCopy(confirm: ConfirmKind, name: string): { title: string; body: string; action: string; destructive: boolean } {
  switch (confirm.kind) {
    case 'pause':
      return {
        title: `Pause "${name}"?`,
        body:
          'Free practice stops for new attempts straight away. Attempts already started carry on, and paid access and credits are untouched. Pause is reversible: Resume brings back exactly the same audience, the same usage and the same allowance windows, and mints no new credits.',
        action: 'Pause',
        destructive: false,
      };
    case 'resume':
      return {
        title: `Resume "${name}"?`,
        body: 'Free practice opens again for the same audience. Nobody receives a fresh batch: every learner keeps their own usage and window.',
        action: 'Resume',
        destructive: false,
      };
    case 'end':
      return {
        title: `End "${name}"?`,
        body:
          'This is final for this campaign. Free practice stops, no learner can be added and it cannot be switched back on. Attempts already started carry on and paid access is untouched. To run free practice again, create a new campaign and choose its audience.',
        action: 'End the campaign',
        destructive: true,
      };
    case 'removeCohort':
      return {
        title: `Remove the separate allowance for ${cohortLabel(confirm.cohort).toLowerCase()}?`,
        body:
          'Those learners use the campaign default allowance from their next window. A window they already have open keeps the allowance it started under, and nothing already used is changed. The history keeps the removed version.',
        action: 'Remove the separate allowance',
        destructive: false,
      };
    case 'unblock':
      return {
        title: `Remove the block on ${confirm.label}?`,
        body:
          'This learner can use free practice from this campaign again straight away, under their own usage and window. Nothing is sent to them. The change is kept in the audit trail.',
        action: 'Remove the block',
        destructive: false,
      };
    default:
      return {
        title: `Roll back to policy version ${confirm.version}?`,
        body:
          'Saves a NEW version that copies that version\'s credits and window for the same cohort. It applies to new windows only: no window already open is changed. The history keeps both.',
        action: 'Roll back',
        destructive: false,
      };
  }
}

export default function AdminFreePracticeCampaignPage() {
  const { user } = useAuth();
  const canRead = hasPermission(user?.adminPermissions, AdminPermission.BillingRead);
  const canWrite = hasPermission(user?.adminPermissions, AdminPermission.SystemAdmin);

  const [overview, setOverview] = useState<FreePracticeOverview | null>(null);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [detail, setDetail] = useState<FreePracticeCampaignDetail | null>(null);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [createOpen, setCreateOpen] = useState(false);
  const [activateOpen, setActivateOpen] = useState(false);
  const [policyOpen, setPolicyOpen] = useState(false);
  const [policyCohort, setPolicyCohort] = useState<FreePracticeCohort>('BOTH');
  const [confirm, setConfirm] = useState<ConfirmKind | null>(null);

  const loadOverview = useCallback(async (preferId?: string | null) => {
    try {
      const next = await fetchFreePracticeOverview();
      setOverview(next);
      setSelectedId((current) => {
        const wanted = preferId ?? current;
        if (wanted && next.campaigns.some((c) => c.id === wanted)) return wanted;
        return next.activeCampaignId ?? next.campaigns[0]?.id ?? null;
      });
      return next;
    } catch (err) {
      console.error(err);
      setError(errorMessage(err, 'The campaigns could not be loaded.'));
      return null;
    }
  }, []);

  const loadDetail = useCallback(async (id: string) => {
    try {
      setDetail(await fetchFreePracticeCampaign(id));
    } catch (err) {
      console.error(err);
      setError(errorMessage(err, 'The campaign could not be loaded.'));
    }
  }, []);

  const refresh = useCallback(async () => {
    setLoading(true);
    setError(null);
    await loadOverview();
    setLoading(false);
  }, [loadOverview]);

  useEffect(() => {
    if (canRead) void refresh();
  }, [canRead, refresh]);

  useEffect(() => {
    if (canRead && selectedId) void loadDetail(selectedId);
    else setDetail(null);
  }, [canRead, selectedId, loadDetail]);

  /** A write came back with the refreshed campaign: show it, and refresh the list around it. */
  const applied = async (next: FreePracticeCampaignDetail, message: string) => {
    setDetail(next);
    setSelectedId(next.campaign.id);
    setNotice(message);
    setError(null);
    await loadOverview(next.campaign.id);
  };

  const runConfirmed = async () => {
    if (!confirm || !detail) return;
    const id = detail.campaign.id;
    setBusy(true);
    setError(null);
    try {
      switch (confirm.kind) {
        case 'pause':
          await applied(await pauseFreePracticeCampaign(id), 'The campaign is paused. Nothing was reset: resume restores the same audience, usage and windows.');
          break;
        case 'resume':
          await applied(await resumeFreePracticeCampaign(id), 'The campaign is active again for the same audience.');
          break;
        case 'removeCohort':
          await applied(
            await removeFreePracticeCohortPolicy(id, confirm.cohort, null),
            `${cohortLabel(confirm.cohort)} use the campaign default from their next window.`,
          );
          break;
        case 'unblock':
          await applied(await removeFreePracticeExclusion(id, confirm.userId), 'The block is removed. The learner can use the campaign again.');
          break;
        case 'end':
          await applied(await endFreePracticeCampaign(id), 'The campaign has ended.');
          break;
        default:
          await applied(await rollbackFreePracticePolicy(id, confirm.version, null), `Saved a new version copying version ${confirm.version}.`);
      }
      setConfirm(null);
    } catch (err) {
      console.error(err);
      setError(errorMessage(err, 'The change could not be applied.'));
      setConfirm(null);
    } finally {
      setBusy(false);
    }
  };

  const exportCsv = async () => {
    if (!detail) return;
    setBusy(true);
    setError(null);
    try {
      const file = await exportFreePracticeCsv(detail.campaign.id);
      downloadTextFile(file.fileName, file.csv);
    } catch (err) {
      console.error(err);
      setError(errorMessage(err, 'The export could not be created.'));
    } finally {
      setBusy(false);
    }
  };

  if (!canRead) {
    return (
      <AdminPageShell>
        <PageHeader title="Free practice campaign" description="You do not have permission to view this page." />
      </AdminPageShell>
    );
  }

  const campaign = detail?.campaign ?? null;
  const copy = confirm && campaign ? confirmCopy(confirm, campaign.name) : null;

  // What the allowance dialog starts from: the cohort's own newest live policy, or (for a cohort with none yet) the default it falls back to.
  const policyBase: PolicyDialogBase | null = detail
    ? (() => {
        const own = detail.policies.find((p) => p.cohort === policyCohort && p.isCurrent && !p.retired);
        const fallback = detail.policies.find((p) => p.cohort === 'BOTH' && p.isCurrent) ?? detail.policies[0];
        const source = own ?? fallback;
        return source
          ? { allowance: source.allowance, period: source.period, windowHours: source.windowHours, hasOwnPolicy: own !== undefined }
          : null;
      })()
    : null;

  return (
    <AdminPageShell>
      <PageHeader
        title="Free practice campaign"
        description="The single control surface for every free practice campaign. One shared pool of free credits across Listening, Reading, Writing and Speaking, taken before any paid balance. Candidates never see a number."
        actions={
          <div className="flex flex-wrap gap-2">
            <Button variant="outline" startIcon={<RefreshCw className="h-4 w-4" aria-hidden="true" />} onClick={() => void refresh()} loading={loading}>
              Refresh
            </Button>
            {canWrite ? (
              <Button startIcon={<Plus className="h-4 w-4" aria-hidden="true" />} onClick={() => setCreateOpen(true)} disabled={!overview}>
                New campaign
              </Button>
            ) : null}
          </div>
        }
      />

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      {notice ? <InlineAlert variant="success">{notice}</InlineAlert> : null}
      {!canWrite ? <InlineAlert variant="info">Only a system administrator can create or change a campaign.</InlineAlert> : null}

      {overview ? (
        <section className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-5" aria-labelledby="free-practice-campaigns">
          <div className="flex items-center gap-2">
            <Gift className="h-5 w-5 text-admin-primary" aria-hidden="true" />
            <h2 id="free-practice-campaigns" className="text-lg font-semibold text-admin-fg-default">
              Campaigns
            </h2>
          </div>
          <p className="mt-1 text-xs text-admin-fg-muted">
            One campaign is active at a time. A campaign has its own audience, credits, schedule and ledger; ending it is final and a
            new campaign starts a fresh audience decision.
          </p>
          {overview.campaigns.length === 0 ? (
            <p className="mt-3 text-sm text-admin-fg-muted">No campaign has been created yet.</p>
          ) : (
            <ul className="mt-3 grid grid-cols-1 gap-3 lg:grid-cols-2">
              {overview.campaigns.map((c) => (
                <li key={c.id}>
                  <button
                    type="button"
                    onClick={() => setSelectedId(c.id)}
                    aria-pressed={c.id === selectedId}
                    className={`w-full rounded-admin-lg border p-4 text-left transition-colors ${
                      c.id === selectedId ? 'border-admin-primary bg-admin-bg-subtle' : 'border-admin-border hover:bg-admin-bg-subtle'
                    }`}
                  >
                    <span className="flex flex-wrap items-center gap-2">
                      <span className="font-medium text-admin-fg-default">{c.name}</span>
                      <Badge variant={stateVariant(c.state)}>{stateLabel(c.state)}</Badge>
                    </span>
                    <span className="mt-1 block text-xs text-admin-fg-muted">
                      {audienceLabel(c.audienceChoice)} · {c.allowance} credits / {periodLabel(c.period, c.windowHours)}
                      {c.cohortPolicies > 0 ? ` (+ ${c.cohortPolicies} cohort ${c.cohortPolicies === 1 ? 'allowance' : 'allowances'})` : ''} · {c.enrolled} enrolled
                    </span>
                    <span className="mt-0.5 block text-xs text-admin-fg-muted">
                      {c.activatedAt ? `Activated ${formatBoth(c.activatedAt)}` : c.scheduledStartAt ? `Opens ${formatBoth(c.scheduledStartAt)}` : `Created ${formatBoth(c.createdAt)}`}
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          )}
        </section>
      ) : loading ? (
        <p className="text-sm text-admin-fg-muted">Loading the campaigns...</p>
      ) : null}

      {overview && campaign && detail ? (
        <>
          <section className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-5" aria-labelledby="free-practice-status">
            <div className="flex flex-wrap items-start justify-between gap-4">
              <div className="space-y-2">
                <div className="flex flex-wrap items-center gap-2">
                  <h2 id="free-practice-status" className="text-lg font-semibold text-admin-fg-default">
                    {campaign.name}
                  </h2>
                  <Badge variant={stateVariant(campaign.state)}>{stateLabel(campaign.state)}</Badge>
                </div>
                <p className="max-w-3xl text-sm text-admin-fg-muted">
                  Audience: <span className="font-medium text-admin-fg-default">{audienceLabel(campaign.audienceChoice)}</span>
                  {campaign.audienceChoice === 'FIRST_ALL' ? '' : '. Fixed once the campaign is active.'}
                </p>
                <dl className="grid grid-cols-1 gap-x-8 gap-y-1 text-xs text-admin-fg-muted sm:grid-cols-2">
                  <div>
                    Activation time (audience cut-off): <span className="text-admin-fg-default">{formatBoth(campaign.activatedAt ?? campaign.scheduledStartAt)}</span>
                  </div>
                  <div>
                    Scheduled end: <span className="text-admin-fg-default">{campaign.scheduledEndAt ? formatBoth(campaign.scheduledEndAt) : 'none'}</span>
                  </div>
                  <div>
                    Wave: <span className="break-all text-admin-fg-default">{campaign.waveId ?? '-'}</span>
                  </div>
                  <div>
                    Campaign id: <span className="break-all text-admin-fg-default">{campaign.id}</span>
                  </div>
                  {campaign.pausedAt && campaign.state === 'paused' ? (
                    <div>
                      Paused: <span className="text-admin-fg-default">{formatBoth(campaign.pausedAt)}</span>
                    </div>
                  ) : null}
                  {campaign.endedAt ? (
                    <div>
                      Ended: <span className="text-admin-fg-default">{formatBoth(campaign.endedAt)}</span>
                    </div>
                  ) : null}
                </dl>
              </div>

              <div className="flex flex-wrap gap-2">
                <Button variant="outline" startIcon={<Download className="h-4 w-4" aria-hidden="true" />} onClick={() => void exportCsv()} disabled={busy}>
                  Export CSV
                </Button>
                {canWrite && (campaign.state === 'draft' || campaign.state === 'scheduled') ? (
                  <Button startIcon={<Rocket className="h-4 w-4" aria-hidden="true" />} onClick={() => setActivateOpen(true)} disabled={busy}>
                    Review &amp; activate
                  </Button>
                ) : null}
                {canWrite && campaign.state === 'active' ? (
                  <Button variant="outline" startIcon={<Pause className="h-4 w-4" aria-hidden="true" />} onClick={() => setConfirm({ kind: 'pause' })} disabled={busy}>
                    Pause
                  </Button>
                ) : null}
                {canWrite && campaign.state === 'paused' ? (
                  <Button startIcon={<Play className="h-4 w-4" aria-hidden="true" />} onClick={() => setConfirm({ kind: 'resume' })} disabled={busy}>
                    Resume
                  </Button>
                ) : null}
                {canWrite && campaign.state !== 'ended' ? (
                  <Button variant="destructive" startIcon={<Square className="h-4 w-4" aria-hidden="true" />} onClick={() => setConfirm({ kind: 'end' })} disabled={busy}>
                    End
                  </Button>
                ) : null}
              </div>
            </div>
          </section>

          <PolicyPanel
            detail={detail}
            overview={overview}
            canWrite={canWrite}
            onEdit={(cohort) => {
              setPolicyCohort(cohort);
              setPolicyOpen(true);
            }}
            onRollback={(version) => setConfirm({ kind: 'rollback', version })}
            onRemoveCohort={(cohort) => setConfirm({ kind: 'removeCohort', cohort })}
          />
          <ExclusionsPanel
            detail={detail}
            canWrite={canWrite}
            onChanged={(next, message) => void applied(next, message)}
            onRemove={(row) => setConfirm({ kind: 'unblock', userId: row.userId, label: row.email ?? row.userId })}
          />
          <PaidTrainingPanel />
          <DiagnosticsPanel diag={detail.diagnostics} />
          <CommercialPanel commercial={detail.commercial} />
          <LedgerPanel campaignId={campaign.id} />
          <WavesPanel waves={detail.waves} />
          <AuditPanel audit={detail.audit} />
        </>
      ) : null}

      {overview ? <AccountAuditPanel /> : null}
      {overview ? <SelfCheckPanel /> : null}
      {overview ? <p className="text-xs text-admin-fg-muted">Server time {formatUtc(overview.serverNowUtc)}.</p> : null}

      {overview ? (
        <CreateCampaignDialog
          open={createOpen}
          overview={overview}
          onClose={() => setCreateOpen(false)}
          onCreated={(created) => {
            setCreateOpen(false);
            void applied(created, 'The draft campaign was created. Review it, then activate it when you are ready.');
          }}
        />
      ) : null}

      {overview && campaign ? (
        <>
          <ActivationDialog
            open={activateOpen}
            campaign={campaign}
            onClose={() => setActivateOpen(false)}
            onActivated={(activated) => {
              setActivateOpen(false);
              void applied(activated, activated.campaign.state === 'scheduled' ? 'The campaign is scheduled.' : 'The campaign is active.');
            }}
          />
          {policyBase ? (
            <PolicyDialog
              open={policyOpen}
              campaign={campaign}
              overview={overview}
              cohort={policyCohort}
              base={policyBase}
              onClose={() => setPolicyOpen(false)}
              onSaved={(saved) => {
                setPolicyOpen(false);
                void applied(saved, 'Saved as a new policy version. It applies to new windows; windows already open were not changed.');
              }}
            />
          ) : null}
        </>
      ) : null}

      <ConfirmDialog
        open={confirm !== null && copy !== null}
        title={copy?.title ?? ''}
        body={copy?.body ?? ''}
        actionLabel={copy?.action ?? ''}
        destructive={copy?.destructive}
        busy={busy}
        onCancel={() => setConfirm(null)}
        onConfirm={() => void runConfirmed()}
      />
    </AdminPageShell>
  );
}
