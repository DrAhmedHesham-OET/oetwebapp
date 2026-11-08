'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import {
  Calendar,
  CheckCircle2,
  Clock,
  Edit3,
  Loader2,
  Mail,
  Megaphone,
  Plus,
  Search,
  Send,
  XCircle,
} from 'lucide-react';
import { AdminRouteWorkspace } from '@/components/domain/admin-route-surface';
import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { KpiStrip } from '@/components/admin/layout/admin-operations-layout';
import { TableSkeleton } from '@/components/admin/ui/skeleton';
import { DataTable, type Column } from '@/components/ui/data-table';
import { Input, Select } from '@/components/ui/form-controls';
import { Modal } from '@/components/ui/modal';
import { InlineAlert, Toast } from '@/components/ui/alert';
import { apiClient } from '@/lib/api';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';

type PageStatus = 'loading' | 'success' | 'empty' | 'error';
type ToastState = { variant: 'success' | 'error'; message: string } | null;

type CampaignStatus = 'draft' | 'scheduled' | 'sending' | 'sent' | 'cancelled' | 'failed';
type CampaignChannel = 'inApp' | 'email' | 'push';

interface Campaign {
  id: string;
  name: string;
  subject: string;
  body: string;
  channel: CampaignChannel;
  status: CampaignStatus;
  segmentJson: string;
  scheduledAt: string | null;
  sentAt: string | null;
  recipientCount: number | null;
  abVariant: string | null;
  createdAt: string;
  updatedAt: string;
}

interface CampaignFormState {
  id: string | null;
  name: string;
  subject: string;
  body: string;
  channel: CampaignChannel;
  segmentJson: string;
  scheduledAt: string;
  abVariant: string;
}

const defaultFormState: CampaignFormState = {
  id: null,
  name: '',
  subject: '',
  body: '',
  channel: 'email',
  segmentJson: '{}',
  scheduledAt: '',
  abVariant: '',
};

const STATUS_VARIANT: Record<CampaignStatus, string> = {
  draft: 'default',
  scheduled: 'info',
  sending: 'warning',
  sent: 'success',
  cancelled: 'danger',
  failed: 'danger',
};

const CHANNEL_ICON: Record<CampaignChannel, typeof Mail> = {
  inApp: Megaphone,
  email: Mail,
  push: Send,
};

export default function AdminCampaignsPage() {
  const { isAuthenticated, isLoading: authLoading } = useAdminAuth();
  const [pageStatus, setPageStatus] = useState<PageStatus>('loading');
  const [campaigns, setCampaigns] = useState<Campaign[]>([]);
  const [filter, setFilter] = useState('');
  const [statusFilter, setStatusFilter] = useState<'' | CampaignStatus>('');
  const [toast, setToast] = useState<ToastState>(null);

  // Form modal
  const [isFormOpen, setIsFormOpen] = useState(false);
  const [form, setForm] = useState<CampaignFormState>(defaultFormState);
  const [isSaving, setIsSaving] = useState(false);

  // Audience preview for the channel and segment typed in the form. Writes nothing.
  const [audiencePreview, setAudiencePreview] = useState<string | null>(null);
  const [audiencePreviewError, setAudiencePreviewError] = useState<string | null>(null);
  const [isPreviewing, setIsPreviewing] = useState(false);

  // Action loading
  const [actionLoadingId, setActionLoadingId] = useState<string | null>(null);

  const loadCampaigns = useCallback(async () => {
    setPageStatus('loading');
    try {
      const data = await apiClient.get<{ items: Campaign[] }>(
        '/v1/admin/campaigns'
      );
      setCampaigns(data.items ?? []);
      setPageStatus(data.items?.length ? 'success' : 'empty');
    } catch {
      setPageStatus('error');
      setToast({ variant: 'error', message: 'Failed to load campaigns.' });
    }
  }, []);

  useEffect(() => {
    if (!authLoading && isAuthenticated) {
      loadCampaigns();
    }
  }, [authLoading, isAuthenticated, loadCampaigns]);

  const filtered = useMemo(() => {
    let items = campaigns;
    if (statusFilter) {
      items = items.filter((c) => c.status === statusFilter);
    }
    if (filter) {
      const q = filter.toLowerCase();
      items = items.filter(
        (c) =>
          c.name.toLowerCase().includes(q) ||
          c.subject.toLowerCase().includes(q)
      );
    }
    return items;
  }, [campaigns, filter, statusFilter]);

  const metrics = useMemo(() => {
    const draft = campaigns.filter((c) => c.status === 'draft').length;
    const scheduled = campaigns.filter((c) => c.status === 'scheduled').length;
    const sent = campaigns.filter((c) => c.status === 'sent').length;
    const totalRecipients = campaigns.reduce((sum, c) => sum + (c.recipientCount ?? 0), 0);
    return { total: campaigns.length, draft, scheduled, sent, totalRecipients };
  }, [campaigns]);

  // --- Form handlers ---

  const clearAudiencePreview = () => {
    setAudiencePreview(null);
    setAudiencePreviewError(null);
  };

  const openCreateForm = () => {
    setForm(defaultFormState);
    clearAudiencePreview();
    setIsFormOpen(true);
  };

  const openEditForm = (campaign: Campaign) => {
    setForm({
      id: campaign.id,
      name: campaign.name,
      subject: campaign.subject,
      body: campaign.body,
      channel: campaign.channel,
      segmentJson: campaign.segmentJson,
      scheduledAt: campaign.scheduledAt ?? '',
      abVariant: campaign.abVariant ?? '',
    });
    clearAudiencePreview();
    setIsFormOpen(true);
  };

  const handleSave = async () => {
    setIsSaving(true);
    try {
      if (form.id) {
        await apiClient.put(`/v1/admin/campaigns/${form.id}`, {
          name: form.name,
          subject: form.subject,
          body: form.body,
          channel: form.channel,
          segmentJson: form.segmentJson,
          scheduledAt: form.scheduledAt || null,
          abVariant: form.abVariant || null,
        });
        setToast({ variant: 'success', message: 'Campaign updated.' });
      } else {
        await apiClient.post('/v1/admin/campaigns', {
          name: form.name,
          subject: form.subject,
          body: form.body,
          channel: form.channel,
          segmentJson: form.segmentJson,
          scheduledAt: form.scheduledAt || null,
          abVariant: form.abVariant || null,
        });
        setToast({ variant: 'success', message: 'Campaign created.' });
      }
      setIsFormOpen(false);
      loadCampaigns();
    } catch (err: any) {
      setToast({ variant: 'error', message: err?.userMessage ?? 'Failed to save campaign.' });
    } finally {
      setIsSaving(false);
    }
  };

  const handlePreviewAudience = async () => {
    setIsPreviewing(true);
    clearAudiencePreview();
    try {
      const result = await apiClient.post<{ recipientCount: number }>(
        '/v1/admin/campaigns/preview-audience',
        { channel: form.channel, segmentJson: form.segmentJson }
      );
      setAudiencePreview(
        `${result.recipientCount.toLocaleString()} ${result.recipientCount === 1 ? 'account matches' : 'accounts match'} this channel and segment.`
      );
    } catch (err: any) {
      setAudiencePreviewError(err?.userMessage ?? 'Could not preview this segment.');
    } finally {
      setIsPreviewing(false);
    }
  };

  // --- Campaign actions ---

  const handleAction = async (
    campaignId: string,
    action: 'approve' | 'cancel'
  ) => {
    setActionLoadingId(campaignId);
    try {
      await apiClient.post(`/v1/admin/campaigns/${campaignId}/${action}`);
      setToast({ variant: 'success', message: `Campaign ${action} succeeded.` });
      loadCampaigns();
    } catch (err: any) {
      setToast({ variant: 'error', message: err?.userMessage ?? `Action ${action} failed.` });
    } finally {
      setActionLoadingId(null);
    }
  };

  // --- Table columns ---

  const columns: Column<Campaign>[] = [
    {
      key: 'name',
      header: 'Campaign',
      render: (campaign) => {
        const ChannelIcon = CHANNEL_ICON[campaign.channel] ?? Megaphone;
        return (
          <div className="flex items-center gap-3">
            <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-admin bg-[var(--admin-primary-tint)] text-[var(--admin-primary)]">
              <ChannelIcon className="h-4 w-4" />
            </div>
            <div className="min-w-0">
              <p className="truncate font-semibold text-admin-fg-strong">{campaign.name}</p>
              <p className="mt-0.5 truncate text-xs text-admin-fg-muted">{campaign.subject}</p>
            </div>
          </div>
        );
      },
    },
    {
      key: 'channel',
      header: 'Channel',
      render: (campaign) => (
        <Badge variant="default">{campaign.channel}</Badge>
      ),
      hideOnMobile: true,
    },
    {
      key: 'status',
      header: 'Status',
      render: (campaign) => (
        <Badge variant={STATUS_VARIANT[campaign.status] as any}>
          {campaign.status}
        </Badge>
      ),
    },
    {
      key: 'recipients',
      header: 'Recipients',
      render: (campaign) => (
        <span className="font-semibold tabular-nums text-admin-fg-strong">
          {campaign.recipientCount === null ? '-' : campaign.recipientCount.toLocaleString()}
        </span>
      ),
      hideOnMobile: true,
    },
    {
      key: 'schedule',
      header: 'Scheduled',
      render: (campaign) =>
        campaign.scheduledAt ? (
          <span className="text-sm tabular-nums text-admin-fg-muted">
            {new Date(campaign.scheduledAt).toLocaleString()}
          </span>
        ) : (
          <span className="text-xs text-admin-fg-muted">-</span>
        ),
      hideOnMobile: true,
    },
    {
      key: 'actions',
      header: '',
      render: (campaign) => {
        const isLoading = actionLoadingId === campaign.id;
        return (
          <div className="flex items-center gap-1">
            {campaign.status === 'draft' && (
              <>
                <Button
                  variant="secondary"
                  size="sm"
                  onClick={() => openEditForm(campaign)}
                  disabled={isLoading}
                  aria-label={`Edit campaign ${campaign.name}`}
                >
                  <Edit3 className="h-3.5 w-3.5" />
                </Button>
                <Button
                  variant="primary"
                  size="sm"
                  onClick={() => handleAction(campaign.id, 'approve')}
                  disabled={isLoading}
                  aria-label={`Approve campaign ${campaign.name}`}
                >
                  {isLoading ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <CheckCircle2 className="h-3.5 w-3.5" />}
                </Button>
              </>
            )}
            {campaign.status === 'scheduled' && (
              <Button
                variant="destructive"
                size="sm"
                onClick={() => handleAction(campaign.id, 'cancel')}
                disabled={isLoading}
                aria-label={`Cancel campaign ${campaign.name}`}
              >
                <XCircle className="h-3.5 w-3.5" />
              </Button>
            )}
            {campaign.status === 'sending' && (
              <Button
                variant="destructive"
                size="sm"
                onClick={() => handleAction(campaign.id, 'cancel')}
                disabled={isLoading}
                aria-label={`Cancel campaign ${campaign.name}`}
              >
                <XCircle className="h-3.5 w-3.5" />
              </Button>
            )}
          </div>
        );
      },
    },
  ];

  return (
    <AdminRouteWorkspace>
      <AdminTableLayout
        title="Notification Campaigns"
        description="Create, schedule, and manage bulk notification campaigns."
        eyebrow="Notifications"
        breadcrumbs={[
          { label: 'Admin', href: '/admin' },
          { label: 'Notifications', href: '/admin/notifications' },
          { label: 'Campaigns' },
        ]}
        actions={
          <Button variant="primary" onClick={openCreateForm}>
            <Plus className="h-4 w-4" />
            New Campaign
          </Button>
        }
        banner={
          <div className="space-y-4">
            <InlineAlert variant="warning" title="This screen does not send. Use Email campaigns." live="polite">
              Approving a campaign here delivers nothing to anyone: no email, push or in-app notice goes out, and it stays in
              Sending or Scheduled. To email candidates (promotions, announcements, invitations) use{' '}
              <Link href="/admin/marketing/email-campaigns" className="font-semibold underline">Admin &gt; Marketing &gt; Email campaigns</Link>,
              which sends in tracked rounds with an exact audience, a test email and an allowance check.
            </InlineAlert>

            <KpiStrip>
              <KpiTile label="Drafts" value={metrics.draft} hint={`${metrics.total} campaigns in all`} />
              <KpiTile label="Scheduled" value={metrics.scheduled} tone="info" />
              <KpiTile label="Sent" value={metrics.sent} tone="success" />
              <KpiTile label="Recipients" value={metrics.totalRecipients.toLocaleString()} />
            </KpiStrip>

            <div className="flex flex-col gap-3 rounded-admin-lg border border-admin-border bg-admin-bg-surface p-3 shadow-admin-sm sm:flex-row sm:items-center sm:justify-between">
              <div className="flex items-center gap-2">
                <Select
                  value={statusFilter}
                  onChange={(e) => setStatusFilter(e.target.value as '' | CampaignStatus)}
                  options={[
                    { value: '', label: 'All statuses' },
                    { value: 'draft', label: 'Draft' },
                    { value: 'scheduled', label: 'Scheduled' },
                    { value: 'sending', label: 'Sending' },
                    { value: 'sent', label: 'Sent' },
                    { value: 'cancelled', label: 'Cancelled' },
                    { value: 'failed', label: 'Failed' },
                  ]}
                />
              </div>
              <div className="relative w-full min-w-[240px] sm:w-80">
                <Search className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-admin-fg-muted" />
                <Input
                  placeholder="Search campaigns…"
                  value={filter}
                  onChange={(e) => setFilter(e.target.value)}
                  className="pl-9"
                />
              </div>
            </div>
          </div>
        }
      >
        {pageStatus === 'loading' ? (
          <TableSkeleton rows={6} columns={6} />
        ) : pageStatus === 'error' ? (
          <EmptyState
            variant="error"
            illustration={<Megaphone className="h-10 w-10" />}
            title="Could not load campaigns"
            description="Check your connection and try again."
          />
        ) : pageStatus === 'empty' ? (
          <EmptyState
            variant="default"
            illustration={<Megaphone className="h-10 w-10" />}
            title="No campaigns yet"
            description="Create one to reach learners."
          />
        ) : (
          <DataTable
            columns={columns}
            data={filtered}
            keyExtractor={(c) => c.id}
            emptyMessage="No campaigns match the current filters."
            aria-label="Notification campaigns"
          />
        )}
      </AdminTableLayout>

      {/* Campaign Form Modal */}
      {isFormOpen && (
        <Modal
          open
          onClose={() => setIsFormOpen(false)}
          title={form.id ? 'Edit Campaign' : 'Create Campaign'}
        >
          <div className="space-y-4 p-4">
            <div className="space-y-2">
              <label htmlFor="campaign-field-1" className="text-sm font-medium text-admin-fg-strong">Name</label>
              <Input id="campaign-field-1"
                placeholder="Campaign name"
                value={form.name}
                onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))}
              />
            </div>

            <div className="space-y-2">
              <label htmlFor="campaign-field-2" className="text-sm font-medium text-admin-fg-strong">Subject</label>
              <Input id="campaign-field-2"
                placeholder="Notification subject line"
                value={form.subject}
                onChange={(e) => setForm((f) => ({ ...f, subject: e.target.value }))}
              />
            </div>

            <div className="space-y-2">
              <label htmlFor="campaign-field-3" className="text-sm font-medium text-admin-fg-strong">Body</label>
              <textarea id="campaign-field-3"
                className="w-full rounded-admin border border-admin-border bg-admin-bg-surface px-3 py-2 text-sm text-admin-fg-default placeholder:text-admin-fg-muted focus:outline-none focus:ring-2 focus:ring-[var(--admin-primary)]"
                rows={5}
                placeholder="Notification body content…"
                value={form.body}
                onChange={(e) => setForm((f) => ({ ...f, body: e.target.value }))}
              />
            </div>

            <div className="grid grid-cols-2 gap-4">
              <div className="space-y-2">
                <label className="text-sm font-medium text-admin-fg-strong">Channel</label>
                <Select
                  value={form.channel}
                  onChange={(e) => {
                    clearAudiencePreview();
                    setForm((f) => ({ ...f, channel: e.target.value as CampaignChannel }));
                  }}
                  options={[
                    { value: 'email', label: 'Email' },
                    { value: 'inApp', label: 'In-App' },
                    { value: 'push', label: 'Push' },
                  ]}
                />
              </div>

              <div className="space-y-2">
                <label htmlFor="campaign-field-4" className="text-sm font-medium text-admin-fg-strong">Schedule</label>
                <Input id="campaign-field-4"
                  type="datetime-local"
                  value={form.scheduledAt}
                  onChange={(e) => setForm((f) => ({ ...f, scheduledAt: e.target.value }))}
                />
              </div>
            </div>

            <div className="space-y-2">
              <label htmlFor="campaign-field-5" className="text-sm font-medium text-admin-fg-strong">
                Segment (JSON)
              </label>
              <textarea id="campaign-field-5"
                className="w-full rounded-admin border border-admin-border bg-admin-bg-surface px-3 py-2 font-mono text-sm text-admin-fg-default placeholder:text-admin-fg-muted focus:outline-none focus:ring-2 focus:ring-[var(--admin-primary)]"
                rows={3}
                placeholder='{"roles": ["learner"], "professions": ["nursing"], "subscriptionStatus": "active"}'
                value={form.segmentJson}
                onChange={(e) => {
                  clearAudiencePreview();
                  setForm((f) => ({ ...f, segmentJson: e.target.value }));
                }}
              />
              <p className="text-xs text-admin-fg-muted">
                {'{}'} means everyone allowed on this channel. Filters: roles (learner, expert, admin, sponsor), professions
                (for example nursing, medicine), subscriptionStatus (for example active, expired, cancelled) and plans (the
                plan code). People must match every filter. A plan on its own means people who hold it now. A segment that
                cannot be understood is refused.
              </p>
              <div className="flex flex-wrap items-center gap-3">
                <Button variant="secondary" size="sm" onClick={handlePreviewAudience} disabled={isPreviewing}>
                  {isPreviewing && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
                  Preview audience
                </Button>
                {audiencePreview && (
                  <span className="text-sm font-medium text-admin-fg-strong">{audiencePreview}</span>
                )}
              </div>
              {audiencePreviewError && <InlineAlert variant="error">{audiencePreviewError}</InlineAlert>}
            </div>

            <div className="space-y-2">
              <label htmlFor="campaign-field-6" className="text-sm font-medium text-admin-fg-strong">
                A/B Variant (optional)
              </label>
              <Input id="campaign-field-6"
                placeholder="e.g. variant-b-shorter-subject"
                value={form.abVariant}
                onChange={(e) => setForm((f) => ({ ...f, abVariant: e.target.value }))}
              />
            </div>

            <div className="flex justify-end gap-2 pt-2">
              <Button variant="secondary" onClick={() => setIsFormOpen(false)}>
                Cancel
              </Button>
              <Button
                variant="primary"
                onClick={handleSave}
                disabled={isSaving || !form.name.trim() || !form.subject.trim() || !form.body.trim()}
              >
                {isSaving && <Loader2 className="h-4 w-4 animate-spin" />}
                {form.id ? 'Update' : 'Create'}
              </Button>
            </div>
          </div>
        </Modal>
      )}

      {toast && (
        <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} />
      )}
    </AdminRouteWorkspace>
  );
}
