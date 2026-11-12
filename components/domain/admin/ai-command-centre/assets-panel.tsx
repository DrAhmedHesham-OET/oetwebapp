'use client';

import { useEffect, useState } from 'react';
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
  useIsSuperAdmin,
} from './shared';

type WhereUsed = Awaited<ReturnType<typeof aiCommandCentreApi.whereUsed>>;

const SKILLS = ['writing', 'speaking', 'reading', 'listening'] as const;

/** Statuses a person (not the platform) may request from the version row. Approval, staging and publishing have their own buttons. */
const EDITOR_TRANSITIONS = new Set(['revising', 'blocked', 'archived', 'draft']);

/** Content library and approval desk: every asset, its immutable versions, the human sign-off and where it is published. */
export default function AssetsPanel() {
  const isSuper = useIsSuperAdmin();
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
  const [assetId, setAssetId] = useState<string | null>(null);
  const detail = useAccData<AccAssetDetail | null>(() => (assetId ? aiCommandCentreApi.asset(assetId) : Promise.resolve(null)), assetId ?? 'none');
  const whereUsed = useAccData<WhereUsed | null>(() => (assetId ? aiCommandCentreApi.whereUsed(assetId) : Promise.resolve(null)), `wu:${assetId ?? 'none'}`);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [busy, setBusy] = useState(false);
  const [overrideReason, setOverrideReason] = useState('');
  const [targets, setTargets] = useState('');
  const [reason, setReason] = useState('');
  const [confirmWhereUsed, setConfirmWhereUsed] = useState(false);
  const [form, setForm] = useState({ skill: 'writing', profession: '', assetType: '', topic: '', difficulty: '', title: '', contentJson: '{}', second: false });
  const [newContent, setNewContent] = useState('');

  async function act(label: string, fn: () => Promise<unknown>) {
    setBusy(true);
    setMessage(null);
    try {
      const custom = await fn();
      setMessage({ tone: 'ok', text: typeof custom === 'string' ? custom : `${label} done.` });
      setConfirmWhereUsed(false);
      list.reload();
      detail.reload();
      whereUsed.reload();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  const parsedTargets = targets
    .split(',')
    .map((t) => t.trim())
    .filter(Boolean)
    .map((t) => {
      const i = t.indexOf(':');
      return i > 0 ? { kind: t.slice(0, i).trim(), ref: t.slice(i + 1).trim() } : { kind: 'library', ref: t };
    });

  const versions: AccAssetVersion[] = detail.data?.versions ?? [];
  const approvalsByVersion = (id: string) => (detail.data?.approvals ?? []).filter((a) => a.assetVersionId === id);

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
                      v{a.currentVersionNumber ?? '-'} <StatusBadge status={a.currentStatus} />
                    </td>
                    <td className={tdClass}>{a.publishedVersionId ? <Badge variant="success">published</Badge> : <span className="text-admin-fg-muted">-</span>}</td>
                    <td className={tdClass}>{formatTime(a.updatedAt)}</td>
                    <td className={tdClass}>
                      <Button variant="outline" size="sm" onClick={() => { setAssetId(a.id); setMessage(null); setConfirmWhereUsed(false); setReason(''); setOverrideReason(''); setTargets(''); setNewContent(''); }}>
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
      {detail.error ? <Notice tone="error">{detail.error}</Notice> : null}

      {detail.data && detail.data.asset.id === assetId ? (
        <Card>
          <CardHeader>
            <CardTitle>{detail.data.asset.title}</CardTitle>
            <CardDescription>
              {detail.data.asset.skill} / {detail.data.asset.assetType}
              {detail.data.asset.requiresSecondApproval ? ' / needs two different Super Admin approvals' : ''}
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-4 text-sm">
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
                        <span className="block text-xs text-admin-fg-muted">{formatTime(v.createdAt)}</span>
                      </td>
                      <td className={tdClass}>
                        <StatusBadge status={v.status} />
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
                          {canEdit
                            ? v.nextStates
                                .filter((s) => EDITOR_TRANSITIONS.has(s))
                                .map((s) => (
                                  <Button key={s} variant="outline" size="sm" disabled={busy} onClick={() => void act(`Move to ${s}`, () => aiCommandCentreApi.transition(v.id, s, reason.trim() || undefined))}>
                                    {s.replace(/_/g, ' ')}
                                  </Button>
                                ))
                            : null}
                          {isSuper && v.nextStates.includes('approved') ? (
                            <Button size="sm" disabled={busy} onClick={() => void act('Approval', async () => {
                              const r = await aiCommandCentreApi.approve(v.id, overrideReason.trim() || undefined);
                              return `Approval ${r.approvalsRecorded} of ${r.approvalsRequired} recorded${r.isOverride ? ' (labelled override)' : ''}${r.version.status === 'approved' ? '. The version is approved.' : '.'}`;
                            })}>
                              Approve
                            </Button>
                          ) : null}
                          {isSuper && v.nextStates.includes('staged') ? (
                            <Button size="sm" disabled={busy} onClick={() => void act('Staging', () => aiCommandCentreApi.stage(v.id))}>
                              Stage
                            </Button>
                          ) : null}
                          {isSuper && v.nextStates.includes('published') ? (
                            <Button size="sm" disabled={busy || parsedTargets.length === 0} onClick={() => void act('Publication', () => aiCommandCentreApi.publish(v.id, parsedTargets))}>
                              Publish
                            </Button>
                          ) : null}
                          {isSuper && v.nextStates.includes('unpublished') ? (
                            <Button variant="destructive" size="sm" disabled={busy || reason.trim().length < 3 || !whereUsed.data} onClick={() => void act('Unpublish', () => aiCommandCentreApi.unpublish(v.id, confirmWhereUsed, reason.trim()))}>
                              Unpublish
                            </Button>
                          ) : null}
                          {isSuper && v.status === 'unpublished' ? (
                            <Button variant="outline" size="sm" disabled={busy || reason.trim().length < 3 || !whereUsed.data} onClick={() => void act('Rollback', () => aiCommandCentreApi.rollbackAsset(detail.data!.asset.id, v.id, confirmWhereUsed, reason.trim()))}>
                              Roll back to this
                            </Button>
                          ) : null}
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            <div className="grid gap-3 md:grid-cols-2">
              {isSuper ? (
                <label className="text-xs font-medium text-admin-fg-muted">
                  Override reason (only for a version that is not a clean PASS; at least 20 characters; a clinical error, wrong key or leaked fact can never be overridden)
                  <textarea className={`${fieldClass} mt-1 h-16`} value={overrideReason} onChange={(e) => setOverrideReason(e.target.value)} maxLength={2000} />
                </label>
              ) : null}
              <label className="text-xs font-medium text-admin-fg-muted">
                Publication targets (comma separated, for example mock_bank:speaking-1, practice:live-patient)
                <input className={`${fieldClass} mt-1`} value={targets} onChange={(e) => setTargets(e.target.value)} />
              </label>
              <label className="text-xs font-medium text-admin-fg-muted">
                Reason (unpublish and rollback need one)
                <input className={`${fieldClass} mt-1`} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} />
              </label>
              <label className="flex items-center gap-2 text-xs font-medium text-admin-fg-muted">
                <input type="checkbox" checked={confirmWhereUsed} onChange={(e) => setConfirmWhereUsed(e.target.checked)} />
                I have read the where-used list below
              </label>
            </div>

            <div>
              <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Where used</p>
              {whereUsed.error ? <Notice tone="error">{whereUsed.error}</Notice> : null}
              {whereUsed.loading && !whereUsed.data ? <p className="text-admin-fg-muted">Loading...</p> : null}
              {whereUsed.data && whereUsed.data.items.length === 0 ? (
                <p className="text-admin-fg-muted">Not live anywhere.</p>
              ) : null}
              {whereUsed.data && whereUsed.data.items.length > 0 ? (
                <ul className="list-disc pl-5">
                  {whereUsed.data.items.map((w) => (
                    <li key={w.publicationId}>
                      v{w.versionNumber}: {w.targetKind} / {w.targetRef}
                    </li>
                  ))}
                </ul>
              ) : null}
            </div>

            {canEdit ? (
              <div className="space-y-2">
                <label className="block text-xs font-medium text-admin-fg-muted">
                  New version (JSON content; the previous version stays unchanged)
                  <textarea className={`${fieldClass} mt-1 h-28 font-mono`} value={newContent} onChange={(e) => setNewContent(e.target.value)} />
                </label>
                <Button variant="outline" size="sm" disabled={busy || !newContent.trim()} onClick={() => void act('New version', () => aiCommandCentreApi.addVersion(detail.data!.asset.id, newContent))}>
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
