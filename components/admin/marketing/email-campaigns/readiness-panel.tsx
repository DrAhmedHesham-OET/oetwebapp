'use client';

import { useState, type ReactNode } from 'react';
import Link from 'next/link';
import { AlertTriangle, CheckCircle2, RefreshCw, ShieldCheck, XCircle } from 'lucide-react';

import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { toast } from '@/components/ui/toaster';
import {
  runEmailCampaignDnsCheck,
  type EmailCampaignDnsReport,
  type EmailCampaignReadiness,
} from '@/lib/api/admin-email-campaigns';
import { AUDIENCE_OPTIONS, TUNABLES_PATH, errorMessage, formatLondon, formatNumber } from './shared';

type Tone = 'ok' | 'warn' | 'bad';

function CheckRow({ tone, title, children }: { tone: Tone; title: string; children: ReactNode }) {
  const Icon = tone === 'ok' ? CheckCircle2 : tone === 'warn' ? AlertTriangle : XCircle;
  const color =
    tone === 'ok' ? 'text-[var(--admin-success-active)]' : tone === 'warn' ? 'text-[var(--admin-warning-active)]' : 'text-[var(--admin-danger-active)]';
  return (
    <li className="flex items-start gap-2.5 border-t border-admin-border py-2.5 first:border-t-0">
      <Icon className={`mt-0.5 h-4 w-4 shrink-0 ${color}`} aria-hidden="true" />
      <div className="min-w-0 text-sm">
        <p className="font-medium text-admin-fg-strong">
          {title}
          <span className="sr-only">{tone === 'ok' ? ' (ready)' : tone === 'warn' ? ' (needs attention)' : ' (blocking)'}</span>
        </p>
        <div className="text-xs text-admin-fg-muted">{children}</div>
      </div>
    </li>
  );
}

/**
 * What stands between "Save" and a real send: the owner's switch, the mail provider, the sender identity and the allowance the
 * provider still has. Every value here is edited under Admin > Settings > All backend tunables > Email campaigns.
 */
export function ReadinessPanel({
  readiness,
  loading,
  error,
  onReload,
  canConfigure,
}: {
  readiness: EmailCampaignReadiness | null;
  loading: boolean;
  error: string | null;
  onReload: () => void;
  canConfigure: boolean;
}) {
  const [dns, setDns] = useState<EmailCampaignDnsReport | null>(null);
  const [dnsBusy, setDnsBusy] = useState(false);
  const [dnsError, setDnsError] = useState<string | null>(null);

  const runDns = async () => {
    setDnsBusy(true);
    setDnsError(null);
    try {
      setDns(await runEmailCampaignDnsCheck());
    } catch (err) {
      const message = errorMessage(err, 'The domain check could not be run.');
      setDnsError(message);
      toast.error(message, { id: 'email-campaign-dns-error' });
    } finally {
      setDnsBusy(false);
    }
  };

  const capacity = readiness?.capacity;
  const audience = AUDIENCE_OPTIONS.find((option) => option.value === readiness?.defaultAudience);

  return (
    <Card>
      <CardHeader>
        <CardTitle>Sending readiness</CardTitle>
        <Button
          type="button"
          size="sm"
          variant="secondary"
          loading={loading}
          loadingText="Refreshing..."
          startIcon={<RefreshCw className="h-3.5 w-3.5" />}
          onClick={onReload}
        >
          Refresh
        </Button>
      </CardHeader>
      <CardContent className="space-y-4">
        {error ? (
          <p role="alert" className="text-sm text-[var(--admin-danger-active)]">
            {error}
          </p>
        ) : null}
        {!readiness && loading ? (
          <p role="status" className="text-sm text-admin-fg-muted">
            Loading...
          </p>
        ) : null}

        {readiness && capacity ? (
          <ul>
            <CheckRow tone={readiness.sendingEnabled ? 'ok' : 'warn'} title={readiness.sendingEnabled ? 'Real sending is ON' : 'Real sending is OFF'}>
              {readiness.sendingEnabled
                ? 'Approved rounds are delivered to candidates.'
                : 'Test emails still work. Switch on "Allow real campaign sends" in All backend tunables > Email campaigns when you are ready. Nothing queued is lost while it is off.'}
            </CheckRow>
            <CheckRow tone={readiness.emailProviderConfigured ? 'ok' : 'bad'} title="Email provider">
              {readiness.emailProviderConfigured ? 'The server has a mail provider configured.' : 'The email provider is not configured on this server.'}
            </CheckRow>
            <CheckRow tone={readiness.publicAddressesConfigured ? 'ok' : 'bad'} title="Public addresses">
              {readiness.publicAddressesConfigured
                ? 'The public Web App and API addresses are set, so every link in the email can be built.'
                : 'The public Web App and API addresses are not set, so links in the email cannot be built.'}
            </CheckRow>
            <CheckRow tone={readiness.senderAddress ? 'ok' : 'bad'} title="Sender">
              {readiness.senderAddress ? (
                <>
                  <span className="text-admin-fg-default">
                    {readiness.senderName ? `${readiness.senderName} ` : ''}&lt;{readiness.senderAddress}&gt;
                  </span>
                  . Reply-to: {readiness.replyTo || 'not set'}. Footer support address: {readiness.supportEmail || 'not set'}. Header name:{' '}
                  {readiness.brandName || 'not set'}
                  {readiness.footerCredit ? `. Footer credit: ${readiness.footerCredit}` : ''}.
                </>
              ) : (
                'No marketing sender address is configured.'
              )}
            </CheckRow>
            <CheckRow tone={capacity.ready && capacity.available > 0 ? 'ok' : 'bad'} title={`Provider allowance (${capacity.provider || 'mail provider'})`}>
              {capacity.problem ? (
                <span className="text-[var(--admin-danger-active)]">{capacity.problem}</span>
              ) : (
                <>
                  <span className="font-semibold text-admin-fg-default">{formatNumber(capacity.available)} emails usable now.</span> You entered{' '}
                  {formatNumber(capacity.entered)} left as of {capacity.asOf ?? 'an unknown date'}, minus {formatNumber(capacity.sentSince)} campaign
                  emails sent since, {formatNumber(capacity.queued)} queued, and {formatNumber(capacity.reserve)} kept back for sign-in codes.
                  {capacity.renewsOn ? ` The allowance renews on ${capacity.renewsOn}.` : ''}
                </>
              )}
            </CheckRow>
            <CheckRow tone="ok" title="Limits and defaults">
              Sending speed {formatNumber(readiness.sendsPerMinute)} per minute. Poster limit {formatNumber(readiness.imageMaxKb)} KB. New campaigns default to:{' '}
              {audience?.title ?? readiness.defaultAudience}.
            </CheckRow>
          </ul>
        ) : null}

        <div className="flex flex-wrap items-center gap-3 border-t border-admin-border pt-3">
          {canConfigure ? (
            <Button asChild size="sm" variant="secondary">
              <Link href={TUNABLES_PATH}>Open email campaign settings</Link>
            </Button>
          ) : (
            <span className="text-xs text-admin-fg-muted">
              A system administrator changes these in Admin &gt; Settings &gt; All backend tunables &gt; Email campaigns.
            </span>
          )}
          {canConfigure ? <span className="text-xs text-admin-fg-muted">On that page, search for &quot;Email campaigns&quot;.</span> : null}
        </div>

        <div className="space-y-3 border-t border-admin-border pt-3">
          <div className="flex flex-wrap items-center gap-3">
            <Button
              type="button"
              size="sm"
              variant="secondary"
              loading={dnsBusy}
              loadingText="Checking..."
              startIcon={<ShieldCheck className="h-3.5 w-3.5" />}
              onClick={() => void runDns()}
            >
              Check domain email security (SPF / DKIM / DMARC)
            </Button>
            <span className="text-xs text-admin-fg-muted">Reads the sender domain&apos;s public DNS records. Changes nothing.</span>
          </div>
          {dnsError ? (
            <p role="alert" className="text-sm text-[var(--admin-danger-active)]">
              {dnsError}
            </p>
          ) : null}
          {dns ? (
            <div className="space-y-1">
              <p className="text-xs text-admin-fg-muted">
                Domain {dns.domain || '(none)'} checked {formatLondon(dns.checkedAt)}.
              </p>
              <ul>
                {dns.records.map((record) => (
                  <CheckRow key={record.name} tone={record.found ? (record.advice ? 'warn' : 'ok') : 'bad'} title={`${record.name}: ${record.found ? 'found' : 'missing'}`}>
                    <span className="block">{record.check}</span>
                    {record.value ? <span className="block break-all font-mono text-2xs text-admin-fg-default">{record.value}</span> : null}
                    {record.advice ? <span className="block">{record.advice}</span> : null}
                  </CheckRow>
                ))}
              </ul>
            </div>
          ) : null}
        </div>
      </CardContent>
    </Card>
  );
}
