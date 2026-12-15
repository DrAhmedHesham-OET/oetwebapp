'use client';

import { useEffect, useRef, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi, type AccAssetDetail, type AccAssetVersion } from '@/lib/api/ai-command-centre';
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
} from './shared';
import AssetActionBar from './asset-action-bar';
import { useAccUrlState } from './url-state';

const SKILLS = ['writing', 'speaking', 'reading', 'listening'] as const;

/** Statuses a person (not the platform) may request from the version row. Review, approval, staging and publishing are on the version workflow below. */
const EDITOR_TRANSITIONS = new Set(['revising', 'blocked', 'archived', 'draft']);

/** Content library and approval desk: every asset, its immutable versions, the human sign-off and where it is published. */
export default function AssetsPanel() {
  const canEdit = useCanEdit();
  const [skill, setSkill] = useState('');
  const [status, setStatus] = useState('');
  const [search, setSearch] = useState('');
  const [committedSearch, setCommittedSearch] = useState('');
  useEffect(() => {
    const t = setTimeout(() => setCommittedSearch(search), 300);
    return () => clearTimeout(t);
  }, [search]);
  const list = useAccData(() => aiCommandCentreApi.assets({ skill, status, search: committedSearch }), `${skill}|${status}|${committedSearch}`);
  // The open asset and version live in the address (`?asset=&version=`), so a refresh or a link from another tab opens the same one.
  const url = useAccUrlState();
  const assetId = url.get('asset');
  const detail = useAccData<AccAssetDetail | null>(() => (assetId ? aiCommandCentreApi.asset(assetId) : Promise.resolve(null)), assetId ?? 'none');
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [busy, setBusy] = useState(false);
  const [reason, setReason] = useState('');
  const [stateTick, setStateTick] = useState(0);
  const [form, setForm] = useState({ skill: 'writing', profession: '', assetType: '', topic: '', difficulty: '', title: '', contentJson: '{}', second: false });
  const [newContent, setNewContent] = useState('');

  async function act(label: string, fn: () => Promise<unknown>) {
    setBusy(true);
    setMessage(null);
    try {
      const custom = await fn();
      setMessage({ tone: 'ok', text: typeof custom === 'string' ? custom : `${label} done.` });
      list.reload();
      detail.reload();
      setStateTick((t) => t + 1);
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  const shown = detail.data && detail.data.asset.id === assetId ? detail.data : null;
  const versions: AccAssetVersion[] = shown?.versions ?? [];
  const approvalsByVersion = (id: string) => (shown?.approvals ?? []).filter((a) => a.assetVersionId === id);
  // The version the workflow below acts on: the one in the address, else the asset's current one, else the newest.
  const urlVersion = url.get('version');
  const selected = versions.find((v) => v.id === urlVersion) ?? versions.find((v) => v.id === shown?.asset.currentVersionId) ?? versions[0] ?? null;

  const detailRef = useRef<HTMLDivElement | null>(null);
  useEffect(() => {
    if (assetId) detailRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }, [assetId]);

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Content library</CardTitle>
          <CardDescription>
            Search every asset. Versions never change after they are created; only their status moves, through the server-side state machine.
            Only an exact version with a recorded human approval can be staged or published.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          <div className="flex flex-wrap gap-2">
            <select aria-label="Skill" className={`${fieldClass} w-auto`} value={skill} onChange={(e) => setSkill(e.target.value)}>
              <option value="">All skills</option>
              {SKILLS.map((s) => (
                <option key={s} value={s}>
                  {s}
                </option>
              ))}
            </select>
            <input aria-label="Status" placeholder="Status, e.g. in_review" className={`${fieldClass} w-48`} value={status} onChange={(e) => setStatus(e.target.value.trim())} />
            <input aria-label="Search" placeholder="Search title or topic" className={`${fieldClass} w-64`} value={search} onChange={(e) => setSearch(e.target.value)} />
          </div>
          {list.error ? <Notice tone="error">{list.error}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Title</th>
                  <th className={thClass}>Skill</th>
                  <th className={thClass}>Type</th>
                  <th className={thClass}>Current</th>
                  <th className={thClass}>Live</th>
                  <th className={thClass}>Updated</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {(list.data?.items ?? []).map((a) => (
                  <tr key={a.id}>
                    <td className={tdClass}>
                      {a.title}
                      {a.requiresSecondApproval ? <Badge variant="info" className="ml-2">two approvals</Badge> : null}
                    </td>
                    <td className={tdClass}>{a.skill}</td>
                    <td className={tdClass}>{a.assetType}</td>
                    <td className={tdClass}>
                      {a.currentVersionNumber != null ? `v${a.currentVersionNumber}` : 'No version'} <StatusBadge status={a.currentStatus} kind="version" />
                    </td>
                    <td className={tdClass}>{a.publishedVersionId ? <Badge variant="success">published</Badge> : <span className="text-admin-fg-muted">Not published</span>}</td>
                    <td className={tdClass}>{formatTime(a.updatedAt)}</td>
                    <td className={tdClass}>
                      <Button variant="outline" size="sm" onClick={() => { url.set({ asset: a.id, version: a.currentVersionId }); setMessage(null); setReason(''); setNewContent(''); }}>
                        Open
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!list.loading && (list.data?.items.length ?? 0) === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No assets yet.</p> : null}
          </div>
        </CardContent>
      </Card>

      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
      <div ref={detailRef}>{detail.error ? <Notice tone="error">{detail.error}</Notice> : null}</div>
      {assetId && !shown && detail.loading ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}

      {shown ? (
        <Card>
          <CardHeader>
            <CardTitle>{shown.asset.title}</CardTitle>
            <CardDescription>
              {shown.asset.skill} / {shown.asset.assetType}
              {shown.asset.requiresSecondApproval ? ' / needs two different Super Admin approvals' : ''}
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-4 text-sm">
            {urlVersion && selected && selected.id !== urlVersion ? (
              <Notice tone="info">The version in the address was not found on this asset. Version {selected.versionNumber} is shown instead.</Notice>
            ) : null}
            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Version</th>
                    <th className={thClass}>Status</th>
                    <th className={thClass}>Approvals</th>
                    <th className={thClass}>Next</th>
                  </tr>
                </thead>
                <tbody>
                  {versions.map((v) => (
                    <tr key={v.id}>
                      <td className={tdClass}>
                        v{v.versionNumber}
                        {selected?.id === v.id ? <Badge variant="info" className="ml-2">open below</Badge> : null}
                        <span className="block text-xs text-admin-fg-muted">{formatTime(v.createdAt)}</span>
                      </td>
                      <td className={tdClass}>
                        <StatusBadge status={v.status} kind="version" />
                      </td>
                      <td className={tdClass}>
                        {approvalsByVersion(v.id).length === 0 ? (
                          <span className="text-admin-fg-muted">none</span>
                        ) : (
                          approvalsByVersion(v.id).map((a) => (
                            <span key={a.id} className="block text-xs">
                              {a.decision === 'override' ? <Badge variant="danger">override</Badge> : <Badge variant="success">{a.decision}</Badge>} {a.approverName}
                              {a.overrideReason ? ` - ${a.overrideReason}` : ''}
                            </span>
                          ))
                        )}
                      </td>
                      <td className={tdClass}>
                        <div className="flex flex-wrap gap-1">
                          {selected?.id !== v.id ? (
                            <Button variant="outline" size="sm" onClick={() => url.set({ asset: shown.asset.id, version: v.id })}>
                              Open
                            </Button>
                          ) : null}
                          {canEdit
                            ? v.nextStates
                                .filter((s) => EDITOR_TRANSITIONS.has(s))
                                .map((s) => (
                                  <Button key={s} variant="outline" size="sm" disabled={busy} onClick={() => void act(`Move to ${s}`, () => aiCommandCentreApi.transition(v.id, s, reason.trim() || undefined))}>
                                    {s.replace(/_/g, ' ')}
                                  </Button>
                                ))
                            : null}
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {versions.length === 0 ? <p className="text-admin-fg-muted">This asset has no saved version yet.</p> : null}

            {canEdit ? (
              <label className="block text-xs font-medium text-admin-fg-muted">
                Reason for a status change in the table above (optional)
                <input className={`${fieldClass} mt-1`} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} />
              </label>
            ) : null}

            {selected ? (
              <AssetActionBar
                versionId={selected.id}
                here="library"
                refreshKey={stateTick}
                onChanged={() => {
                  list.reload();
                  detail.reload();
                }}
              />
            ) : null}

            {canEdit ? (
              <div className="space-y-2">
                <label className="block text-xs font-medium text-admin-fg-muted">
                  New version (JSON content; the previous version stays unchanged)
                  <textarea className={`${fieldClass} mt-1 h-28 font-mono`} value={newContent} onChange={(e) => setNewContent(e.target.value)} />
                </label>
                <Button variant="outline" size="sm" disabled={busy || !newContent.trim()} onClick={() => void act('New version', async () => {
                  const v = await aiCommandCentreApi.addVersion(shown.asset.id, newContent);
                  url.set({ asset: shown.asset.id, version: v.id });
                })}>
                  Save as new version
                </Button>
              </div>
            ) : null}
          </CardContent>
        </Card>
      ) : null}

      {canEdit ? (
        <Card>
          <CardHeader>
            <CardTitle>New asset</CardTitle>
            <CardDescription>
              Imports or records a draft. It starts as a DRAFT and must pass validators, independent review and a human approval before it can be staged or published.
            </CardDescription>
          </CardHeader>
          <CardContent className="grid gap-3 md:grid-cols-2">
            <label className="text-xs font-medium text-admin-fg-muted">
              Skill
              <select className={`${fieldClass} mt-1`} value={form.skill} onChange={(e) => setForm((f) => ({ ...f, skill: e.target.value }))}>
                {SKILLS.map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
              </select>
            </label>
            {(
              [
                ['assetType', 'Asset type, e.g. model_answer'],
                ['title', 'Title'],
                ['profession', 'Profession (optional)'],
                ['topic', 'Topic (optional)'],
                ['difficulty', 'Difficulty (optional)'],
              ] as const
            ).map(([key, label]) => (
              <label key={key} className="text-xs font-medium text-admin-fg-muted">
                {label}
                <input className={`${fieldClass} mt-1`} value={form[key]} onChange={(e) => setForm((f) => ({ ...f, [key]: e.target.value }))} />
              </label>
            ))}
            <label className="text-xs font-medium text-admin-fg-muted md:col-span-2">
              Content (JSON)
              <textarea className={`${fieldClass} mt-1 h-28 font-mono`} value={form.contentJson} onChange={(e) => setForm((f) => ({ ...f, contentJson: e.target.value }))} />
            </label>
            <label className="flex items-center gap-2 text-xs font-medium text-admin-fg-muted md:col-span-2">
              <input type="checkbox" checked={form.second} onChange={(e) => setForm((f) => ({ ...f, second: e.target.checked }))} />
              High-impact or externally released: needs two different Super Admin approvals
            </label>
            <div className="md:col-span-2">
              <Button
                size="sm"
                disabled={busy || !form.assetType.trim() || !form.title.trim()}
                onClick={() =>
                  void act('Asset creation', () =>
                    aiCommandCentreApi.createAsset({
                      skill: form.skill,
                      profession: form.profession || undefined,
                      assetType: form.assetType,
                      topic: form.topic || undefined,
                      difficulty: form.difficulty || undefined,
                      title: form.title,
                      contentJson: form.contentJson,
                      requiresSecondApproval: form.second,
                    }),
                  )
                }
              >
                Create draft asset
              </Button>
            </div>
          </CardContent>
        </Card>
      ) : null}
    </div>
  );
}
