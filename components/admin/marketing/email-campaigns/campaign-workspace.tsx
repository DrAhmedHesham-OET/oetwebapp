'use client';

import { Suspense, useCallback, useEffect, useState } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { ArrowLeft, Copy, Mail, Save, Send, Trash2 } from 'lucide-react';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { PageHeader } from '@/components/admin/ui/page-header';
import { BillingConfirmDialog } from '@/components/admin/billing/confirm-dialog';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import {
  createEmailCampaign,
  deleteEmailCampaign,
  duplicateEmailCampaign,
  fetchEmailCampaign,
  fetchEmailCampaignCoupons,
  fetchEmailCampaignDestinations,
  updateEmailCampaign,
  type EmailCampaignCouponOption,
  type EmailCampaignDestinations,
  type EmailCampaignDetail,
  type EmailCampaignReadiness,
  type EmailCampaignView,
} from '@/lib/api/admin-email-campaigns';
import { AudienceCard } from './audience-card';
import { CampaignFields } from './campaign-fields';
import { PreviewPane, IssueList } from './preview-pane';
import { ReadinessPanel } from './readiness-panel';
import { RecipientLog } from './recipient-log';
import { ReviewSendDialog } from './review-send-dialog';
import { RoundsTable } from './rounds-table';
import {
  LIST_PATH,
  emptyForm,
  errorMessage,
  formFromView,
  formatLondon,
  inputSignature,
  statusLabel,
  statusTone,
  toInput,
  type CampaignForm,
} from './shared';
import { TestSendPanel } from './test-send-panel';
import { useEmailCampaignReadiness } from './use-readiness';

const POLL_MS = 10_000;
const DEFAULT_IMAGE_MAX_KB = 2048;

const BREADCRUMB_ROOT = [
  { label: 'Admin', href: '/admin' },
  { label: 'Marketing', href: '/admin/marketing-analytics' },
  { label: 'Email campaigns', href: LIST_PATH },
];

function NoAccess() {
  return (
    <AdminPageShell>
      <EmptyState
        variant="error"
        size="md"
        title="Email campaigns need the notifications permission"
        description="Ask a system administrator to give your account the notifications permission."
      />
    </AdminPageShell>
  );
}

/**
 * The editor of one campaign (or a new one). Everything the owner does for a campaign is on this page: write it, see it, test it,
 * review a send round, watch the history. The form lives here so it survives switching tabs; Save is explicit.
 */
function CampaignEditor({
  initialDetail,
  readiness,
  readinessLoading,
  readinessError,
  onReloadReadiness,
  canSend,
}: {
  initialDetail: EmailCampaignDetail | null;
  readiness: EmailCampaignReadiness | null;
  readinessLoading: boolean;
  readinessError: string | null;
  onReloadReadiness: () => void;
  canSend: boolean;
}) {
  const router = useRouter();
  const campaignId = initialDetail?.campaign.id ?? null;

  const [detail, setDetail] = useState<EmailCampaignDetail | null>(initialDetail);
  const [seed] = useState<CampaignForm>(() =>
    initialDetail ? formFromView(initialDetail.campaign) : emptyForm(readiness?.defaultAudience ?? 'all_registered'),
  );
  const [form, setForm] = useState<CampaignForm>(seed);
  const [baseline, setBaseline] = useState<CampaignForm>(seed);
  const [saving, setSaving] = useState(false);
  const [saveError, setSaveError] = useState<string | null>(null);
  const [refreshError, setRefreshError] = useState<string | null>(null);

  const [coupons, setCoupons] = useState<EmailCampaignCouponOption[]>([]);
  const [destinations, setDestinations] = useState<EmailCampaignDestinations | null>(null);
  const [lookupError, setLookupError] = useState<string | null>(null);

  const [reviewOpen, setReviewOpen] = useState(false);
  const [deleteOpen, setDeleteOpen] = useState(false);
  const [acting, setActing] = useState<'duplicate' | 'delete' | null>(null);

  const campaign: EmailCampaignView | null = detail?.campaign ?? null;
  const rounds = detail?.rounds ?? [];
  const dirty = inputSignature(form) !== inputSignature(baseline);
  const hasActiveRound = rounds.some((round) => round.state === 'scheduled' || round.state === 'sending' || round.state === 'paused');

  // The discount codes and the approved pages the form chooses from.
  useEffect(() => {
    let cancelled = false;
    fetchEmailCampaignCoupons()
      .then((result) => {
        if (!cancelled) setCoupons(result);
      })
      .catch((err) => {
        if (!cancelled) setLookupError(errorMessage(err, 'The discount code list could not be loaded.'));
      });
    fetchEmailCampaignDestinations()
      .then((result) => {
        if (!cancelled) setDestinations(result);
      })
      .catch((err) => {
        if (!cancelled) setLookupError((current) => current ?? errorMessage(err, 'The page list could not be loaded.'));
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const refresh = useCallback(async () => {
    if (!campaignId) return;
    try {
      setDetail(await fetchEmailCampaign(campaignId));
      setRefreshError(null);
    } catch (err) {
      setRefreshError(errorMessage(err, 'The latest figures could not be loaded.'));
    }
  }, [campaignId]);

  // While a round is waiting, sending or paused, keep the history and totals current.
  useEffect(() => {
    if (!hasActiveRound || !campaignId) return;
    const timer = setInterval(() => {
      if (typeof document === 'undefined' || !document.hidden) void refresh();
    }, POLL_MS);
    return () => clearInterval(timer);
  }, [hasActiveRound, campaignId, refresh]);

  // A browser refresh or close with unsaved edits asks first.
  useEffect(() => {
    if (!dirty) return;
    const handler = (event: BeforeUnloadEvent) => {
      event.preventDefault();
      event.returnValue = '';
    };
    window.addEventListener('beforeunload', handler);
    return () => window.removeEventListener('beforeunload', handler);
  }, [dirty]);

  const patchForm = (patch: Partial<CampaignForm>) => setForm((current) => ({ ...current, ...patch }));

  const adoptCampaign = (view: EmailCampaignView) => setDetail((current) => (current ? { ...current, campaign: view } : current));

  const save = async () => {
    if (!form.name.trim()) {
      setSaveError('Give the campaign a name first. It is only for you.');
      return;
    }
    const submitted = form;
    setSaving(true);
    setSaveError(null);
    try {
      if (campaign) {
        const view = await updateEmailCampaign(campaign.id, toInput(submitted));
        adoptCampaign(view);
        setBaseline(formFromView(view));
        setForm((current) => (current === submitted ? formFromView(view) : current));
        toast.success('Saved.', { id: `email-campaign-save-${campaign.id}` });
        void refresh();
      } else {
        const view = await createEmailCampaign(toInput(submitted));
        toast.success('Campaign created. You can now add a poster, send a test and review a send.', { id: `email-campaign-save-${view.id}` });
        router.replace(`${LIST_PATH}/${encodeURIComponent(view.id)}`);
      }
    } catch (err) {
      setSaveError(errorMessage(err, 'The campaign could not be saved.'));
    } finally {
      setSaving(false);
    }
  };

  const onPosterChanged = (view: EmailCampaignView, removed: boolean) => {
    adoptCampaign(view);
    if (removed) {
      // Removing the poster also clears its description on the server.
      setForm((current) => ({ ...current, imageAltText: '' }));
      setBaseline((current) => ({ ...current, imageAltText: '' }));
    }
    void refresh();
  };

  const duplicate = async () => {
    if (!campaign) return;
    setActing('duplicate');
    try {
      const copy = await duplicateEmailCampaign(campaign.id);
      toast.success('Copied as a new draft. Change it, test it, then send.', { id: `email-campaign-duplicate-${campaign.id}` });
      router.push(`${LIST_PATH}/${encodeURIComponent(copy.id)}`);
    } catch (err) {
      toast.error(errorMessage(err, 'The campaign could not be duplicated.'), { id: 'email-campaign-action-error' });
    } finally {
      setActing(null);
    }
  };

  const remove = async () => {
    if (!campaign) return;
    setActing('delete');
    try {
      await deleteEmailCampaign(campaign.id);
      toast.success('Campaign deleted.', { id: `email-campaign-delete-${campaign.id}` });
      router.push(LIST_PATH);
    } catch (err) {
      toast.error(errorMessage(err, 'The campaign could not be deleted.'), { id: 'email-campaign-action-error' });
      setDeleteOpen(false);
    } finally {
      setActing(null);
    }
  };

  const reviewBlockedReason = !canSend
    ? 'Approving a send needs the system administrator permission.'
    : !campaign
      ? 'Save the campaign first.'
      : dirty
        ? 'Save your changes first: the review uses the saved version.'
        : null;

  const imageMaxKb = readiness?.imageMaxKb ?? DEFAULT_IMAGE_MAX_KB;

  const tabs: HubTab[] = [
    {
      id: 'write',
      label: 'Write and preview',
      render: () => (
        <div className="grid gap-5 lg:grid-cols-[minmax(0,1fr)_minmax(0,28rem)]">
          <CampaignFields
            form={form}
            onChange={patchForm}
            campaign={campaign}
            coupons={coupons}
            destinations={destinations}
            maxImageKb={imageMaxKb}
            disabled={saving}
            onPosterChanged={onPosterChanged}
          />
          <div className="space-y-5">
            <PreviewPane campaignId={campaign?.id ?? null} form={form} savedImageUrl={campaign?.imageUrl ?? null} />
            <TestSendPanel
              campaign={campaign}
              dirty={dirty}
              canWrite
              onSent={(view) => {
                adoptCampaign(view);
                void refresh();
              }}
            />
          </div>
        </div>
      ),
    },
    {
      id: 'send',
      label: 'Send and history',
      render: () =>
        campaign ? (
          <div className="space-y-5">
            <Card>
              <CardHeader>
                <CardTitle>Send a round</CardTitle>
                <Button
                  type="button"
                  startIcon={<Send className="h-4 w-4" />}
                  disabled={reviewBlockedReason !== null}
                  onClick={() => setReviewOpen(true)}
                >
                  Review and send
                </Button>
              </CardHeader>
              <CardContent className="space-y-3">
                <p className="text-sm text-admin-fg-muted">
                  A round sends to the next 100, 200, 300, a number you choose, or everyone remaining, and never to anyone this campaign already
                  reached. Sending again to people who already received it is a separate, explicitly confirmed choice. Nothing is sent until you
                  confirm the exact count on the review screen.
                </p>
                {reviewBlockedReason ? <p className="text-sm text-[var(--admin-warning)]">{reviewBlockedReason}</p> : null}
                <div className="space-y-1.5">
                  <h4 className="text-sm font-semibold text-admin-fg-strong">Checks on the saved version</h4>
                  <IssueList issues={detail?.issues ?? []} />
                </div>
              </CardContent>
            </Card>

            <AudienceCard
              campaignId={campaign.id}
              audienceMode={campaign.audienceMode}
              disabledReason={dirty ? 'Save your changes first: the count follows the saved audience.' : null}
            />

            <RoundsTable campaignId={campaign.id} rounds={rounds} canSend={canSend} onChanged={() => void refresh()} />

            <ReadinessPanel
              readiness={readiness}
              loading={readinessLoading}
              error={readinessError}
              onReload={onReloadReadiness}
              canConfigure={canSend}
            />
          </div>
        ) : (
          <p className="text-sm text-admin-fg-muted">Save the campaign first. Then you can test it, check the audience and send it from here.</p>
        ),
    },
    {
      id: 'recipients',
      label: 'Recipients',
      render: () =>
        campaign ? (
          <RecipientLog campaignId={campaign.id} rounds={rounds} />
        ) : (
          <p className="text-sm text-admin-fg-muted">The recipient log appears once a round has been approved.</p>
        ),
    },
  ];

  const headerActions = (
    <div className="flex flex-wrap items-center gap-2">
      {dirty ? (
        <Badge variant="warning">Unsaved changes</Badge>
      ) : campaign ? (
        <span className="text-xs text-admin-fg-muted">All changes saved</span>
      ) : null}
      <Button
        type="button"
        size="sm"
        startIcon={<Save className="h-4 w-4" />}
        loading={saving}
        loadingText="Saving..."
        disabled={!dirty && campaign !== null}
        onClick={() => void save()}
      >
        {campaign ? 'Save changes' : 'Create campaign'}
      </Button>
      {campaign ? (
        <>
          <Button
            type="button"
            size="sm"
            variant="secondary"
            startIcon={<Send className="h-4 w-4" />}
            disabled={reviewBlockedReason !== null}
            title={reviewBlockedReason ?? undefined}
            onClick={() => setReviewOpen(true)}
          >
            Review and send
          </Button>
          <Button
            type="button"
            size="sm"
            variant="outline"
            startIcon={<Copy className="h-4 w-4" />}
            loading={acting === 'duplicate'}
            disabled={acting !== null}
            onClick={() => void duplicate()}
          >
            Duplicate
          </Button>
          {rounds.length === 0 ? (
            <Button
              type="button"
              size="sm"
              variant="ghost"
              startIcon={<Trash2 className="h-4 w-4" />}
              disabled={acting !== null}
              onClick={() => setDeleteOpen(true)}
            >
              Delete
            </Button>
          ) : null}
        </>
      ) : null}
      <Button asChild variant="ghost" size="sm">
        <Link href={LIST_PATH}>
          <ArrowLeft className="mr-1.5 h-4 w-4" /> All campaigns
        </Link>
      </Button>
    </div>
  );

  return (
    <AdminPageShell>
      <PageHeader
        eyebrow="Marketing"
        title={campaign ? campaign.name : 'New email campaign'}
        description="Write. Upload. Preview. Select. Send. One reusable tool for announcements, offers and invitations. A real send needs a test of this exact version, the sending switch on, enough provider allowance and your confirmation of the exact count."
        icon={<Mail aria-hidden className="h-5 w-5" />}
        breadcrumbs={[...BREADCRUMB_ROOT, { label: campaign ? campaign.name : 'New' }]}
        actions={headerActions}
      />

      {campaign ? (
        <div className="flex flex-wrap items-center gap-x-3 gap-y-1 text-sm">
          <Badge variant={statusTone(campaign.status)}>{statusLabel(campaign.status)}</Badge>
          {campaign.isTemplate ? <Badge variant="info">Template</Badge> : null}
          <span className="text-admin-fg-muted">Content version {campaign.contentVersion}</span>
          <span className="text-admin-fg-muted">
            {campaign.testCurrent ? 'Tested at this version' : 'No test of this version yet'}
          </span>
          <span className="text-admin-fg-muted">
            Created by {campaign.createdByAdminName}; last changed {formatLondon(campaign.updatedAt)}
          </span>
        </div>
      ) : null}

      {saveError ? <InlineAlert variant="error">{saveError}</InlineAlert> : null}
      {lookupError ? <InlineAlert variant="warning">{lookupError} Reload the page to try again.</InlineAlert> : null}
      {refreshError ? <InlineAlert variant="warning">{refreshError}</InlineAlert> : null}

      <Suspense fallback={null}>
        <HubTabs tabs={tabs} param="tab" />
      </Suspense>

      {campaign ? (
        <ReviewSendDialog
          open={reviewOpen}
          campaignId={campaign.id}
          rounds={rounds}
          canSend={canSend}
          onClose={() => setReviewOpen(false)}
          onSent={() => {
            setReviewOpen(false);
            void refresh();
            router.replace(`${LIST_PATH}/${encodeURIComponent(campaign.id)}?tab=send`, { scroll: false });
          }}
        />
      ) : null}

      <BillingConfirmDialog
        open={deleteOpen}
        title="Delete this campaign?"
        description="A campaign that has never been sent is removed for good. One with send history cannot be deleted: duplicate it to reuse the content."
        confirmLabel="Delete campaign"
        variant="danger"
        loading={acting === 'delete'}
        onConfirm={() => void remove()}
        onCancel={() => setDeleteOpen(false)}
      />
    </AdminPageShell>
  );
}

/**
 * Admin > Marketing > Email campaigns > one campaign. Loads the campaign (or, for `new`, the sending defaults) and then hands over to the
 * editor, so the form always starts from what the server holds.
 */
export function CampaignWorkspace({ id }: { id: string }) {
  const isNew = id === 'new';
  const { user } = useAuth();
  const canRead = hasPermission(user?.adminPermissions, AdminPermission.Notifications);
  const canSend = hasPermission(user?.adminPermissions, AdminPermission.SystemAdmin);
  const { readiness, loading: readinessLoading, error: readinessError, reload } = useEmailCampaignReadiness();

  const [loaded, setLoaded] = useState<{ id: string; detail: EmailCampaignDetail } | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);

  useEffect(() => {
    if (isNew || !canRead) return;
    let cancelled = false;
    fetchEmailCampaign(id)
      .then((detail) => {
        if (cancelled) return;
        setLoaded({ id, detail });
        setLoadError(null);
      })
      .catch((err) => {
        if (!cancelled) setLoadError(errorMessage(err, 'This campaign could not be loaded.'));
      });
    return () => {
      cancelled = true;
    };
  }, [id, isNew, canRead]);

  if (!user) return null;
  if (!canRead) return <NoAccess />;

  const detail = loaded && loaded.id === id ? loaded.detail : null;
  const ready = isNew ? !readinessLoading : detail !== null;

  if (!ready) {
    return (
      <AdminPageShell>
        <PageHeader
          eyebrow="Marketing"
          title="Email campaign"
          breadcrumbs={[...BREADCRUMB_ROOT, { label: isNew ? 'New' : id }]}
        />
        {loadError ? (
          <InlineAlert variant="error">{loadError}</InlineAlert>
        ) : (
          <p className="text-sm text-admin-fg-muted" role="status">
            Loading...
          </p>
        )}
      </AdminPageShell>
    );
  }

  return (
    <CampaignEditor
      key={id}
      initialDetail={isNew ? null : detail}
      readiness={readiness}
      readinessLoading={readinessLoading}
      readinessError={readinessError}
      onReloadReadiness={() => void reload()}
      canSend={canSend}
    />
  );
}
