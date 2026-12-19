'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi } from '@/lib/api/ai-command-centre';
import { speakingApi } from '@/lib/api/aicc-speaking';
import { Notice, StatusBadge, errorText, fieldClass, tableClass, tdClass, thClass, useAccData } from './shared';

interface Placement { mockSetId: string; slot: 1 | 2; label: string }

/** Publication of a staged, approved version: the platform card (made through the existing admin services and the platform's own publish gate), an
 *  optional placement in a DRAFT speaking mock set, and the Live Virtual Patient readiness record. The publish action itself is the Command Centre's own
 *  and is audited; approve, stage, unpublish and rollback are in the version workflow at the top of the same screen. No code deployment is involved. */
export default function SpeakingPublish({
  assetId,
  versionId,
  versionStatus,
  isSuper,
  onChanged,
}: {
  assetId: string;
  versionId: string;
  versionStatus: string;
  isSuper: boolean;
  onChanged: () => void;
}) {
  const plan = useAccData(() => speakingApi.publishPlan(versionId), versionId);
  const voice = useAccData(() => speakingApi.voiceCheck(versionId), `voice:${versionId}`);
  const used = useAccData(() => aiCommandCentreApi.whereUsed(assetId), `used:${assetId}`);
  const library = useAccData(() => speakingApi.libraryPreview([{ assetId, versionId }]), `sp-library-one:${versionId}`);
  const [libConfirm, setLibConfirm] = useState(false);
  const [libBusy, setLibBusy] = useState(false);
  const [libMessage, setLibMessage] = useState<{ tone: 'error' | 'ok' | 'info'; text: string } | null>(null);
  const libItem = library.data?.items.find((i) => i.assetId === assetId && i.versionId === versionId) ?? null;

  async function publishLibrary() {
    if (!libConfirm) return;
    setLibBusy(true);
    setLibMessage(null);
    try {
      const r = await speakingApi.libraryPublish([{ assetId, versionId }], true);
      const row = r.results[0];
      setLibMessage({ tone: row?.ok ? 'ok' : 'error', text: row ? `${row.message}${row.cardId ? ` Card ${row.cardId}.` : ''}` : r.message ?? 'Done.' });
      setLibConfirm(false);
      library.reload();
      plan.reload();
      used.reload();
      onChanged();
    } catch (e) {
      setLibMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setLibBusy(false);
    }
  }
  const [placements, setPlacements] = useState<Placement[]>([]);
  const [pickSet, setPickSet] = useState('');
  const [pickSlot, setPickSlot] = useState<1 | 2>(1);
  const [practice, setPractice] = useState(true);
  const [confirm, setConfirm] = useState(false);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);

  const p = plan.data && plan.data.versionId === versionId ? plan.data : null;
  const v = voice.data;

  async function act(fn: () => Promise<string>) {
    setBusy(true);
    setMessage(null);
    try {
      const text = await fn();
      setMessage({ tone: 'ok', text });
      plan.reload();
      used.reload();
      onChanged();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  const prepare = () =>
    act(async () => {
      await speakingApi.prepareCard(versionId);
      return 'The draft platform card was created. It is not visible to any candidate until you publish.';
    });

  const publish = () =>
    act(async () => {
      if (!p?.cardId) throw new Error('Prepare the platform card first.');
      const targets = [
        { kind: 'speaking_card', ref: p.cardId },
        ...placements.map((m) => ({ kind: 'mock_set', ref: `${m.mockSetId}:${m.slot}` })),
        ...(practice ? [{ kind: 'practice', ref: 'live_patient' }] : []),
      ];
      await aiCommandCentreApi.publish(versionId, targets);
      setConfirm(false);
      return `Published to ${targets.length} place(s). A new session uses this version; a session already running keeps the card it started with.`;
    });

  const addPlacement = () => {
    const set = p?.mockSets.find((m) => m.id === pickSet);
    if (!set) return;
    const ref = `${set.id}:${pickSlot}`;
    if (placements.some((x) => `${x.mockSetId}:${x.slot}` === ref)) return;
    setPlacements([...placements, { mockSetId: set.id, slot: pickSlot, label: `${set.title}, slot ${pickSlot}` }]);
  };

  const liveHere = (used.data?.items ?? []).filter((x) => x.assetVersionId === versionId);

  return (
    <Card>
      <CardHeader>
        <CardTitle>Publish to the platform</CardTitle>
        <CardDescription>
          Workflow: generate, review, fix, review passes, assign voice, card test passes, admin approval, choose the bank, publish. A running session finishes on the version it started with;
          nothing here changes a live runtime, a prompt or a learner screen.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4 text-sm">
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        {plan.error ? <Notice tone="error">{plan.error}</Notice> : null}

        {/* The straightforward single-card Library release (owner handoff, 19 Dec 2026): preview the exact title, version, profession and existing
            category, then one confirmed publish to the candidate practice Library only. Routine reviewed cards need no override, text test or
            per-card microphone test; held cards say exactly why and what clears it. */}
        <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
          <p className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Publish to the candidate Library (one step)</p>
          {libMessage ? <Notice tone={libMessage.tone}>{libMessage.text}</Notice> : null}
          {library.error ? <Notice tone="error">{library.error}</Notice> : null}
          {!libItem && library.loading ? <p className="text-xs text-admin-fg-muted">Reading the exact version from the Library release list...</p> : null}
          {libItem ? (
            <>
              <p className="text-sm">
                <span className="font-medium">{libItem.title}</span> - v{libItem.versionNumber} ({libItem.versionId.slice(0, 12)}), {libItem.profession || 'no profession'} /{' '}
                <span className="font-medium">{libItem.category}</span>{' '}
                <Badge variant={libItem.stage === 'eligible' ? 'success' : libItem.stage === 'published' ? 'info' : 'warning'}>{libItem.stage}</Badge>
              </p>
              {libItem.blockers.length > 0 ? (
                <ul className="space-y-1 text-xs">
                  {libItem.blockers.map((b, i) => (
                    <li key={`${b.code}-${i}`}>
                      <span className="font-medium">{b.message}</span>
                      <span className="block text-admin-fg-muted">Next: {b.nextAction}</span>
                    </li>
                  ))}
                </ul>
              ) : (
                <p className="text-xs text-admin-fg-muted">
                  Clean review evidence and profession audio coverage are recorded; the dialogue test is optional for a routine card. The card goes to the profession and category
                  shown above, never to a mock set; it keeps the exact Candidate Card only.
                </p>
              )}
              {libItem.warnings.length > 0 ? <p className="text-xs text-admin-fg-muted">{libItem.warnings.join(' ')}</p> : null}
              {libItem.stage === 'published' ? (
                <Notice tone="ok">Already published for this exact version. Publishing again is a safe no-op and creates no duplicate.</Notice>
              ) : libItem.stage === 'eligible' ? (
                isSuper ? (
                  <div className="space-y-2">
                    <label className="flex items-start gap-2 text-xs">
                      <input type="checkbox" checked={libConfirm} onChange={(e) => setLibConfirm(e.target.checked)} className="mt-0.5" />
                      <span>
                        I confirm this exact title, version {libItem.versionNumber}, profession ({libItem.profession}) and card category ({libItem.category}). Publish it to
                        the candidate Speaking practice Library only.
                      </span>
                    </label>
                    <Button size="sm" disabled={libBusy || !libConfirm} onClick={() => void publishLibrary()}>
                      {libBusy ? 'Publishing...' : 'Publish this card to the Library'}
                    </Button>
                  </div>
                ) : (
                  <p className="text-xs text-admin-fg-muted">Only a Super Admin can publish this card.</p>
                )
              ) : (
                <p className="text-xs text-admin-fg-muted">This card stays a draft until its blocker is cleared; no override is used for a Library release.</p>
              )}
            </>
          ) : null}
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <span className="text-xs text-admin-fg-muted">Version</span> <StatusBadge status={versionStatus} kind="version" />
          {p ? (
            <>
              <Badge variant={p.gatesPass ? 'success' : 'danger'}>{p.gatesPass ? 'publication gates pass' : 'publication gates not met'}</Badge>
              {p.cardId ? <Badge variant="info">platform card {p.cardId.slice(0, 12)} ({p.cardStatus ?? 'unknown'})</Badge> : <Badge variant="muted">no platform card yet</Badge>}
            </>
          ) : null}
        </div>

        {p && p.gateRefusal ? <Notice tone="info">{p.gateRefusal}</Notice> : null}
        {p && p.mappingWarnings.length > 0 ? <Notice tone="error">The scenario does not fit the platform card: {p.mappingWarnings.join(' ')}</Notice> : null}

        {v ? (
          <div className="space-y-1 rounded-admin-lg border border-admin-border p-3">
            <p className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Voice</p>
            <p>
              {v.hasPreset ? `Preset ${v.presetName ?? v.presetId}` : 'No preset assigned'} / {v.permitted ? <Badge variant="success">permitted</Badge> : <Badge variant="danger">not permitted</Badge>}{' '}
              <span className="text-xs text-admin-fg-muted">{v.reason}</span>
            </p>
            <p className="text-xs text-admin-fg-muted">
              The live runtime will resolve this card as a {v.liveGender}, {v.liveAgeBand} patient: OpenAI voice {v.liveOpenAi}, Gemini voice {v.liveGemini}. {v.explanation}
            </p>
          </div>
        ) : null}

        <ol className="space-y-4">
          <li className="space-y-1">
            <p className="font-medium text-admin-fg-default">1. Prepare the platform card (Super Admin)</p>
            <p className="text-xs text-admin-fg-muted">
              Creates a draft role-play card and its interlocutor script through the existing admin services. Hidden facts and the disclosure rules go only into the interlocutor script.
              Needs an approved or staged version.
            </p>
            {p && p.cardId ? (
              <Badge variant="success">prepared</Badge>
            ) : isSuper ? (
              <Button size="sm" disabled={busy || !['approved', 'staged'].includes(versionStatus)} onClick={() => void prepare()}>
                Prepare the platform card
              </Button>
            ) : (
              <p className="text-xs text-admin-fg-muted">Only a Super Admin can prepare the card.</p>
            )}
          </li>

          <li className="space-y-2">
            <p className="font-medium text-admin-fg-default">2. Choose where it goes</p>
            <ul className="space-y-1 text-xs">
              <li>
                <Badge variant="info">always</Badge> The platform role-play card (Speaking catalogue and Live Virtual Patient). {p?.targets.find((t) => t.kind === 'speaking_card')?.whereUsed}
              </li>
              <li>
                <label className="flex items-center gap-2">
                  <input type="checkbox" checked={practice} onChange={(e) => setPractice(e.target.checked)} /> Record that it is ready for Live Virtual Patient practice (a check; it changes nothing)
                </label>
              </li>
            </ul>
            <div className="space-y-1">
              <p className="text-xs font-medium text-admin-fg-muted">Place it in a draft speaking mock set (optional)</p>
              {p && p.mockSets.length === 0 ? <p className="text-xs text-admin-fg-muted">There is no draft mock set for this profession. Create one on the Speaking Mock Sets page; published sets are never edited from here.</p> : null}
              <div className="flex flex-wrap items-end gap-2">
                <select aria-label="Draft mock set" className={`${fieldClass} w-auto`} value={pickSet} onChange={(e) => setPickSet(e.target.value)}>
                  <option value="">Choose a draft mock set</option>
                  {(p?.mockSets ?? []).map((m) => (
                    <option key={m.id} value={m.id}>
                      {m.title} (1: {m.slot1Title}; 2: {m.slot2Title})
                    </option>
                  ))}
                </select>
                <select aria-label="Slot" className={`${fieldClass} w-auto`} value={pickSlot} onChange={(e) => setPickSlot(e.target.value === '2' ? 2 : 1)}>
                  <option value="1">Slot 1</option>
                  <option value="2">Slot 2</option>
                </select>
                <Button variant="outline" size="sm" disabled={!pickSet} onClick={addPlacement}>
                  Add placement
                </Button>
              </div>
              {placements.map((m) => (
                <div key={`${m.mockSetId}:${m.slot}`} className="flex items-center gap-2 text-xs">
                  {m.label}
                  <Button variant="outline" size="sm" onClick={() => setPlacements(placements.filter((x) => x !== m))}>
                    Remove
                  </Button>
                </div>
              ))}
            </div>
          </li>

          <li className="space-y-2">
            <p className="font-medium text-admin-fg-default">3. Publish (Super Admin)</p>
            {versionStatus !== 'staged' ? <p className="text-xs text-admin-fg-muted">The version must be staged first: approve it, then stage it, in the version workflow at the top of this screen.</p> : null}
            <label className="flex items-start gap-2 text-xs">
              <input type="checkbox" checked={confirm} onChange={(e) => setConfirm(e.target.checked)} className="mt-0.5" />
              <span>I confirm that this goes live for candidates: the platform card and the places chosen above. It is one audited action and can be undone by unpublishing or rolling back.</span>
            </label>
            {isSuper ? (
              <Button disabled={busy || !confirm || versionStatus !== 'staged' || !p?.cardId || !p.gatesPass} onClick={() => void publish()}>
                Publish
              </Button>
            ) : (
              <p className="text-xs text-admin-fg-muted">Only a Super Admin can publish.</p>
            )}
          </li>
        </ol>

        <div className="space-y-1">
          <p className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Where this version is used now</p>
          {liveHere.length === 0 ? (
            <p className="text-xs text-admin-fg-muted">Nowhere. Unpublish and rollback are in the version workflow at the top of this screen, each one audited and confirmed against the where-used list.</p>
          ) : (
            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Target</th>
                    <th className={thClass}>Reference</th>
                    <th className={thClass}>Status</th>
                  </tr>
                </thead>
                <tbody>
                  {liveHere.map((x) => (
                    <tr key={x.publicationId}>
                      <td className={tdClass}>{x.targetKind}</td>
                      <td className={tdClass}>
                        <code className="text-xs">{x.targetRef}</code>
                      </td>
                      <td className={tdClass}>
                        <StatusBadge status={x.status} />
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      </CardContent>
    </Card>
  );
}
