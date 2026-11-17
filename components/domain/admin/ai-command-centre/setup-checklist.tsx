'use client';

import Link from 'next/link';
import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccSetupApi, type AccSetupApplyResult, type AccSetupFactory, type AccSetupItem, type AccSetupReport } from '@/lib/api/aicc-setup';
import { Notice, errorText, fieldClass, usd, useAccData, useIsSuperAdmin } from './shared';

interface Props {
  factory: AccSetupFactory;
  /** Called after a fix was applied, so the screen can reload its own readiness. */
  onChanged?: () => void;
}

const FACTORY_TITLE: Record<AccSetupFactory, string> = {
  writing: 'Writing Factory',
  speaking: 'Speaking Factory',
  assess: 'Letter assessment',
};

const DEFAULT_REASON = 'Set up the factory for owner testing (owner brief 17 Nov 2026).';

function StatusChip({ item }: { item: AccSetupItem }) {
  if (item.status === 'ok') return <Badge variant="success">OK</Badge>;
  if (item.status === 'warning') return <Badge variant="warning">Check</Badge>;
  return <Badge variant="danger">{item.required ? 'Fix needed' : 'Not set'}</Badge>;
}

/** The single owner-facing Readiness / Fix setup checklist (owner brief 17 Nov 2026, section 04 A). It replaces the unexplained PLANNED and OFF badges: every
 *  item that stops the factory says exactly why, and a Super Admin can apply the safe fixes in one click. A fix never calls a paid provider; it changes the
 *  Command Centre's own switches, allowed providers, daily limit, bundles and activation, and every change is in the audit log. */
export default function SetupChecklist({ factory, onChanged }: Props) {
  const isSuper = useIsSuperAdmin();
  const report = useAccData<AccSetupReport>(() => aiccSetupApi.report(factory), factory);
  const [reason, setReason] = useState(DEFAULT_REASON);
  const [busy, setBusy] = useState(false);
  const [open, setOpen] = useState<boolean | null>(null);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok' | 'info'; text: string } | null>(null);
  const [lastApply, setLastApply] = useState<AccSetupApplyResult | null>(null);

  const r = report.data;
  // A ready factory starts collapsed (nothing to fix); one that needs fixes starts open.
  const expanded = open ?? (r ? !r.ready : true);

  async function apply() {
    if (!r) return;
    const plan = r.plan;
    const lines = [
      'This changes the AI Command Centre settings for you (it does not call any paid provider):',
      '- switches on paid generation, model reviews and paid Writing calls where they are off',
      `- allows these providers: ${plan.allowedProviders.length > 0 ? plan.allowedProviders.join(', ') : '(none found)'}`,
      `- creates and activates the factory bundles on ${plan.provider ?? '(no provider)'} / ${plan.model ?? '(no model)'}`,
      `- keeps a daily spend limit of ${plan.dailyCapUsd > 0 ? usd(plan.dailyCapUsd) : 'none'}`,
      '',
      'Continue?',
    ];
    if (!window.confirm(lines.join('\n'))) return;
    setBusy(true);
    setMessage(null);
    try {
      const result = await aiccSetupApi.apply({ factory, reason: reason.trim() || DEFAULT_REASON });
      setLastApply(result);
      setMessage({
        tone: result.applied.length > 0 ? 'ok' : 'info',
        text: result.applied.length > 0 ? `${result.applied.length} item(s) were fixed.` : 'Nothing needed fixing, or the remaining items need you (see below).',
      });
      report.reload();
      onChanged?.();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle className="flex flex-wrap items-center gap-2">
          {FACTORY_TITLE[factory]}: readiness
          {r ? <Badge variant={r.ready ? 'success' : 'danger'}>{r.ready ? 'Ready' : 'Not ready'}</Badge> : null}
          <Button size="sm" variant="ghost" onClick={() => report.reload()} disabled={report.loading}>
            Refresh
          </Button>
          {r ? (
            <Button size="sm" variant="outline" aria-expanded={expanded} onClick={() => setOpen(!expanded)}>
              {expanded ? 'Hide checklist' : 'Show checklist'}
            </Button>
          ) : null}
        </CardTitle>
        <CardDescription>{r ? r.summary : 'Checking what is set up...'}</CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        {report.error ? <Notice tone="error">{report.error}</Notice> : null}
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

        {r && expanded ? (
          <>
            <ul className="divide-y divide-admin-border rounded-admin-lg border border-admin-border">
              {r.items.map((item) => (
                <li key={item.id} className="flex flex-wrap items-start gap-2 px-3 py-2">
                  <span className="mt-0.5 shrink-0">
                    <StatusChip item={item} />
                  </span>
                  <div className="min-w-0 flex-1">
                    <p className="font-medium text-admin-fg-default">{item.title}</p>
                    <p className={item.status === 'ok' ? 'text-xs text-admin-fg-muted' : 'text-xs text-admin-fg-default'}>{item.reason}</p>
                  </div>
                  {item.status !== 'ok' && item.fix ? (
                    item.fix.kind === 'link' && item.fix.href ? (
                      <Link className="shrink-0 text-xs underline" href={item.fix.href}>
                        {item.fix.label}
                      </Link>
                    ) : item.fix.kind === 'auto' ? (
                      <span className="shrink-0 text-xs text-admin-fg-muted">{isSuper ? 'Fixed by Fix setup' : 'A Super Admin fixes this'}</span>
                    ) : (
                      <span className="shrink-0 text-xs text-admin-fg-muted">{item.fix.label}</span>
                    )
                  ) : null}
                </li>
              ))}
            </ul>

            <div className="rounded-admin-lg border border-admin-border p-3 text-xs text-admin-fg-muted">
              <p>
                Fix setup will use <strong className="text-admin-fg-default">{r.plan.provider ?? 'no provider yet'}</strong> / <strong className="text-admin-fg-default">{r.plan.model ?? 'no model yet'}</strong>
                {r.plan.effort ? ` (${r.plan.effort} reasoning)` : ''}, allow {r.plan.allowedProviders.length > 0 ? r.plan.allowedProviders.join(', ') : 'no providers'}, review with{' '}
                {r.plan.reviewerProviders.length > 0 ? r.plan.reviewerProviders.join(' and ') : 'no providers'}, and keep a daily limit of {r.plan.dailyCapUsd > 0 ? usd(r.plan.dailyCapUsd) : 'none'}. Spent today:{' '}
                {usd(r.spentTodayUsd)}. Live candidate marking is never changed, and no candidate credit is used by an admin test.
              </p>
            </div>

            {r.autoFixable > 0 ? (
              isSuper ? (
                <div className="space-y-2">
                  <label className="block text-xs font-medium text-admin-fg-muted" htmlFor={`setup-reason-${factory}`}>
                    Reason (recorded in the audit log)
                  </label>
                  <input id={`setup-reason-${factory}`} className={fieldClass} value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
                  <Button disabled={busy || reason.trim().length < 3} loading={busy} onClick={() => void apply()}>
                    Fix setup ({r.autoFixable} item{r.autoFixable === 1 ? '' : 's'})
                  </Button>
                </div>
              ) : (
                <Notice tone="info">{r.autoFixable} item(s) can be fixed in one click, but only a Super Admin may switch on paid calls and activate a factory. Ask a Super Admin to open this page.</Notice>
              )
            ) : null}

            {lastApply && lastApply.applied.length > 0 ? (
              <div className="text-xs text-admin-fg-muted">
                <p className="mb-1 font-medium text-admin-fg-default">Just fixed</p>
                <ul className="list-disc space-y-0.5 pl-5">
                  {lastApply.applied.map((a) => (
                    <li key={a.id}>
                      {a.title}: {a.detail}
                    </li>
                  ))}
                </ul>
              </div>
            ) : null}
            {lastApply && lastApply.skipped.length > 0 ? (
              <div className="text-xs text-admin-fg-muted">
                <p className="mb-1 font-medium text-admin-fg-default">Not changed</p>
                <ul className="list-disc space-y-0.5 pl-5">
                  {lastApply.skipped.map((s) => (
                    <li key={s.id}>
                      {s.id}: {s.reason}
                    </li>
                  ))}
                </ul>
              </div>
            ) : null}
          </>
        ) : null}
      </CardContent>
    </Card>
  );
}
