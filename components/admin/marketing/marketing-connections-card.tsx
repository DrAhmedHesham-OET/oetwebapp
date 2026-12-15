'use client';

import { useCallback, useEffect, useState } from 'react';
import { Plug } from 'lucide-react';

import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Input } from '@/components/admin/ui/input';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import { apiClient, isApiError } from '@/lib/api';

const BASE = '/v1/admin/marketing-analytics/connections';

type Connections = {
  ga4MeasurementId: string;
  metaPixelId: string;
  metaServerEnabled: boolean;
  ga4ServerEnabled: boolean;
  metaTestEventCode: string;
  tiktokPixelId: string;
  tiktokServerEnabled: boolean;
  tiktokTestEventCode: string;
  testAccounts: string;
  secrets: { name: string; configured: boolean; updatedAt: string | null; updatedBy: string | null }[];
  outbox: { status: string; count: number }[];
};

type TestResult = { destination: string; ok: boolean; message: string };

type SendSummary = { considered: number; sent: number; skipped: number; retrying: number; dead: number; note: string };

const TEXT_SETTINGS = [
  { key: 'marketing.ga4_measurement_id', field: 'ga4MeasurementId', label: 'Google Analytics measurement ID', hint: 'Starts with G-. Used on the Web App and for purchase events.' },
  { key: 'marketing.meta_pixel_id', field: 'metaPixelId', label: 'Meta Pixel (dataset) ID', hint: 'The number from Meta Events Manager. Blank keeps the Meta Pixel off.' },
  { key: 'marketing.meta_test_event_code', field: 'metaTestEventCode', label: 'Meta test event code', hint: 'Only while testing: paste the code from Events Manager > Test events. Blank for live.' },
  { key: 'marketing.tiktok_pixel_id', field: 'tiktokPixelId', label: 'TikTok Pixel ID', hint: 'From TikTok Events Manager. Blank keeps the TikTok Pixel off.' },
  { key: 'marketing.tiktok_test_event_code', field: 'tiktokTestEventCode', label: 'TikTok test event code', hint: 'Only while testing: paste the code from TikTok Events Manager > Test events. Blank for live.' },
  { key: 'marketing.test_accounts', field: 'testAccounts', label: 'Internal tester accounts', hint: 'Learner ids or sign-in emails, comma separated. Their orders are left out of every report and never sent to Meta or Google.' },
] as const;

const BOOL_SETTINGS = [
  { key: 'marketing.meta_server_events_enabled', field: 'metaServerEnabled', label: 'Send paid orders to Meta (Conversions API)', hint: 'Needs the Pixel ID and the access token below.' },
  { key: 'marketing.ga4_server_events_enabled', field: 'ga4ServerEnabled', label: 'Send paid orders and refunds to Google Analytics', hint: 'Needs the measurement ID and the API secret below.' },
  { key: 'marketing.tiktok_server_enabled', field: 'tiktokServerEnabled', label: 'Send paid orders to TikTok (Events API)', hint: 'Needs the TikTok Pixel ID and the Events API token below. Refunds are not sent.' },
] as const;

const SECRET_LABELS: Record<string, { label: string; hint: string }> = {
  meta_capi_token: { label: 'Meta Conversions API access token', hint: 'Events Manager > your dataset > Settings > Conversions API > Generate access token. Saved encrypted and never shown again.' },
  ga4_api_secret: { label: 'Google Analytics API secret', hint: 'Analytics Admin > Data streams > your stream > Measurement Protocol API secrets > Create. Saved encrypted and never shown again.' },
  tiktok_events_token: { label: 'TikTok Events API access token', hint: 'TikTok Events Manager > your pixel > Settings > Events API > Generate access token. Saved encrypted and never shown again.' },
};

/** Owner-only connection settings: tag IDs, the server-event switches, and the write-only secrets. Hides itself for anyone who cannot use it. */
export default function MarketingConnectionsCard() {
  const [data, setData] = useState<Connections | null>(null);
  const [hidden, setHidden] = useState(false);
  const [loadError, setLoadError] = useState(false);
  const [values, setValues] = useState<Record<string, string>>({});
  const [secretInputs, setSecretInputs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState<string | null>(null);
  const [summary, setSummary] = useState<SendSummary | null>(null);
  const [testResults, setTestResults] = useState<TestResult[] | null>(null);

  const load = useCallback(async () => {
    try {
      const result = await apiClient.get<Connections>(BASE);
      setData(result);
      setValues({
        ga4MeasurementId: result.ga4MeasurementId,
        metaPixelId: result.metaPixelId,
        metaTestEventCode: result.metaTestEventCode,
        tiktokPixelId: result.tiktokPixelId,
        tiktokTestEventCode: result.tiktokTestEventCode,
        testAccounts: result.testAccounts,
      });
      setLoadError(false);
    } catch (err) {
      // No permission hides the card; any other failure is shown so it is not mistaken for "nothing to configure".
      if (isApiError(err) && (err.status === 401 || err.status === 403)) setHidden(true);
      else setLoadError(true);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  async function run(id: string, action: () => Promise<unknown>, done: string) {
    setBusy(id);
    try {
      await action();
      toast.success(done);
      await load();
    } catch (err: any) {
      toast.error(err?.userMessage ?? err?.message ?? 'Could not save.');
    } finally {
      setBusy(null);
    }
  }

  if (hidden) return null;
  if (loadError) {
    return (
      <InlineAlert
        variant="error"
        title="Connection settings could not be loaded"
        action={<Button size="sm" variant="secondary" onClick={() => void load()}>Retry</Button>}
      >
        Nothing was changed.
      </InlineAlert>
    );
  }
  if (!data) return null;

  const outbox = Object.fromEntries(data.outbox.map((o) => [o.status, o.count]));

  return (
    <Card>
      <CardContent className="space-y-5 pt-6">
        <div className="flex items-center gap-2">
          <Plug className="h-4 w-4 text-admin-fg-muted" aria-hidden="true" />
          <h2 className="text-base font-semibold">Connections and test accounts</h2>
        </div>
        <p className="text-sm text-admin-fg-muted">
          Paid orders are sent from the sale ledger, once per order, and only for candidates who accepted the matching cookies. Secrets are saved encrypted and cannot be read back.
        </p>

        <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
          {TEXT_SETTINGS.map((s) => (
            <div key={s.key} className="space-y-1.5">
              <Input
                label={s.label}
                hint={s.hint}
                value={values[s.field] ?? ''}
                onChange={(e) => setValues({ ...values, [s.field]: e.target.value })}
              />
              <Button
                size="sm"
                variant="secondary"
                disabled={busy !== null}
                onClick={() => run(s.key, () => apiClient.put(`/v1/admin/tunables/${s.key}`, { value: (values[s.field] ?? '').trim() }), 'Saved.')}
              >
                {busy === s.key ? 'Saving…' : 'Save'}
              </Button>
            </div>
          ))}
        </div>

        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          {BOOL_SETTINGS.map((s) => {
            const on = data[s.field];
            return (
              <div key={s.key} className="rounded-lg border border-[var(--admin-border)] p-3">
                <p className="text-sm font-medium">{s.label}</p>
                <p className="text-xs text-admin-fg-muted">{s.hint}</p>
                <Button
                  size="sm"
                  className="mt-2"
                  variant={on ? 'secondary' : 'primary'}
                  disabled={busy !== null}
                  onClick={() => run(s.key, () => apiClient.put(`/v1/admin/tunables/${s.key}`, { value: on ? 'false' : 'true' }), on ? 'Switched off.' : 'Switched on.')}
                >
                  {on ? 'On: switch off' : 'Off: switch on'}
                </Button>
              </div>
            );
          })}
        </div>

        <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
          {data.secrets.map((secret) => {
            const meta = SECRET_LABELS[secret.name] ?? { label: secret.name, hint: '' };
            const typed = secretInputs[secret.name] ?? '';
            return (
              <div key={secret.name} className="space-y-1.5">
                <Input
                  label={meta.label}
                  hint={secret.configured ? `Saved ${secret.updatedAt ? new Date(secret.updatedAt).toLocaleString('en-GB', { timeZone: 'Africa/Cairo' }) : ''} by ${secret.updatedBy ?? 'an admin'}. Type a new value to replace it.` : meta.hint}
                  type="password"
                  autoComplete="off"
                  value={typed}
                  onChange={(e) => setSecretInputs({ ...secretInputs, [secret.name]: e.target.value })}
                />
                <div className="flex gap-2">
                  <Button
                    size="sm"
                    variant="secondary"
                    disabled={busy !== null || typed.trim().length === 0}
                    onClick={() => run(secret.name, async () => { await apiClient.put(`${BASE}/secrets/${secret.name}`, { value: typed.trim() }); setSecretInputs({ ...secretInputs, [secret.name]: '' }); }, 'Saved.')}
                  >
                    Save secret
                  </Button>
                  {secret.configured ? (
                    <Button size="sm" variant="ghost" disabled={busy !== null} onClick={() => run(secret.name, () => apiClient.put(`${BASE}/secrets/${secret.name}`, { value: '' }), 'Cleared.')}>
                      Clear
                    </Button>
                  ) : null}
                </div>
              </div>
            );
          })}
        </div>

        <div className="flex flex-wrap items-center gap-3 border-t border-[var(--admin-border)] pt-4">
          <Button
            size="sm"
            variant="secondary"
            disabled={busy !== null}
            onClick={() => run('send-now', async () => setSummary(await apiClient.post<SendSummary>(`${BASE}/send-now`)), 'Pass finished.')}
          >
            {busy === 'send-now' ? 'Sending…' : 'Send due events now'}
          </Button>
          <Button
            size="sm"
            variant="secondary"
            disabled={busy !== null}
            onClick={() => run('test-events', async () => setTestResults(await apiClient.post<TestResult[]>(`${BASE}/test-events`)), 'Test events sent.')}
          >
            {busy === 'test-events' ? 'Sending…' : 'Send a test event to Meta, Google and TikTok'}
          </Button>
          <p className="text-xs text-admin-fg-muted">
            Server events so far: {outbox.mkt_out_sent ?? 0} sent, {outbox.mkt_out_pending ?? 0} waiting, {outbox.mkt_out_skipped ?? 0} skipped (no consent), {outbox.mkt_out_dead ?? 0} failed.
          </p>
        </div>
        {testResults ? (
          <div className="space-y-2">
            {testResults.map((r) => (
              <InlineAlert key={r.destination} variant={r.ok ? 'success' : 'error'}>
                <strong>{r.destination}:</strong> {r.message}
              </InlineAlert>
            ))}
          </div>
        ) : null}
        {summary ? (
          <InlineAlert variant="info">
            {summary.note} Considered {summary.considered}: {summary.sent} sent, {summary.skipped} skipped, {summary.retrying} will retry, {summary.dead} failed.
          </InlineAlert>
        ) : null}
      </CardContent>
    </Card>
  );
}
