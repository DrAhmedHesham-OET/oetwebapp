'use client';

import { Suspense, useCallback, useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import type { ColumnDef } from '@tanstack/react-table';
import { Copy, Mail, Plus, RefreshCw, Trash2 } from 'lucide-react';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { DataTable } from '@/components/admin/ui/data-table';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { PageHeader } from '@/components/admin/ui/page-header';
import { BillingConfirmDialog } from '@/components/admin/billing/confirm-dialog';
import { ReadinessPanel } from '@/components/admin/marketing/email-campaigns/readiness-panel';
import {
  DELIVERY_LEGEND,
  LIST_PATH,
  errorMessage,
  formatLondon,
  formatNumber,
  statusLabel,
  statusTone,
} from '@/components/admin/marketing/email-campaigns/shared';
import { useEmailCampaignReadiness } from '@/components/admin/marketing/email-campaigns/use-readiness';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import {
  deleteEmailCampaign,
  duplicateEmailCampaign,
  listEmailCampaigns,
  type EmailCampaignListItem,
} from '@/lib/api/admin-email-campaigns';

function numberColumn(id: string, header: string, pick: (item: EmailCampaignListItem) => number): ColumnDef<EmailCampaignListItem> {
  return {
    id,
    header,
    accessorFn: pick,
    cell: ({ row }) => <span className="text-sm tabular-nums">{formatNumber(pick(row.original))}</span>,
  };
}

function CampaignsTab({ canWrite }: { canWrite: boolean }) {
  const router = useRouter();
  const [templatesOnly, setTemplatesOnly] = useState(false);
  const [items, setItems] = useState<EmailCampaignListItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [duplicating, setDuplicating] = useState<string | null>(null);
  const [deleting, setDeleting] = useState<EmailCampaignListItem | null>(null);
  const [deleteBusy, setDeleteBusy] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setItems(await listEmailCampaigns(templatesOnly));
    } catch (err) {
      setError(errorMessage(err, 'The campaigns could not be loaded.'));
    } finally {
      setLoading(false);
    }
  }, [templatesOnly]);

  useEffect(() => {
    void load();
  }, [load]);

  const duplicate = useCallback(
    async (item: EmailCampaignListItem) => {
      setDuplicating(item.id);
      try {
        const copy = await duplicateEmailCampaign(item.id);
        toast.success('Copied as a new draft. Change it, test it, then send.', { id: `email-campaign-duplicate-${item.id}` });
        router.push(`${LIST_PATH}/${encodeURIComponent(copy.id)}`);
      } catch (err) {
        toast.error(errorMessage(err, 'The campaign could not be duplicated.'), { id: 'email-campaign-list-error' });
      } finally {
        setDuplicating(null);
      }
    },
    [router],
  );

  const confirmDelete = async () => {
    if (!deleting) return;
    setDeleteBusy(true);
    try {
      await deleteEmailCampaign(deleting.id);
      toast.success(`"${deleting.name}" deleted.`, { id: `email-campaign-delete-${deleting.id}` });
      setDeleting(null);
      await load();
    } catch (err) {
      // For example campaign_has_sends: the server explains that the history is kept.
      toast.error(errorMessage(err, 'The campaign could not be deleted.'), { id: 'email-campaign-list-error' });
      setDeleting(null);
    } finally {
      setDeleteBusy(false);
    }
  };

  const columns = useMemo<ColumnDef<EmailCampaignListItem>[]>(
    () => [
      {
        id: 'name',
        header: 'Campaign',
        accessorFn: (row) => `${row.name} ${row.subject}`,
        cell: ({ row }) => (
          <div className="min-w-0 max-w-[22rem]">
            <Link
              href={`${LIST_PATH}/${encodeURIComponent(row.original.id)}`}
              className="font-semibold text-admin-fg-default hover:underline"
            >
              {row.original.name}
            </Link>
            {row.original.isTemplate ? (
              <Badge className="ml-2" variant="info" size="sm">
                Template
              </Badge>
            ) : null}
            <p className="truncate text-xs text-admin-fg-muted">{row.original.subject || '(no subject yet)'}</p>
          </div>
        ),
      },
      {
        id: 'status',
        header: 'Status',
        accessorFn: (row) => row.status,
        cell: ({ row }) => <Badge variant={statusTone(row.original.status)}>{statusLabel(row.original.status)}</Badge>,
      },
      numberColumn('version', 'Version', (item) => item.contentVersion),
      numberColumn('rounds', 'Rounds', (item) => item.rounds),
      numberColumn('sent', 'Sent', (item) => item.totals.sent),
      numberColumn('delivered', 'Delivered', (item) => item.totals.delivered),
      numberColumn('failed', 'Failed', (item) => item.totals.failed),
      numberColumn('bounced', 'Bounced', (item) => item.totals.bounced),
      numberColumn('clicked', 'Clicked', (item) => item.totals.clicked),
      {
        id: 'updated',
        header: 'Updated (UK time)',
        accessorFn: (row) => row.updatedAt,
        cell: ({ row }) => <span className="whitespace-nowrap text-xs text-admin-fg-muted">{formatLondon(row.original.updatedAt)}</span>,
      },
      {
        id: 'creator',
        header: 'Created by',
        accessorFn: (row) => row.createdByAdminName,
        cell: ({ row }) => <span className="text-xs text-admin-fg-muted">{row.original.createdByAdminName}</span>,
      },
      {
        id: 'actions',
        header: '',
        enableSorting: false,
        cell: ({ row }) => (
          <div className="flex justify-end gap-1.5">
            <Button asChild size="sm" variant="outline">
              <Link href={`${LIST_PATH}/${encodeURIComponent(row.original.id)}`} aria-label={`Open ${row.original.name}`}>
                Open
              </Link>
            </Button>
            {canWrite ? (
              <>
                <Button
                  type="button"
                  size="sm"
                  variant="secondary"
                  startIcon={<Copy className="h-3.5 w-3.5" />}
                  aria-label={`Duplicate ${row.original.name}`}
                  loading={duplicating === row.original.id}
                  disabled={duplicating !== null}
                  onClick={() => void duplicate(row.original)}
                >
                  Duplicate
                </Button>
                <Button
                  type="button"
                  size="sm"
                  variant="ghost"
                  startIcon={<Trash2 className="h-3.5 w-3.5" />}
                  aria-label={`Delete ${row.original.name}`}
                  onClick={() => setDeleting(row.original)}
                >
                  Delete
                </Button>
              </>
            ) : null}
          </div>
        ),
      },
    ],
    [canWrite, duplicate, duplicating],
  );

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-2">
        <Button
          type="button"
          size="sm"
          variant={templatesOnly ? 'secondary' : 'primary'}
          aria-pressed={!templatesOnly}
          onClick={() => setTemplatesOnly(false)}
        >
          All campaigns
        </Button>
        <Button
          type="button"
          size="sm"
          variant={templatesOnly ? 'primary' : 'secondary'}
          aria-pressed={templatesOnly}
          onClick={() => setTemplatesOnly(true)}
        >
          Templates
        </Button>
        <Button
          type="button"
          size="sm"
          variant="ghost"
          startIcon={<RefreshCw className="h-3.5 w-3.5" />}
          loading={loading}
          loadingText="Refreshing..."
          onClick={() => void load()}
        >
          Refresh
        </Button>
      </div>

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

      <DataTable
        columns={columns}
        data={items}
        loading={loading}
        emptyMessage={
          templatesOnly
            ? 'No templates yet. Open a campaign and tick Save as template.'
            : canWrite
              ? 'No campaigns yet. Use New campaign to write the first one.'
              : 'No campaigns yet.'
        }
        searchPlaceholder="Search by campaign name or subject..."
      />
      <p className="text-xs text-admin-fg-muted">{DELIVERY_LEGEND}</p>

      <BillingConfirmDialog
        open={deleting !== null}
        title="Delete this campaign?"
        description="A campaign that has never been sent is removed for good. One with send history cannot be deleted: duplicate it to reuse the content."
        confirmLabel="Delete campaign"
        variant="danger"
        loading={deleteBusy}
        onConfirm={() => void confirmDelete()}
        onCancel={() => setDeleting(null)}
      />
    </div>
  );
}

function ReadinessTab({ canConfigure }: { canConfigure: boolean }) {
  const { readiness, loading, error, reload } = useEmailCampaignReadiness();
  return <ReadinessPanel readiness={readiness} loading={loading} error={error} onReload={() => void reload()} canConfigure={canConfigure} />;
}

/**
 * Admin Panel > Marketing > Email campaigns. One reusable tool for announcements, offers and invitations: write, upload a poster,
 * preview, test, choose who, send in rounds. Reading needs the notifications permission; approving a send needs system_admin.
 */
export default function EmailCampaignsPage() {
  const { user } = useAuth();
  // The API gates reading and writing campaigns by the same permission (notifications); only approving a send needs system_admin.
  const canRead = hasPermission(user?.adminPermissions, AdminPermission.Notifications);
  const canWrite = canRead;
  const canSend = hasPermission(user?.adminPermissions, AdminPermission.SystemAdmin);

  if (!user) return null;
  if (!canRead) {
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

  const tabs: HubTab[] = [
    { id: 'campaigns', label: 'Campaigns', render: () => <CampaignsTab canWrite={canWrite} /> },
    { id: 'readiness', label: 'Sending readiness', render: () => <ReadinessTab canConfigure={canSend} /> },
  ];

  return (
    <AdminPageShell>
      <PageHeader
        eyebrow="Marketing"
        title="Email campaigns"
        description="Write a message, add an optional poster and discount code, preview it, send yourself a test, then send it to your candidates in rounds (the next 100, 200, 300 or everyone remaining) with a full record of who got what."
        icon={<Mail aria-hidden className="h-5 w-5" />}
        breadcrumbs={[
          { label: 'Admin', href: '/admin' },
          { label: 'Marketing', href: '/admin/marketing-analytics' },
          { label: 'Email campaigns' },
        ]}
        actions={
          <Button asChild>
            <Link href={`${LIST_PATH}/new`}>
              <Plus className="h-4 w-4" aria-hidden="true" />
              New campaign
            </Link>
          </Button>
        }
      />
      <Suspense fallback={null}>
        <HubTabs tabs={tabs} />
      </Suspense>
    </AdminPageShell>
  );
}
