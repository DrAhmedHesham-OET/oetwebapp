'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi } from '@/lib/api/ai-command-centre';
import { speakingApi } from '@/lib/api/aicc-speaking';
import { Notice, StatusBadge, errorText, fieldClass, tableClass, tdClass, thClass, useAccData } from './shared';

const PATCH_TEMPLATE = `{
  "persona": {
    "patientOrRelative": "patient",
    "emotionalStance": "stoic and dismissive",
    "communicationStyle": "short answers, avoids eye contact",
    "healthLiteracy": "moderate",
    "name": "",
    "age": "",
    "openingLine": "",
    "fears": [],
    "resistancePoints": [],
    "softeningConditions": [],
    "expectedProgress": "",
    "ending": ""
  },
  "factRules": [],
  "prompts": [],
  "resistance": "medium"
}`;

/** Persona variants (F18, F17): the same approved clinical core with a new persona. The clinical core is copied verbatim and the result is refused unless its
 *  clinical-core hash is identical, so the clinical findings of an earlier review still apply to the unchanged parts; the persona, disclosure rules and prompt
 *  wording are new and are reviewed and simulated again. */
export default function SpeakingVariants({ versionId, canEdit, onOpen }: { versionId: string; canEdit: boolean; onOpen: (assetId: string) => void }) {
  const list = useAccData(() => speakingApi.variants(versionId), versionId);
  const [brief, setBrief] = useState('');
  const [title, setTitle] = useState('');
  const [patch, setPatch] = useState(PATCH_TEMPLATE);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);

  async function run(fn: () => Promise<string>) {
    setBusy(true);
    setMessage(null);
    try {
      setMessage({ tone: 'ok', text: await fn() });
      list.reload();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  const generate = () =>
    run(async () => {
      const queued = await speakingApi.generateVariant(versionId, brief.trim(), title.trim() || undefined);
      // The ai-worker runs the job: this waits (polling) until it stops. A job that failed, was blocked by its spend cap or is still going is shown as a problem, never as success.
      const done = await aiCommandCentreApi.runJob(queued.job.id);
      if (done.job.status !== 'completed') {
        const still = done.job.status === 'run_requested' || done.job.status === 'running';
        throw new Error(
          still
            ? 'The job is still running. Follow it on the Jobs tab; the variant appears in the list above when it finishes.'
            : `The job ended ${done.job.status.replace(/_/g, ' ')}. ${done.job.errorMessage ?? 'Open it on the Jobs tab to resume it.'}`,
        );
      }

      return 'The variant was created as a new draft asset.';
    });

  const create = () =>
    run(async () => {
      let parsed: unknown;
      try {
        parsed = JSON.parse(patch);
      } catch {
        throw new Error('The persona patch is not valid JSON.');
      }

      const detail = await speakingApi.createVariant(versionId, parsed, title.trim() || undefined);
      onOpen(detail.asset.id);
      return 'The variant was created as a new draft asset.';
    });

  return (
    <Card>
      <CardHeader>
        <CardTitle>Persona variants</CardTitle>
        <CardDescription>
          Keep the approved clinical core, change who the patient is. The variant records the clinical-core hash of its source, so an unchanged core needs no clinical re-review; the new persona
          still goes through validation, review, simulation and the card test.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4 text-sm">
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        {list.error ? <Notice tone="error">{list.error}</Notice> : null}

        <div className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Scenario</th>
                <th className={thClass}>Persona</th>
                <th className={thClass}>Status</th>
                <th className={thClass}>Relation</th>
                <th className={thClass} />
              </tr>
            </thead>
            <tbody>
              {(list.data?.items ?? []).map((v) => (
                <tr key={v.versionId}>
                  <td className={tdClass}>
                    {v.title} <span className="text-xs text-admin-fg-muted">v{v.versionNumber}</span>
                  </td>
                  <td className={tdClass}>{v.emotionalStance || 'Not set'}</td>
                  <td className={tdClass}>
                    <StatusBadge status={v.status} />
                  </td>
                  <td className={tdClass}>
                    {v.declaredVariant ? <Badge variant="info">variant of this</Badge> : null} {v.sameClinicalCore ? <Badge variant="success">same clinical core</Badge> : null}
                  </td>
                  <td className={tdClass}>
                    <Button variant="outline" size="sm" onClick={() => onOpen(v.assetId)}>
                      Open
                    </Button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {!list.loading && (list.data?.items.length ?? 0) === 0 ? <p className="py-3 text-admin-fg-muted">No variants of this clinical core yet.</p> : null}
        </div>

        {canEdit ? (
          <>
            <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
              <p className="font-medium text-admin-fg-default">Write the new persona with the model (paid)</p>
              <label className="block text-xs font-medium text-admin-fg-muted">
                Persona brief
                <textarea className={`${fieldClass} mt-1`} rows={3} maxLength={1000} value={brief} onChange={(e) => setBrief(e.target.value)} placeholder="For example: a proud retired engineer who minimises symptoms and distrusts hospitals" />
              </label>
              <label className="block text-xs font-medium text-admin-fg-muted">
                Title (optional)
                <input className={`${fieldClass} mt-1`} value={title} maxLength={256} onChange={(e) => setTitle(e.target.value)} />
              </label>
              <Button disabled={busy || brief.trim().length < 5} onClick={() => void generate()}>
                Generate the variant
              </Button>
              <p className="text-xs text-admin-fg-muted">Needs the paid-generation switch, an allowed provider and an active Speaking Factory. One paid call.</p>
            </div>

            <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
              <p className="font-medium text-admin-fg-default">Create it from a persona you write (no paid call)</p>
              <label className="block text-xs font-medium text-admin-fg-muted">
                Persona patch (JSON: persona, optional factRules, prompts and resistance)
                <textarea className={`${fieldClass} mt-1 font-mono text-xs`} rows={10} value={patch} onChange={(e) => setPatch(e.target.value)} />
              </label>
              <Button variant="outline" disabled={busy} onClick={() => void create()}>
                Create the variant
              </Button>
            </div>
          </>
        ) : (
          <p className="text-xs text-admin-fg-muted">Creating a variant needs the Content Editor role.</p>
        )}
      </CardContent>
    </Card>
  );
}
