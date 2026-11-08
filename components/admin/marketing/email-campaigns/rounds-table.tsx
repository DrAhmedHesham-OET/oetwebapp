'use client';

import { useState } from 'react';
import { Ban, Pause, Play } from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { BillingConfirmDialog } from '@/components/admin/billing/confirm-dialog';
import { toast } from '@/components/ui/toaster';
import {
  runEmailCampaignRoundAction,
  type EmailCampaignRoundAction,
  type EmailCampaignRoundView,
} from '@/lib/api/admin-email-campaigns';
import { DELIVERY_LEGEND, describeRound, errorMessage, formatLondon, formatNumber, roundStateLabel, statusTone } from './shared';

const TOTAL_COLUMNS: ReadonlyArray<{ key: keyof EmailCampaignRoundView['totals']; label: string }> = [
  { key: 'targeted', label: 'Targeted' },
  { key: 'queued', label: 'Queued' },
  { key: 'sent', label: 'Sent' },
  { key: 'delivered', label: 'Delivered' },
  { key: 'failed', label: 'Failed' },
  { key: 'bounced', label: 'Bounced' },
  { key: 'skipped', label: 'Skipped' },
  { key: 'clicked', label: 'Clicked' },
  { key: 'unsubscribed', label: 'Unsubscribed' },
];

const ACTION_DONE: Record<EmailCampaignRoundAction, string> = {
  pause: 'paused',
  resume: 'resumed',
  cancel: 'cancelled',
};

const headCell = 'whitespace-nowrap px-2.5 py-2 text-left text-xs font-semibold text-admin-fg-muted';
const numberCell = 'whitespace-nowrap px-2.5 py-2 text-right text-sm tabular-nums';

/**
 * The ledger of this campaign's send rounds. The numbers are counted from the per-person ledger, never estimated. Pause, resume and
 * cancel appear only where the round's state allows them, and they need the system-admin permission like the send itself.
 */
export function RoundsTable({
  campaignId,
  rounds,
  canSend,
  onChanged,
}: {
  campaignId: string;
  rounds: EmailCampaignRoundView[];
  canSend: boolean;
  onChanged: () => void;
}) {
  const [busy, setBusy] = useState<string | null>(null);
  const [cancelling, setCancelling] = useState<EmailCampaignRoundView | null>(null);

  const run = async (round: EmailCampaignRoundView, action: EmailCampaignRoundAction) => {
    setBusy(`${round.id}:${action}`);
    try {
      await runEmailCampaignRoundAction(campaignId, round.id, action);
      toast.success(`Round ${round.number} ${ACTION_DONE[action]}.`, { id: `email-round-${round.id}` });
      onChanged();
    } catch (err) {
      toast.error(errorMessage(err, 'That could not be done.'), { id: `email-round-error-${round.id}` });
      // The round may have moved on by itself (finished, cancelled elsewhere): show what is true now.
      onChanged();
    } finally {
      setBusy(null);
      setCancelling(null);
    }
  };

  return (
    <Card>
      <CardHeader>
        <CardTitle>Send history</CardTitle>
      </CardHeader>
      <CardContent className="space-y-3">
        <p className="text-xs text-admin-fg-muted">{DELIVERY_LEGEND}</p>
        {rounds.length === 0 ? (
          <p className="text-sm text-admin-fg-muted">Nothing has been sent yet. Use Review &amp; send to approve the first round.</p>
        ) : (
          <div className="overflow-x-auto rounded-admin border border-admin-border">
            <table className="min-w-full text-sm">
              <caption className="sr-only">Send rounds of this campaign with their delivery totals</caption>
              <thead className="bg-admin-bg-subtle">
                <tr>
                  <th scope="col" className={headCell}>
                    Round
                  </th>
                  <th scope="col" className={headCell}>
                    Who
                  </th>
                  <th scope="col" className={headCell}>
                    Status
                  </th>
                  <th scope="col" className={`${headCell} text-right`}>
                    People
                  </th>
                  {TOTAL_COLUMNS.map((column) => (
                    <th key={column.key} scope="col" className={`${headCell} text-right`}>
                      {column.label}
                    </th>
                  ))}
                  <th scope="col" className={headCell}>
                    When (UK time)
                  </th>
                  <th scope="col" className={headCell}>
                    <span className="sr-only">Actions</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {rounds.map((round) => {
                  const active = round.state === 'scheduled' || round.state === 'sending' || round.state === 'paused';
                  return (
                    <tr key={round.id} className="border-t border-admin-border align-top">
                      <td className="whitespace-nowrap px-2.5 py-2 font-semibold">#{round.number}</td>
                      <td className="px-2.5 py-2">
                        <p className="whitespace-nowrap">{describeRound(round)}</p>
                        <p className="text-xs text-admin-fg-muted">Content version {round.contentVersion}</p>
                      </td>
                      <td className="px-2.5 py-2">
                        <Badge variant={statusTone(round.state)}>{roundStateLabel(round.state)}</Badge>
                      </td>
                      <td className={numberCell}>{formatNumber(round.intendedCount)}</td>
                      {TOTAL_COLUMNS.map((column) => (
                        <td key={column.key} className={numberCell}>
                          {formatNumber(round.totals[column.key])}
                        </td>
                      ))}
                      <td className="min-w-[14rem] px-2.5 py-2 text-xs text-admin-fg-muted">
                        <p>
                          Approved {formatLondon(round.approvedAt)} by {round.approvedByAdminName}
                        </p>
                        {round.scheduledAt ? <p>Scheduled for {formatLondon(round.scheduledAt)}</p> : null}
                        {round.startedAt ? <p>Started {formatLondon(round.startedAt)}</p> : null}
                        {round.pausedAt && round.state === 'paused' ? <p>Paused {formatLondon(round.pausedAt)}</p> : null}
                        {round.completedAt ? <p>{round.state === 'cancelled' ? 'Cancelled' : 'Completed'} {formatLondon(round.completedAt)}</p> : null}
                      </td>
                      <td className="px-2.5 py-2">
                        {canSend && active ? (
                          <div className="flex flex-wrap gap-1.5">
                            {round.state === 'sending' ? (
                              <Button
                                type="button"
                                size="sm"
                                variant="secondary"
                                startIcon={<Pause className="h-3.5 w-3.5" />}
                                loading={busy === `${round.id}:pause`}
                                disabled={busy !== null}
                                onClick={() => void run(round, 'pause')}
                              >
                                Pause
                              </Button>
                            ) : null}
                            {round.state === 'paused' ? (
                              <Button
                                type="button"
                                size="sm"
                                variant="secondary"
                                startIcon={<Play className="h-3.5 w-3.5" />}
                                loading={busy === `${round.id}:resume`}
                                disabled={busy !== null}
                                onClick={() => void run(round, 'resume')}
                              >
                                Resume
                              </Button>
                            ) : null}
                            <Button
                              type="button"
                              size="sm"
                              variant="ghost"
                              startIcon={<Ban className="h-3.5 w-3.5" />}
                              disabled={busy !== null}
                              onClick={() => setCancelling(round)}
                            >
                              Cancel
                            </Button>
                          </div>
                        ) : null}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
        {!canSend && rounds.some((round) => round.state !== 'completed' && round.state !== 'cancelled') ? (
          <p className="text-xs text-admin-fg-muted">Pausing, resuming and cancelling a round need the system administrator permission.</p>
        ) : null}
      </CardContent>

      <BillingConfirmDialog
        open={cancelling !== null}
        title={cancelling ? `Cancel round ${cancelling.number}?` : 'Cancel round?'}
        description="People who have not been emailed yet are dropped and can be chosen again by a later round. Messages already being sent finish as they are. A cancelled round cannot be restarted."
        confirmLabel="Cancel this round"
        cancelLabel="Keep it"
        variant="danger"
        loading={cancelling !== null && busy === `${cancelling.id}:cancel`}
        onConfirm={() => {
          if (cancelling) void run(cancelling, 'cancel');
        }}
        onCancel={() => setCancelling(null)}
      />
    </Card>
  );
}
