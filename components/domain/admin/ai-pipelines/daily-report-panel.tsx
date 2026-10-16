'use client';

import { useCallback, useEffect, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Input } from '@/components/admin/ui/input';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { Switch } from '@/components/admin/ui/switch';
import { toast } from '@/components/ui/toaster';
import {
  downloadAiReportAttachment,
  fetchAiReportHistory,
  fetchAiReportSettings,
  generateAiReport,
  resendAiReportDelivery,
  saveAiReportSettings,
  type AiReportRunView,
  type AiReportSettings,
} from '@/lib/api/ai-reports';

/**
 * The automated Daily AI Cost &amp; Usage Report (owner directive 2026-10-15): schedule, recipients, manual
 * generation and resend, report history, per-recipient delivery logs and PDF/CSV downloads.
 *
 * The two default owner addresses each receive the full report independently; a delivery failure to one never
 * stops the other, and every attempt is logged per recipient.
 */
export function DailyReportPanel() {
  const [settings, setSettings] = useState<AiReportSettings | null>(null);
  const [runs, setRuns] = useState<AiReportRunView[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const [enabled, setEnabled] = useState(true);
  const [sendHour, setSendHour] = useState(23);
  const [sendMinute, setSendMinute] = useState(59);
  const [recipients, setRecipients] = useState<string[]>([]);
  const [newRecipient, setNewRecipient] = useState('');

  const load = useCallback(async () => {
    setError(null);
    try {
      const [s, h] = await Promise.all([fetchAiReportSettings(), fetchAiReportHistory(30)]);
      setSettings(s);
      setEnabled(s.enabled);
      setSendHour(s.sendHourCairo);
      setSendMinute(s.sendMinuteCairo);
      setRecipients(s.recipients);
      setRuns(h.runs);
    } catch (err) {
      setError(errorText(err));
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  async function save() {
    setBusy(true);
    try {
      await saveAiReportSettings({ enabled, sendHourCairo: sendHour, sendMinuteCairo: sendMinute, recipients });
      toast.success('Daily report settings saved.');
      await load();
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  async function generate(send: boolean) {
    setBusy(true);
    try {
      const result = await generateAiReport({ send });
      toast.success(send ? `Report for ${result.periodLabel} generated and sent.` : `Report for ${result.periodLabel} generated.`);
      await load();
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  async function resend(deliveryId: string) {
    setBusy(true);
    try {
      await resendAiReportDelivery(deliveryId);
      toast.success('Resent.');
      await load();
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  async function download(run: AiReportRunView, kind: 'pdf' | 'csv') {
    try {
      await downloadAiReportAttachment(run.id, kind, `ai-cost-report-${run.periodLabel.split(' ')[0]}.${kind}`);
    } catch (err) {
      toast.error(errorText(err));
    }
  }

  if (error) {
    return (
      <Card surface="tinted-danger">
        <CardContent className="p-4 text-sm text-admin-danger" role="alert">{error}</CardContent>
      </Card>
    );
  }

  if (!settings) return <Skeleton className="h-56 w-full" />;

  return (
    <div className="space-y-4">
      <Card>
        <CardContent className="space-y-4 p-4">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div className="flex items-center gap-3">
              <Switch checked={enabled} onCheckedChange={setEnabled} aria-label="Enable the daily report" />
              <div>
                <p className="text-sm font-medium text-admin-fg-strong">Send the report automatically every day</p>
                <p className="text-2xs text-admin-fg-muted">
                  Covers the same Cairo calendar day (00:00 to the reporting cutoff ~23:59), with 7-day and 30-day comparisons.
                </p>
              </div>
            </div>
            <Badge variant="info">Timezone: {settings.timeZone}</Badge>
          </div>

          <div className="grid gap-3 sm:grid-cols-3">
            <NativeSelect
              label="Send hour (Cairo)"
              value={String(sendHour)}
              onChange={(e) => setSendHour(Number(e.target.value))}
            >
              {Array.from({ length: 24 }, (_, h) => (
                <option key={h} value={h}>{String(h).padStart(2, '0')}</option>
              ))}
            </NativeSelect>
            <NativeSelect
              label="Send minute (Cairo)"
              value={String(sendMinute)}
              onChange={(e) => setSendMinute(Number(e.target.value))}
            >
              {Array.from({ length: 60 }, (_, m) => (
                <option key={m} value={m}>{String(m).padStart(2, '0')}</option>
              ))}
            </NativeSelect>
            <div>
              <p className="text-2xs uppercase tracking-wider text-admin-fg-muted">Default</p>
              <p className="text-sm text-admin-fg-default">
                {String(settings.defaults.sendHourCairo).padStart(2, '0')}:{String(settings.defaults.sendMinuteCairo).padStart(2, '0')} · {settings.defaults.recipients.join(', ')}
              </p>
            </div>
          </div>

          <div className="space-y-2">
            <p className="text-2xs uppercase tracking-wider text-admin-fg-muted">Recipients</p>
            <div className="flex flex-wrap gap-2">
              {recipients.length === 0 && <span className="text-sm text-admin-fg-muted">None — the report will not be sent.</span>}
              {recipients.map((r) => (
                <span key={r} className="flex items-center gap-2 rounded-admin-md border border-admin-border px-2 py-1 text-sm">
                  {r}
                  <button
                    type="button"
                    className="text-admin-danger"
                    aria-label={`Remove ${r}`}
                    onClick={() => setRecipients((prev) => prev.filter((x) => x !== r))}
                  >
                    ×
                  </button>
                </span>
              ))}
            </div>
            <div className="flex gap-2">
              <Input
                value={newRecipient}
                onChange={(e) => setNewRecipient(e.target.value)}
                placeholder="name@example.com"
                aria-label="Add a recipient"
              />
              <Button
                variant="outline"
                size="sm"
                onClick={() => {
                  const value = newRecipient.trim();
                  if (!value.includes('@')) {
                    toast.error('Enter a valid email address.');
                    return;
                  }
                  setRecipients((prev) => (prev.some((x) => x.toLowerCase() === value.toLowerCase()) ? prev : [...prev, value]));
                  setNewRecipient('');
                }}
              >
                Add
              </Button>
            </div>
          </div>

          <div className="flex flex-wrap gap-2">
            <Button variant="primary" size="sm" onClick={() => void save()} disabled={busy}>
              Save settings
            </Button>
            <Button variant="outline" size="sm" onClick={() => void generate(false)} disabled={busy}>
              Generate now
            </Button>
            <Button variant="outline" size="sm" onClick={() => void generate(true)} disabled={busy}>
              Generate &amp; send now
            </Button>
          </div>
          <p className="text-2xs text-admin-fg-muted">
            Every email contains the executive summary in the body plus the full PDF report and the detailed CSV as
            attachments, with the exact reporting period, timezone, generation timestamp and data freshness.
          </p>
        </CardContent>
      </Card>

      <Card>
        <CardContent className="space-y-3 p-4">
          <p className="font-semibold text-admin-fg-strong">Report history &amp; per-recipient delivery</p>
          {!runs || runs.length === 0 ? (
            <p className="text-sm text-admin-fg-muted">No reports generated yet.</p>
          ) : (
            <div className="space-y-3">
              {runs.map((run) => (
                <div key={run.id} className="rounded-admin-lg border border-admin-border p-3">
                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <div>
                      <p className="text-sm font-medium text-admin-fg-strong">{run.periodLabel}</p>
                      <p className="text-2xs text-admin-fg-muted">
                        {run.trigger} · generated {new Date(run.generatedAt).toLocaleString()} · data as of{' '}
                        {new Date(run.dataFreshnessAt).toLocaleString()}
                        {run.alertCount > 0 ? ` · ${run.alertCount} alert(s)` : ''}
                      </p>
                    </div>
                    <div className="flex items-center gap-2">
                      <Badge variant={run.status === 'succeeded' ? 'success' : run.status === 'partial' ? 'warning' : 'danger'}>
                        {run.status}
                      </Badge>
                      {run.hasPdf && (
                        <Button variant="ghost" size="sm" onClick={() => void download(run, 'pdf')}>PDF</Button>
                      )}
                      {run.hasCsv && (
                        <Button variant="ghost" size="sm" onClick={() => void download(run, 'csv')}>CSV</Button>
                      )}
                    </div>
                  </div>
                  {run.error && <p className="mt-1 text-2xs text-admin-danger">{run.error}</p>}
                  {run.deliveries.length > 0 && (
                    <ul className="mt-2 space-y-1">
                      {run.deliveries.map((d) => (
                        <li key={d.id} className="flex flex-wrap items-center gap-2 text-2xs text-admin-fg-muted">
                          <Badge variant={d.status === 'sent' ? 'success' : 'danger'}>{d.status}</Badge>
                          <span className="text-admin-fg-default">{d.recipient}</span>
                          <span>attempted {new Date(d.attemptedAt).toLocaleString()}</span>
                          {d.errorMessage && <span className="text-admin-danger">{d.errorMessage}</span>}
                          {d.status !== 'sent' && (
                            <Button variant="ghost" size="sm" onClick={() => void resend(d.id)} disabled={busy}>
                              Resend
                            </Button>
                          )}
                        </li>
                      ))}
                    </ul>
                  )}
                </div>
              ))}
            </div>
          )}
        </CardContent>
      </Card>
    </div>
  );
}

function errorText(err: unknown): string {
  const e = err as { userMessage?: string; message?: string };
  return e?.userMessage || e?.message || 'Something went wrong.';
}
