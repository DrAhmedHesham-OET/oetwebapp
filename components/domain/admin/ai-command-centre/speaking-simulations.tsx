'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { speakingApi, type SpDoc, type SpTranscriptBody } from '@/lib/api/aicc-speaking';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, usd } from './shared';
import { BEHAVIOUR_LABEL, JudgedList, TraceTable, Transcript } from './speaking-shared';

/** Stored simulations of one version: four simulated candidates talk to the patient model (text), with the hidden-fact disclosure trace (F05) computed from
 *  each transcript. Simulations run as the Conversation QA role of a Standard or Deep review; replay (F21) re-runs the candidate lines of a STORED
 *  SIMULATION against another version. Real candidate transcripts are consent-gated and are never used here. */
export default function SpeakingSimulationsView({
  versionId,
  versions,
  canEdit,
}: {
  versionId: string;
  versions: Array<{ id: string; versionNumber: number }>;
  canEdit: boolean;
}) {
  const list = useAccData(() => speakingApi.simulations(versionId), versionId);
  const [openId, setOpenId] = useState<string | null>(null);
  const [target, setTarget] = useState(versionId);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);

  const items: Array<SpDoc<SpTranscriptBody>> = list.data?.items ?? [];
  const open = items.find((d) => d.id === openId) ?? null;

  async function replay(sourceId: string) {
    setBusy(true);
    setMessage(null);
    try {
      await speakingApi.replay(sourceId, target);
      setMessage({ tone: 'ok', text: 'Replay stored. It is listed under the target version.' });
      list.reload();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Simulations and disclosure trace</CardTitle>
        <CardDescription>
          Run by the Conversation QA reviewer inside a Standard or Deep review (it needs the review switch, the paid-generation switch and an allowed provider). Four simulated candidates:
          competent, passive, aggressively probing and off-task. A premature disclosure of a hidden fact is a critical finding that can never be overridden.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        {list.error ? <Notice tone="error">{list.error}</Notice> : null}
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        <div className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>When</th>
                <th className={thClass}>Kind</th>
                <th className={thClass}>Candidate behaviour</th>
                <th className={thClass}>Status</th>
                <th className={thClass}>Facts flagged</th>
                <th className={thClass}>Coaching</th>
                <th className={thClass}>Cost</th>
                <th className={thClass} />
              </tr>
            </thead>
            <tbody>
              {items.map((d) => {
                const flagged = (d.body.facts ?? []).filter((f) => f.premature || f.missingTriggered).length;
                const coached = (d.body.coachingTurns ?? []).length;
                return (
                  <tr key={d.id}>
                    <td className={tdClass}>{formatTime(d.createdAt)}</td>
                    <td className={tdClass}>{d.kind === 'transcript_replay' ? 'replay' : 'simulation'}</td>
                    <td className={tdClass}>{BEHAVIOUR_LABEL[d.body.behaviour] ?? d.body.behaviour}</td>
                    <td className={tdClass}>
                      <StatusBadge status={d.status} />
                    </td>
                    <td className={tdClass}>{flagged === 0 ? <Badge variant="success">none</Badge> : <Badge variant="danger">{flagged}</Badge>}</td>
                    <td className={tdClass}>{coached === 0 ? 'None' : <Badge variant="danger">{coached}</Badge>}</td>
                    <td className={tdClass}>{usd(d.body.costUsd)}</td>
                    <td className={tdClass}>
                      <Button variant="outline" size="sm" onClick={() => setOpenId(d.id)}>
                        Open
                      </Button>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
          {!list.loading && items.length === 0 ? <p className="py-3 text-admin-fg-muted">No simulation has run on this version yet.</p> : null}
        </div>

        {open ? (
          <div className="space-y-3 rounded-admin-lg border border-admin-border p-3">
            <div className="flex flex-wrap items-center gap-2">
              <strong>{BEHAVIOUR_LABEL[open.body.behaviour] ?? open.body.behaviour}</strong>
              <StatusBadge status={open.status} />
              <span className="text-xs text-admin-fg-muted">
                {open.body.provider ?? 'Not recorded'} {open.body.model ?? ''}
              </span>
            </div>
            {open.body.error ? <Notice tone="error">{open.body.error}</Notice> : null}
            {open.body.note ? <p className="text-xs text-admin-fg-muted">{open.body.note}</p> : null}
            <Transcript turns={open.body.turns ?? []} />
            <h4 className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Hidden-fact disclosure trace</h4>
            <TraceTable rows={open.body.trace ?? []} facts={open.body.facts ?? []} coachingTurns={open.body.coachingTurns ?? []} />
            {open.body.judge ? (
              <>
                <h4 className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Judge model</h4>
                <JudgedList judged={open.body.judge} />
              </>
            ) : null}
            {canEdit && open.kind === 'simulation_transcript' && open.status === 'completed' ? (
              <div className="flex flex-wrap items-end gap-2 border-t border-admin-border pt-3">
                <label className="text-xs font-medium text-admin-fg-muted">
                  Replay these candidate lines against version
                  <select className={`${fieldClass} mt-1 w-auto`} value={target} onChange={(e) => setTarget(e.target.value)}>
                    {versions.map((v) => (
                      <option key={v.id} value={v.id}>
                        v{v.versionNumber}
                        {v.id === versionId ? ' (this one)' : ''}
                      </option>
                    ))}
                  </select>
                </label>
                <Button size="sm" disabled={busy} onClick={() => void replay(open.id)}>
                  Replay (paid: one call per candidate line)
                </Button>
              </div>
            ) : null}
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}
