'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { ChevronLeft, ChevronRight, RefreshCw } from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { NativeSelect } from '@/components/admin/ui/native-select';
import {
  fetchEmailCampaignRecipients,
  type EmailCampaignRecipientPage,
  type EmailCampaignRoundView,
} from '@/lib/api/admin-email-campaigns';
import { DELIVERY_LEGEND, RECIPIENT_STATUS_LABEL, errorMessage, formatLondon, formatNumber, recipientStatusTone } from './shared';

const PAGE_SIZE = 50;

const STATUS_OPTIONS = [
  { value: '', label: 'Every status' },
  ...Object.entries(RECIPIENT_STATUS_LABEL).map(([value, label]) => ({ value, label })),
];

const headCell = 'whitespace-nowrap px-2.5 py-2 text-left text-xs font-semibold text-admin-fg-muted';

/** The per-person log: one line per address per round, with where each one stands. Full addresses, for admins only. */
export function RecipientLog({ campaignId, rounds }: { campaignId: string; rounds: EmailCampaignRoundView[] }) {
  const [roundId, setRoundId] = useState('');
  const [status, setStatus] = useState('');
  const [page, setPage] = useState(1);
  const [data, setData] = useState<EmailCampaignRecipientPage | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const ticketRef = useRef(0);

  const load = useCallback(async () => {
    ticketRef.current += 1;
    const ticket = ticketRef.current;
    setLoading(true);
    setError(null);
    try {
      const result = await fetchEmailCampaignRecipients(campaignId, { roundId, status, page, pageSize: PAGE_SIZE });
      if (ticket === ticketRef.current) setData(result);
    } catch (err) {
      if (ticket === ticketRef.current) setError(errorMessage(err, 'The recipient log could not be loaded.'));
    } finally {
      if (ticket === ticketRef.current) setLoading(false);
    }
  }, [campaignId, roundId, status, page]);

  useEffect(() => {
    void load();
  }, [load]);

  const total = data?.total ?? 0;
  const pageSize = data?.pageSize ?? PAGE_SIZE;
  const pageCount = Math.max(1, Math.ceil(total / pageSize));
  const first = total === 0 ? 0 : (page - 1) * pageSize + 1;
  const last = Math.min(total, page * pageSize);

  const roundOptions = [
    { value: '', label: 'Every round' },
    ...rounds.map((round) => ({ value: round.id, label: `Round ${round.number} (${formatNumber(round.intendedCount)} people)` })),
  ];

  return (
    <Card>
      <CardHeader>
        <CardTitle>Recipient log</CardTitle>
        <Button
          type="button"
          size="sm"
          variant="secondary"
          loading={loading}
          loadingText="Refreshing..."
          startIcon={<RefreshCw className="h-3.5 w-3.5" />}
          onClick={() => void load()}
        >
          Refresh
        </Button>
      </CardHeader>
      <CardContent className="space-y-3">
        <p className="text-xs text-admin-fg-muted">{DELIVERY_LEGEND}</p>
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
          <NativeSelect
            label="Round"
            value={roundId}
            options={roundOptions}
            onChange={(event) => {
              setRoundId(event.target.value);
              setPage(1);
            }}
          />
          <NativeSelect
            label="Status"
            value={status}
            options={STATUS_OPTIONS}
            onChange={(event) => {
              setStatus(event.target.value);
              setPage(1);
            }}
          />
        </div>

        {error ? (
          <p role="alert" className="text-sm text-[var(--admin-danger)]">
            {error}
          </p>
        ) : null}

        <div className="overflow-x-auto rounded-admin border border-admin-border">
          <table className="min-w-full text-sm">
            <caption className="sr-only">People emailed by this campaign, one line per address per round</caption>
            <thead className="bg-admin-bg-subtle">
              <tr>
                <th scope="col" className={headCell}>
                  Email
                </th>
                <th scope="col" className={headCell}>
                  Round
                </th>
                <th scope="col" className={headCell}>
                  Status
                </th>
                <th scope="col" className={headCell}>
                  Problem
                </th>
                <th scope="col" className={headCell}>
                  Sent
                </th>
                <th scope="col" className={headCell}>
                  Delivered
                </th>
                <th scope="col" className={headCell}>
                  Clicked
                </th>
                <th scope="col" className={headCell}>
                  Unsubscribed
                </th>
                <th scope="col" className={`${headCell} text-right`}>
                  Tries
                </th>
              </tr>
            </thead>
            <tbody>
              {(data?.items ?? []).map((row) => (
                <tr key={row.id} className="border-t border-admin-border align-top">
                  <td className="px-2.5 py-2 break-all">{row.email}</td>
                  <td className="whitespace-nowrap px-2.5 py-2">#{row.roundNumber}</td>
                  <td className="px-2.5 py-2">
                    <Badge variant={recipientStatusTone(row.status)}>{RECIPIENT_STATUS_LABEL[row.status] ?? row.status}</Badge>
                  </td>
                  <td className="min-w-[12rem] px-2.5 py-2 text-xs text-admin-fg-muted">
                    {row.errorCode || row.errorMessage ? (
                      <>
                        {row.errorCode ? <span className="font-mono">{row.errorCode}</span> : null}
                        {row.errorMessage ? <span className="block">{row.errorMessage}</span> : null}
                      </>
                    ) : (
                      '-'
                    )}
                  </td>
                  <td className="whitespace-nowrap px-2.5 py-2 text-xs">{formatLondon(row.sentAt)}</td>
                  <td className="whitespace-nowrap px-2.5 py-2 text-xs">{formatLondon(row.deliveredAt)}</td>
                  <td className="whitespace-nowrap px-2.5 py-2 text-xs">{formatLondon(row.clickedAt)}</td>
                  <td className="whitespace-nowrap px-2.5 py-2 text-xs">{formatLondon(row.unsubscribedAt)}</td>
                  <td className="px-2.5 py-2 text-right tabular-nums">{row.attempts}</td>
                </tr>
              ))}
              {!loading && (data?.items.length ?? 0) === 0 ? (
                <tr>
                  <td colSpan={9} className="px-2.5 py-6 text-center text-sm text-admin-fg-muted">
                    {total === 0 && !roundId && !status ? 'Nobody has been queued yet.' : 'No one matches these filters.'}
                  </td>
                </tr>
              ) : null}
            </tbody>
          </table>
        </div>

        <div className="flex flex-wrap items-center justify-between gap-2">
          <p className="text-xs text-admin-fg-muted" role="status">
            {total === 0 ? 'No lines' : `Showing ${formatNumber(first)} to ${formatNumber(last)} of ${formatNumber(total)}`}
          </p>
          <div className="flex items-center gap-2">
            <Button
              type="button"
              size="sm"
              variant="secondary"
              disabled={page <= 1 || loading}
              startIcon={<ChevronLeft className="h-3.5 w-3.5" />}
              onClick={() => setPage((current) => Math.max(1, current - 1))}
            >
              Previous
            </Button>
            <span className="text-xs text-admin-fg-muted">
              Page {formatNumber(page)} of {formatNumber(pageCount)}
            </span>
            <Button
              type="button"
              size="sm"
              variant="secondary"
              disabled={page >= pageCount || loading}
              endIcon={<ChevronRight className="h-3.5 w-3.5" />}
              onClick={() => setPage((current) => Math.min(pageCount, current + 1))}
            >
              Next
            </Button>
          </div>
        </div>
      </CardContent>
    </Card>
  );
}
