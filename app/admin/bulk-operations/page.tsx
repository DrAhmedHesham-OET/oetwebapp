'use client';

import { Suspense, useEffect, useState } from 'react';

import { AdminRouteWorkspace } from '@/components/domain/admin-route-surface';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { AdminOperationsLayout } from '@/components/admin/layout/admin-operations-layout';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Button } from '@/components/admin/ui/button';
import { Input } from '@/components/admin/ui/input';
import { Textarea } from '@/components/admin/ui/textarea';
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/admin/ui/select';
import { Toast, InlineAlert } from '@/components/ui/alert';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import { analytics } from '@/lib/analytics';
import { apiClient } from '@/lib/api';

type ToastState = { variant: 'success' | 'error'; message: string } | null;

function adminRequest<T = unknown>(path: string, body: object): Promise<T> {
  return apiClient.post<T>(path, body);
}

function parseUserIds(text: string): string[] {
  return text.split(/[\n,;]+/).map((s) => s.trim()).filter(Boolean);
}

function BulkOperationsPageInner() {
  useAdminAuth();
  const [toast, setToast] = useState<ToastState>(null);
  const [submitting, setSubmitting] = useState(false);

  // Credits form
  const [creditUserIds, setCreditUserIds] = useState('');
  const [creditAmount, setCreditAmount] = useState('');
  const [creditReason, setCreditReason] = useState('');

  // Notifications form
  const [notifUserIds, setNotifUserIds] = useState('');
  const [notifTitle, setNotifTitle] = useState('');
  const [notifMessage, setNotifMessage] = useState('');

  // Status form
  const [statusUserIds, setStatusUserIds] = useState('');
  const [newStatus, setNewStatus] = useState('active');
  const [statusReason, setStatusReason] = useState('');

  useEffect(() => { analytics.track('admin_view', { page: 'bulk-operations' }); }, []);

  async function handleCreditSubmit() {
    const ids = parseUserIds(creditUserIds);
    if (ids.length === 0 || !creditAmount || !creditReason) return;
    setSubmitting(true);
    try {
      const result = await adminRequest<{ processed: number; skipped: number }>('/v1/admin/bulk/credits', {
        userIds: ids, creditAmount: Number(creditAmount), reason: creditReason,
      });
      setToast({ variant: 'success', message: `Updated ${result.processed} wallets (${result.skipped} skipped).` });
      setCreditUserIds(''); setCreditAmount(''); setCreditReason('');
    } catch {
      setToast({ variant: 'error', message: 'Bulk review-credit operation failed.' });
    } finally {
      setSubmitting(false);
    }
  }

  async function handleNotificationSubmit() {
    const ids = parseUserIds(notifUserIds);
    if (ids.length === 0 || !notifTitle || !notifMessage) return;
    setSubmitting(true);
    try {
      const result = await adminRequest<{ sent: number }>('/v1/admin/bulk/notifications', {
        userIds: ids, title: notifTitle, message: notifMessage,
      });
      setToast({ variant: 'success', message: `Sent to ${result.sent} users.` });
      setNotifUserIds(''); setNotifTitle(''); setNotifMessage('');
    } catch {
      setToast({ variant: 'error', message: 'Bulk notification failed.' });
    } finally {
      setSubmitting(false);
    }
  }

  async function handleStatusSubmit() {
    const ids = parseUserIds(statusUserIds);
    if (ids.length === 0 || !statusReason) return;
    setSubmitting(true);
    try {
      const result = await adminRequest<{ processed: number; skipped: number }>('/v1/admin/bulk/status', {
        userIds: ids, newStatus, reason: statusReason,
      });
      setToast({ variant: 'success', message: `Changed ${result.processed} users to '${newStatus}'.` });
      setStatusUserIds(''); setStatusReason('');
    } catch {
      setToast({ variant: 'error', message: 'Bulk status change failed.' });
    } finally {
      setSubmitting(false);
    }
  }

  // Tabs: all form state and handlers stay in this one component; the cards are only grouped here.
  const creditsPanel = (
    <Card>
      <CardContent className="space-y-4 pt-4 sm:pt-5">
        <InlineAlert variant="info" title="Review credits only">
          Adjusts tutor-review wallet credits; use a negative value to deduct. AI package credits (Writing, Speaking,
          Shared, Listening, Reading, mock) are not changed here: adjust those on the learner&apos;s profile under
          Access &amp; Allocation.
        </InlineAlert>
        <div className="space-y-2">
          <Textarea
            label="User IDs"
            value={creditUserIds}
            onChange={(e) => setCreditUserIds(e.target.value)}
            rows={4}
            placeholder={'One ID per line, or separate with commas'}
          />
          <p className="text-xs text-admin-fg-muted">{parseUserIds(creditUserIds).length} users</p>
        </div>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <Input
            label="Credits (+ add, - deduct)"
            type="number"
            value={creditAmount}
            onChange={(e) => setCreditAmount(e.target.value)}
            placeholder="50"
          />
          <Input
            label="Reason"
            value={creditReason}
            onChange={(e) => setCreditReason(e.target.value)}
            placeholder="Promotional credits"
          />
        </div>
        <Button
          onClick={handleCreditSubmit}
          disabled={submitting || parseUserIds(creditUserIds).length === 0}
          loading={submitting}
        >
          {submitting ? 'Processing…' : 'Apply'}
        </Button>
      </CardContent>
    </Card>
  );

  const notificationsPanel = (
    <Card>
      <CardContent className="space-y-4 pt-4 sm:pt-5">
        <div className="space-y-2">
          <Textarea
            label="User IDs"
            value={notifUserIds}
            onChange={(e) => setNotifUserIds(e.target.value)}
            rows={4}
            placeholder={'One ID per line, or separate with commas'}
          />
          <p className="text-xs text-admin-fg-muted">{parseUserIds(notifUserIds).length} users</p>
        </div>
        <Input
          label="Title"
          value={notifTitle}
          onChange={(e) => setNotifTitle(e.target.value)}
          placeholder="Important update"
        />
        <Textarea
          label="Message"
          value={notifMessage}
          onChange={(e) => setNotifMessage(e.target.value)}
          rows={3}
          placeholder="Your message here..."
        />
        <Button
          onClick={handleNotificationSubmit}
          disabled={submitting || parseUserIds(notifUserIds).length === 0}
          loading={submitting}
        >
          {submitting ? 'Sending…' : 'Send'}
        </Button>
      </CardContent>
    </Card>
  );

  const statusPanel = (
    <Card>
      <CardContent className="space-y-4 pt-4 sm:pt-5">
        <InlineAlert variant="warning" title="Bulk status change">
          This may restrict learners&apos; access.
        </InlineAlert>
        <div className="space-y-2">
          <Textarea
            label="User IDs"
            value={statusUserIds}
            onChange={(e) => setStatusUserIds(e.target.value)}
            rows={4}
            placeholder={'One ID per line, or separate with commas'}
          />
          <p className="text-xs text-admin-fg-muted">{parseUserIds(statusUserIds).length} users</p>
        </div>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <div className="flex flex-col gap-1.5">
            <label className="text-sm font-medium text-admin-fg-strong">New status</label>
            <Select value={newStatus} onValueChange={setNewStatus}>
              <SelectTrigger>
                <SelectValue placeholder="Select status" />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="active">Active</SelectItem>
                <SelectItem value="suspended">Suspended</SelectItem>
              </SelectContent>
            </Select>
          </div>
          <Input
            label="Reason"
            value={statusReason}
            onChange={(e) => setStatusReason(e.target.value)}
            placeholder="Compliance review"
          />
        </div>
        <Button
          variant="destructive"
          onClick={handleStatusSubmit}
          disabled={submitting || parseUserIds(statusUserIds).length === 0}
          loading={submitting}
        >
          {submitting ? 'Processing…' : 'Change status'}
        </Button>
      </CardContent>
    </Card>
  );

  const tabs: HubTab[] = [
    { id: 'credits', label: 'Credits', render: () => creditsPanel },
    { id: 'notifications', label: 'Notifications', render: () => notificationsPanel },
    { id: 'status', label: 'Status', render: () => statusPanel },
  ];

  return (
    <AdminRouteWorkspace>
      {toast && <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} />}

      <AdminOperationsLayout
        title="Bulk learner operations"
        description="Credits, notifications or status for many learners at once."
        breadcrumbs={[
          { label: 'Admin', href: '/admin' },
          { label: 'Bulk operations' },
        ]}
        eyebrow="Operations"
        primaryGrid={<HubTabs tabs={tabs} param="tab" />}
      />
    </AdminRouteWorkspace>
  );
}

export default function BulkOperationsPage() {
  // HubTabs reads the ?tab= deep link with useSearchParams, which needs a Suspense boundary.
  return (
    <Suspense fallback={null}>
      <BulkOperationsPageInner />
    </Suspense>
  );
}
