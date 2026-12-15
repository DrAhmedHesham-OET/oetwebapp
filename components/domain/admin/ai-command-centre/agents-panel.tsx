'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi, type AccAgent, type AccAgentDetail, type AccBundleComparison } from '@/lib/api/ai-command-centre';
import {
  Notice,
  StatusBadge,
  errorText,
  fieldClass,
  formatTime,
  tableClass,
  tdClass,
  thClass,
  useAccData,
  useCanEdit,
  useIsSuperAdmin,
} from './shared';

const EMPTY_FORM = {
  label: '',
  provider: '',
  model: '',
  reasoningEffort: '',
  promptText: '',
  rulebookVersion: '',
  reviewPolicyJson: '{}',
  outputSchemaJson: '{}',
  releaseNotes: '',
};

/** Agents, immutable release bundles and the Draft / Staging / Production pointers (spec sections 03 and 04, AT-G2). */
export default function AgentsPanel() {
  const isSuper = useIsSuperAdmin();
  const canEdit = useCanEdit();
  const list = useAccData(() => aiCommandCentreApi.agents());
  const [agentId, setAgentId] = useState<string | null>(null);
  const detail = useAccData<AccAgentDetail | null>(
    () => (agentId ? aiCommandCentreApi.agent(agentId) : Promise.resolve(null)),
    agentId ?? 'none',
  );
  const [form, setForm] = useState(EMPTY_FORM);
  const [reason, setReason] = useState('');
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [busy, setBusy] = useState(false);
  const [compare, setCompare] = useState<{ from: string; to: string }>({ from: '', to: '' });
  const [comparison, setComparison] = useState<AccBundleComparison | null>(null);

  const agents: AccAgent[] = list.data?.items ?? [];
  const agent = detail.data?.agent ?? null;

  async function act(label: string, fn: () => Promise<unknown>) {
    setBusy(true);
    setMessage(null);
    try {
      await fn();
      setMessage({ tone: 'ok', text: `${label} done.` });
      list.reload();
      detail.reload();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  function createBundle() {
    if (!agentId) return;
    const modelConfig: Record<string, string> = {};
    if (form.provider.trim()) modelConfig.provider = form.provider.trim();
    if (form.model.trim()) modelConfig.model = form.model.trim();
    if (form.reasoningEffort.trim()) modelConfig.reasoningEffort = form.reasoningEffort.trim();
    void act('Draft bundle creation', async () => {
      await aiCommandCentreApi.createBundle(agentId, {
        label: form.label,
        modelConfigJson: JSON.stringify(modelConfig),
        promptText: form.promptText,
        rulebookVersion: form.rulebookVersion,
        reviewPolicyJson: form.reviewPolicyJson,
        outputSchemaJson: form.outputSchemaJson,
        releaseNotes: form.releaseNotes,
      });
      setForm(EMPTY_FORM);
    });
  }

  async function runCompare() {
    if (!agentId || !compare.from || !compare.to) return;
    setMessage(null);
    try {
      setComparison(await aiCommandCentreApi.compare(agentId, compare.from, compare.to));
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    }
  }

  return (
    <div className="space-y-4">
      {list.error ? <Notice tone="error">{list.error}</Notice> : null}
      <Card>
        <CardHeader>
          <CardTitle>Agents</CardTitle>
          <CardDescription>
            A bundle pins the prompt, provider and model, rulebook version, review policy, output schema and knowledge sources. It never
            changes once created; any change is a new bundle. Promote and rollback move a pointer only.
          </CardDescription>
        </CardHeader>
        <CardContent className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Agent</th>
                <th className={thClass}>Status</th>
                <th className={thClass}>Bundles</th>
                <th className={thClass} />
              </tr>
            </thead>
            <tbody>
              {agents.map((a) => (
                <tr key={a.id} className={agentId === a.id ? 'bg-admin-bg-muted/40' : undefined}>
                  <td className={tdClass}>
                    <span className="font-medium text-admin-fg-default">{a.displayName}</span>
                    <span className="block text-xs text-admin-fg-muted">{a.description}</span>
                  </td>
                  <td className={tdClass}>
                    <StatusBadge status={a.activation} />
                  </td>
                  <td className={tdClass}>{a.bundleCount}</td>
                  <td className={tdClass}>
                    <Button variant="outline" size="sm" onClick={() => { setAgentId(a.id); setComparison(null); setCompare({ from: '', to: '' }); setReason(''); setMessage(null); }}>
                      Open
                    </Button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </CardContent>
      </Card>

      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
      {detail.error ? <Notice tone="error">{detail.error}</Notice> : null}

      {agent && detail.data && detail.data.agent.id === agentId ? (
        <>
          <Card>
            <CardHeader>
              <CardTitle>{agent.displayName}</CardTitle>
              <CardDescription>
                {agent.activation === 'planned'
                  ? 'PLANNED: a bundle can be drafted but nothing can be promoted, run or published until the dependencies below are met and the agent is activated. Use Fix setup on the Writing Factory or Speaking Factory tab to see exactly what is missing.'
                  : agent.runtimeBinding === 'observe_only'
                    ? 'Registered for versioning. The live runtime does not read a pinned bundle yet; adopting one needs your release approval.'
                    : 'Active.'}
              </CardDescription>
            </CardHeader>
            <CardContent className="space-y-3 text-sm">
              {agent.missingDependencies.length > 0 ? (
                <ul className="list-disc space-y-0.5 pl-5 text-admin-fg-muted">
                  {agent.missingDependencies.map((m) => (
                    <li key={m}>{m}</li>
                  ))}
                </ul>
              ) : null}
              <div className="flex flex-wrap gap-2">
                {(['draft', 'staging', 'production'] as const).map((env) => {
                  const p = agent.pointers.find((x) => x.environment === env);
                  return (
                    <Badge key={env} variant={p ? (env === 'production' ? 'success' : env === 'staging' ? 'info' : 'muted') : 'outline'}>
                      {env}: {p ? `bundle ${p.bundleNumber}` : 'none'}
                    </Badge>
                  );
                })}
              </div>
              {isSuper ? (
                <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
                  <label className="block text-xs font-medium text-admin-fg-muted" htmlFor="acc-reason">
                    Reason (required to promote or roll back; recorded in the audit log)
                  </label>
                  <input id="acc-reason" className={fieldClass} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} />
                  <div className="flex flex-wrap gap-2">
                    {(['staging', 'production'] as const).map((env) => (
                      <Button
                        key={env}
                        variant="outline"
                        size="sm"
                        disabled={busy || reason.trim().length < 3 || !agent.pointers.find((p) => p.environment === env)?.previousBundleId}
                        onClick={() => void act(`Rollback of ${env}`, () => aiCommandCentreApi.rollbackPointer(agent.id, env, reason.trim()))}
                      >
                        Roll back {env}
                      </Button>
                    ))}
                    {(['active', 'planned', 'disabled'] as const)
                      .filter((a) => a !== agent.activation)
                      .map((a) => (
                        <Button
                          key={a}
                          variant="outline"
                          size="sm"
                          disabled={busy || reason.trim().length < 3}
                          onClick={() => void act(`Setting ${a}`, () => aiCommandCentreApi.setActivation(agent.id, a, reason.trim()))}
                        >
                          Set {a}
                        </Button>
                      ))}
                  </div>
                </div>
              ) : null}
            </CardContent>
          </Card>

          <Card>
            <CardHeader>
              <CardTitle>Bundles</CardTitle>
            </CardHeader>
            <CardContent className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>#</th>
                    <th className={thClass}>State</th>
                    <th className={thClass}>Prompt</th>
                    <th className={thClass}>Rulebook</th>
                    <th className={thClass}>Notes</th>
                    <th className={thClass}>Created</th>
                    {isSuper ? <th className={thClass}>Promote</th> : null}
                  </tr>
                </thead>
                <tbody>
                  {detail.data.bundles.map((b) => (
                    <tr key={b.id}>
                      <td className={tdClass}>
                        {b.number}
                        {b.label ? <span className="block text-xs text-admin-fg-muted">{b.label}</span> : null}
                      </td>
                      <td className={tdClass}>
                        <StatusBadge status={b.environmentStatus} />
                      </td>
                      <td className={tdClass}><code className="text-xs">{b.promptVersion}</code></td>
                      <td className={tdClass}>{b.rulebookVersion ?? 'None'}</td>
                      <td className={tdClass}>{b.releaseNotes ?? 'None'}</td>
                      <td className={tdClass}>{formatTime(b.createdAt)}</td>
                      {isSuper ? (
                        <td className={tdClass}>
                          <div className="flex gap-1">
                            {(['staging', 'production'] as const).map((env) => (
                              <Button
                                key={env}
                                variant="outline"
                                size="sm"
                                disabled={busy || reason.trim().length < 3 || agent.activation !== 'active' || b.isRetired}
                                onClick={() => void act(`Promotion to ${env}`, () => aiCommandCentreApi.promote(agent.id, b.id, env, reason.trim()))}
                              >
                                {env}
                              </Button>
                            ))}
                          </div>
                        </td>
                      ) : null}
                    </tr>
                  ))}
                </tbody>
              </table>
              {detail.data.bundles.length >= 2 ? (
                <div className="mt-4 flex flex-wrap items-end gap-2">
                  {(['from', 'to'] as const).map((side) => (
                    <label key={side} className="text-xs text-admin-fg-muted">
                      Compare {side}
                      <select
                        className={`${fieldClass} mt-1 block`}
                        value={compare[side]}
                        onChange={(e) => setCompare((c) => ({ ...c, [side]: e.target.value }))}
                      >
                        <option value="">Choose</option>
                        {detail.data!.bundles.map((b) => (
                          <option key={b.id} value={b.id}>
                            Bundle {b.number}
                          </option>
                        ))}
                      </select>
                    </label>
                  ))}
                  <Button variant="outline" size="sm" disabled={!compare.from || !compare.to} onClick={() => void runCompare()}>
                    Compare
                  </Button>
                </div>
              ) : null}
              {comparison ? (
                <div className="mt-3 space-y-1 text-sm">
                  <p className="text-admin-fg-muted">
                    Bundle {comparison.fromNumber} to {comparison.toNumber}: prompt +{comparison.promptLinesAdded} / -{comparison.promptLinesRemoved} lines.
                  </p>
                  <ul className="space-y-0.5">
                    {comparison.fields.map((f) => (
                      <li key={f.field}>
                        {f.changed ? <Badge variant="warning">changed</Badge> : <Badge variant="muted">same</Badge>} {f.field}
                      </li>
                    ))}
                  </ul>
                </div>
              ) : null}
            </CardContent>
          </Card>

          {canEdit ? (
            <Card>
              <CardHeader>
                <CardTitle>New draft bundle</CardTitle>
                <CardDescription>
                  Creates a new immutable bundle and points Draft at it. An identical bundle is refused. An active agent&apos;s bundle must name a provider and model.
                </CardDescription>
              </CardHeader>
              <CardContent className="grid gap-3 md:grid-cols-2">
                {(
                  [
                    ['label', 'Label'],
                    ['rulebookVersion', 'Rulebook version'],
                    ['provider', 'Provider'],
                    ['model', 'Model'],
                    ['reasoningEffort', 'Reasoning effort (optional)'],
                  ] as const
                ).map(([key, label]) => (
                  <label key={key} className="text-xs font-medium text-admin-fg-muted">
                    {label}
                    <input className={`${fieldClass} mt-1`} value={form[key]} onChange={(e) => setForm((f) => ({ ...f, [key]: e.target.value }))} />
                  </label>
                ))}
                <label className="text-xs font-medium text-admin-fg-muted md:col-span-2">
                  Prompt
                  <textarea className={`${fieldClass} mt-1 h-40 font-mono`} value={form.promptText} onChange={(e) => setForm((f) => ({ ...f, promptText: e.target.value }))} />
                </label>
                {(
                  [
                    ['reviewPolicyJson', 'Review policy (JSON object)'],
                    ['outputSchemaJson', 'Output schema (JSON object)'],
                  ] as const
                ).map(([key, label]) => (
                  <label key={key} className="text-xs font-medium text-admin-fg-muted">
                    {label}
                    <textarea className={`${fieldClass} mt-1 h-24 font-mono`} value={form[key]} onChange={(e) => setForm((f) => ({ ...f, [key]: e.target.value }))} />
                  </label>
                ))}
                <label className="text-xs font-medium text-admin-fg-muted md:col-span-2">
                  Release notes (what changed and why)
                  <textarea className={`${fieldClass} mt-1 h-16`} value={form.releaseNotes} onChange={(e) => setForm((f) => ({ ...f, releaseNotes: e.target.value }))} maxLength={2000} />
                </label>
                <div className="md:col-span-2">
                  <Button size="sm" disabled={busy} onClick={createBundle}>
                    Create draft bundle
                  </Button>
                </div>
              </CardContent>
            </Card>
          ) : null}
        </>
      ) : null}
    </div>
  );
}
