'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { toast } from '@/components/ui/toaster';
import { probeAnthropicCredit, type PipelineEntitlements } from '@/lib/api/ai-pipelines';

/**
 * Credits &amp; entitlements: API credits and Cloud Session Credits are reported SEPARATELY and never summed
 * (owner directive 2026-10-15). Every figure is computed internally from operator-entered grants minus tracked
 * spend, and the panel says so — neither Anthropic nor OpenAI exposes a balance API, so nothing here is
 * provider-verified.
 */
export function CreditEntitlementsPanel({
  entitlements,
  onProbed,
}: {
  entitlements: PipelineEntitlements | null | undefined;
  onProbed: () => void;
}) {
  const [probing, setProbing] = useState(false);

  async function probe(force: boolean) {
    setProbing(true);
    try {
      const result = await probeAnthropicCredit(force);
      if (result.creditAvailable === true) toast.success('Anthropic accepted a minimal request: credit is available.');
      else if (result.creditAvailable === false) toast.error('Anthropic reports the credit balance is too low.');
      else toast.info(result.detail ?? 'The credit state could not be determined.');
      onProbed();
    } catch (err) {
      const e = err as { userMessage?: string; message?: string };
      toast.error(e?.userMessage || e?.message || 'The probe failed.');
    } finally {
      setProbing(false);
    }
  }

  const probeResult = entitlements?.creditProbe ?? null;

  return (
    <div className="space-y-4">
      <div className="grid gap-4 lg:grid-cols-2">
        {(entitlements?.apiCredits ?? []).map((bucket) => (
          <BucketCard key={bucket.kind} bucket={bucket} tone="api" />
        ))}
        {(entitlements?.sessionCredits ?? []).map((bucket) => (
          <BucketCard key={bucket.kind} bucket={bucket} tone="session" />
        ))}
        {!entitlements && <p className="text-sm text-admin-fg-muted">Entitlements are loading.</p>}
      </div>

      {entitlements?.note && <p className="text-2xs text-admin-fg-muted">{entitlements.note}</p>}

      <Card>
        <CardContent className="space-y-2 p-4">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <p className="font-semibold text-admin-fg-strong">Anthropic credit probe</p>
            <div className="flex gap-2">
              <Button variant="outline" size="sm" onClick={() => void probe(false)} disabled={probing}>
                {probing ? 'Probing…' : 'Check availability'}
              </Button>
              <Button variant="ghost" size="sm" onClick={() => void probe(true)} disabled={probing}>
                Force re-check
              </Button>
            </div>
          </div>
          <p className="text-sm text-admin-fg-default">
            {probeResult
              ? `${probeLabel((probeResult.status ?? '').toLowerCase())}${probeResult.detail ? ` — ${probeResult.detail}` : ''} (checked ${new Date(probeResult.checkedAt).toLocaleString()}${probeResult.httpStatus ? `, HTTP ${probeResult.httpStatus}` : ''})`
              : 'Not probed yet. The probe sends one minimal request with the configured Anthropic key.'}
          </p>
          <p className="text-2xs text-admin-fg-muted">
            Anthropic exposes no credit-balance API, so this can only report <strong>available</strong>,{' '}
            <strong>exhausted</strong> or <strong>unknown</strong> — never an amount. A successful probe costs a
            negligible amount. When the credit cannot be verified, the runtime guard demotes the paid API behind
            Claude Max rather than assuming the API is free.
          </p>
        </CardContent>
      </Card>
    </div>
  );
}

function BucketCard({
  bucket,
  tone,
}: {
  bucket: PipelineEntitlements['apiCredits'][number];
  tone: 'api' | 'session';
}) {
  return (
    <Card>
      <CardContent className="space-y-2 p-4">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <p className="font-semibold text-admin-fg-strong">{bucket.label}</p>
          <Badge variant={tone === 'api' ? 'info' : 'muted'}>
            {tone === 'api' ? 'Drives the paid-API guard' : 'Kept separate — never summed with API credits'}
          </Badge>
        </div>
        <dl className="grid gap-2 text-sm sm:grid-cols-2">
          <Metric label="Allocated" value={fmtUsd(bucket.allocatedUsd)} />
          <Metric label="Consumed" value={fmtUsd(bucket.consumedUsd)} />
          <Metric
            label="Estimated remaining"
            value={bucket.remainingUsd === null ? 'Unknown' : fmtUsd(bucket.remainingUsd)}
          />
          <Metric
            label="Next renewal / expiry"
            value={
              bucket.nextRenewalOrExpiryAt
                ? `${new Date(bucket.nextRenewalOrExpiryAt).toLocaleDateString()}${bucket.renewalMonths ? ` · every ${bucket.renewalMonths} month(s)` : ''}`
                : 'Unknown'
            }
          />
          <Metric label="Active grants" value={bucket.activeGrants.toLocaleString()} />
          <Metric label="Provider-verified" value={bucket.providerVerified ? 'Yes' : 'No — computed internally'} />
        </dl>
        {tone === 'api' && bucket.allocatedUsd <= 0 && (
          <p className="text-2xs text-admin-danger">
            No API credit is recorded, so the paid API cannot be verified as funded. Until a grant is entered the
            guard demotes the paid API behind Claude Max.
          </p>
        )}
        {bucket.nextRenewalOrExpiryAt && new Date(bucket.nextRenewalOrExpiryAt) <= new Date() && (
          <p className="text-2xs text-admin-danger">
            The expected renewal/expiry date has passed. Confirm the new allocation in Anthropic Console and record
            it — the balance is unconfirmed until then.
          </p>
        )}
      </CardContent>
    </Card>
  );
}

function Metric({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <dt className="text-2xs uppercase tracking-wider text-admin-fg-muted">{label}</dt>
      <dd className="tabular-nums text-admin-fg-default">{value}</dd>
    </div>
  );
}

function probeLabel(status: string): string {
  switch (status) {
    case 'available':
      return 'Credit available';
    case 'exhausted':
      return 'Credit exhausted';
    case 'keyinvalid':
      return 'Stored key rejected';
    case 'keymissing':
      return 'No key configured';
    case 'ratelimited':
      return 'Throttled — state unknown';
    case 'unreachable':
      return 'Could not reach Anthropic';
    default:
      return 'State unknown';
  }
}

function fmtUsd(n: number): string {
  const abs = Math.abs(n);
  const digits = abs >= 100 ? 2 : abs >= 1 ? 2 : 4;
  return `$${n.toFixed(digits)}`;
}
