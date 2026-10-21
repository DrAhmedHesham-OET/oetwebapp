'use client';

/**
 * Model probe for one Claude Max account (owner directive 2026-10-21). One tiny real call on ONE model id
 * at ONE effort, sent straight to that account's sidecar, so the owner can prove that a model (for example
 * claude-haiku-5-5) is really served by that account's subscription BEFORE it is saved as a pipeline step.
 *
 * It writes nothing, never runs on a schedule and never runs in CI: it is an admin click, and it costs a
 * few output tokens of the account's subscription. A refusal ("this model is not on your plan") is a
 * normal answer, not a failure of the platform.
 */

import { useState } from 'react';
import { FlaskConical } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Input } from '@/components/admin/ui/input';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { toast } from '@/components/ui/toaster';
import { probeSubscriptionModel, type ClaudeModelProbeResult } from '@/lib/api/ai-pipelines';

const EFFORT_OPTIONS = [
  { value: '', label: 'Default (high)' },
  { value: 'low', label: 'Low' },
  { value: 'medium', label: 'Medium' },
  { value: 'high', label: 'High' },
  { value: 'xhigh', label: 'Extra high' },
  { value: 'max', label: 'Max' },
];

const STATUS_BADGE: Record<string, { variant: 'success' | 'warning' | 'danger' | 'muted'; label: string }> = {
  ok: { variant: 'success', label: 'Model works' },
  unsupported_model: { variant: 'danger', label: 'Model refused' },
  empty: { variant: 'warning', label: 'Empty answer' },
  quota: { variant: 'warning', label: 'Account at its limit' },
  auth: { variant: 'danger', label: 'Login expired' },
  busy: { variant: 'muted', label: 'Account busy' },
  outdated_sidecar: { variant: 'warning', label: 'Sidecar too old' },
  unreachable: { variant: 'danger', label: 'Sidecar unreachable' },
  invalid_model: { variant: 'danger', label: 'Bad model id' },
  invalid_effort: { variant: 'danger', label: 'Bad effort' },
};

export function ClaudeModelProbePanel({ providerCode }: { providerCode: string }) {
  const [model, setModel] = useState('');
  const [effort, setEffort] = useState('');
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<ClaudeModelProbeResult | null>(null);

  async function probe() {
    setBusy(true);
    try {
      const res = await probeSubscriptionModel(providerCode, { model, effort });
      setResult(res);
      if (res.status === 'ok') {
        toast.success(
          `${res.model} answered on this account${res.servedModel && res.servedModel !== res.model ? ` (served by ${res.servedModel})` : ''}.`,
        );
      } else {
        toast.error(res.message ?? 'The model could not be tested.');
      }
    } catch (err) {
      const e = err as { userMessage?: string; message?: string };
      toast.error(e?.userMessage || e?.message || 'The model could not be tested.');
    } finally {
      setBusy(false);
    }
  }

  const badge = result ? (STATUS_BADGE[result.status] ?? { variant: 'muted' as const, label: result.status }) : null;

  return (
    <div className="space-y-2 rounded-md border border-admin-border p-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="flex items-center gap-1.5 text-xs font-medium text-admin-fg-strong">
          <FlaskConical className="h-3.5 w-3.5" aria-hidden="true" />
          Test a model on this account
        </span>
        {badge && <Badge variant={badge.variant}>{badge.label}</Badge>}
      </div>

      <p className="text-2xs text-admin-fg-muted">
        One small live call on this account, on the model id you name. Use it before saving a cheaper model
        (for example <code>claude-haiku-5-5</code>) as a pipeline step, so you know the subscription really
        serves it. It writes nothing.
      </p>

      <div className="flex flex-wrap items-end gap-2">
        <Input
          label="Model"
          value={model}
          onChange={(e) => setModel(e.target.value)}
          placeholder="claude-haiku-5-5"
          hint="Leave blank to test the model this account already uses."
          wrapperClassName="w-56"
        />
        <NativeSelect
          label="Effort"
          value={effort}
          options={EFFORT_OPTIONS}
          onChange={(e) => setEffort(e.target.value)}
          wrapperClassName="w-36"
        />
        <Button size="sm" disabled={busy} onClick={() => void probe()}>
          {busy ? 'Testing…' : 'Test model'}
        </Button>
      </div>

      {result && (
        <div className="space-y-0.5 text-2xs text-admin-fg-muted">
          {result.message && <p>{result.message}</p>}
          {result.status === 'ok' && (
            <p>
              Asked for <code>{result.model}</code>
              {result.servedModel ? (
                <>
                  {' · served by '}
                  <code>{result.servedModel}</code>
                </>
              ) : null}
              {result.effort ? ` · effort ${result.effort}` : ''}
              {result.durationMs ? ` · ${(result.durationMs / 1000).toFixed(1)} s` : ''}
            </p>
          )}
        </div>
      )}
    </div>
  );
}
