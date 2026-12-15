'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccQaApi, type QaCaseDetail, type QaCaseHistoryItem } from '@/lib/api/aicc-qa';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useCanEdit, useIsSuperAdmin } from './shared';
import QaCaseForm, { type CaseFormOutput } from './qa-lab-case-form';
import { Field, QA_SKILLS, SeverityBadge, ratio } from './qa-lab-shared';

/** Shared by the golden-case and the regression-case screens: how one case did in each evaluation it took part in (QA Lab history, AT-X10). */
export function HistoryTable({ items }: { items: QaCaseHistoryItem[] }) {
  if (items.length === 0) return <p className="text-sm text-admin-fg-muted">This case has not been part of an evaluation yet.</p>;
  return (
    <div className="overflow-x-auto">
      <table className={tableClass}>
        <thead>
          <tr>
            <th className={thClass}>Evaluation</th>
            <th className={thClass}>Profile</th>
            <th className={thClass}>Run at</th>
            <th className={thClass}>Variant</th>
            <th className={thClass}>State</th>
            <th className={thClass}>Review result</th>
            <th className={thClass}>Planted defects found</th>
            <th className={thClass}>False alarm</th>
          </tr>
        </thead>
        <tbody>
          {items.map((h) => (
            <tr key={`${h.evaluationId}:${h.variant}`}>
              <td className={tdClass}>{h.evaluationName}</td>
              <td className={tdClass}>{h.profile}</td>
              <td className={tdClass}>{formatTime(h.createdAt)}</td>
              <td className={tdClass}>{h.variant}</td>
              <td className={tdClass}>{h.state.replace(/_/g, ' ')}</td>
              <td className={tdClass}>{h.finalResult ? <StatusBadge status={h.finalResult} /> : 'None'}</td>
              <td className={tdClass}>
                {h.state === 'finished' ? ratio(h.defectsDetected, h.defectsTotal) : 'No data'}
                {h.missedDefects.length > 0 ? <span className="block text-xs text-admin-fg-muted">Missed: {h.missedDefects.join('; ')}</span> : null}
              </td>
              <td className={tdClass}>{h.falseAlarm === null ? 'No data' : h.falseAlarm ? <Badge variant="danger">yes</Badge> : <Badge variant="success">no</Badge>}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/** Golden cases (spec section 05, F10): owner-supplied planted-defect and clean cases. Visible to admins only and never shown to builder agents. */
export default function QaCasesSection() {
  const canEdit = useCanEdit();
  const isSuper = useIsSuperAdmin();
  const [skill, setSkill] = useState('');
  const [status, setStatus] = useState<'active' | 'archived' | ''>('active');
  // The key travels inside the loaded data, so a list loaded for a previous filter is never shown as the current one.
  const listKey = `${skill}|${status}`;
  const list = useAccData(async () => {
    const r = await aiccQaApi.cases({ skill: skill || undefined, status: status || undefined });
    return { key: listKey, items: r.items };
  }, listKey);
  const listCurrent = list.data?.key === listKey;
  const [openId, setOpenId] = useState<string | null>(null);
  const detail = useAccData<{ id: string; d: QaCaseDetail; h: QaCaseHistoryItem[] } | null>(async () => {
    if (!openId) return null;
    const [d, h] = await Promise.all([aiccQaApi.caseDetail(openId), aiccQaApi.caseHistory(openId)]);
    return { id: openId, d, h: h.items };
  }, openId ?? 'none');
  const open = detail.data && detail.data.id === openId ? detail.data : null;
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [busy, setBusy] = useState(false);

  async function act(label: string, fn: () => Promise<unknown>): Promise<boolean> {
    setBusy(true);
    setMessage(null);
    try {
      await fn();
      setMessage({ tone: 'ok', text: `${label} done.` });
      list.reload();
      detail.reload();
      return true;
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
      return false;
    } finally {
      setBusy(false);
    }
  }

  const items = list.data && listCurrent ? list.data.items : [];

  return (
    <div className="space-y-4">
      <Notice tone="info">
        Golden cases are for you and your reviewers only: they are never shown to builder agents, and reviewers are never told which defects were planted. Cases cannot be edited once saved
        (a correction is a new case), so every evaluation stays reproducible.
      </Notice>
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

      <Card>
        <CardHeader>
          <CardTitle>Golden cases</CardTitle>
          <CardDescription>
            A planted case holds defects of known category and severity; a clean case holds none. A canary is a planted defect kept to watch live reviewer detection over time.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          <div className="grid gap-3 sm:grid-cols-4">
            <Field label="Skill" htmlFor="qa-cases-skill">
              <select id="qa-cases-skill" className={fieldClass} value={skill} onChange={(e) => setSkill(e.target.value)}>
                <option value="">All skills</option>
                {QA_SKILLS.map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
              </select>
            </Field>
            <Field label="Status" htmlFor="qa-cases-status">
              <select id="qa-cases-status" className={fieldClass} value={status} onChange={(e) => setStatus(e.target.value as 'active' | 'archived' | '')}>
                <option value="active">Active</option>
                <option value="archived">Archived</option>
                <option value="">Both</option>
              </select>
            </Field>
          </div>
          {list.error ? <Notice tone="error">{list.error}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Case</th>
                  <th className={thClass}>Skill</th>
                  <th className={thClass}>Kind</th>
                  <th className={thClass}>Planted defects</th>
                  <th className={thClass}>Status</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {items.map((c) => (
                  <tr key={c.id} className={openId === c.id ? 'bg-admin-bg-muted/40' : undefined}>
                    <td className={tdClass}>
                      {c.name}
                      <span className="block text-xs text-admin-fg-muted">
                        {c.assetType}
                        {c.profession ? `, ${c.profession}` : ''}
                      </span>
                    </td>
                    <td className={tdClass}>{c.skill}</td>
                    <td className={tdClass}>
                      <span className="flex flex-wrap gap-1">
                        <Badge variant={c.isClean ? 'success' : 'warning'}>{c.isClean ? 'clean' : 'planted'}</Badge>
                        {c.isCanary ? <Badge variant="info">canary</Badge> : null}
                      </span>
                    </td>
                    <td className={tdClass}>{c.isClean ? 'None' : `${c.defectCount} (${c.criticalHighCount} critical or high)`}</td>
                    <td className={tdClass}>
                      <StatusBadge status={c.status} />
                    </td>
                    <td className={tdClass}>
                      <div className="flex flex-wrap gap-1">
                        <Button variant="outline" size="sm" onClick={() => { setOpenId(c.id); setMessage(null); }}>
                          Open
                        </Button>
                        {isSuper ? (
                          <>
                            <Button variant="outline" size="sm" disabled={busy} onClick={() => void act(c.status === 'active' ? 'Archiving' : 'Restoring', () => aiccQaApi.archiveCase(c.id, c.status === 'active'))}>
                              {c.status === 'active' ? 'Archive' : 'Restore'}
                            </Button>
                            <Button
                              variant="destructive"
                              size="sm"
                              disabled={busy}
                              onClick={() => {
                                if (!window.confirm('Delete this case for good? This only works for a case no evaluation has used; otherwise archive it.')) return;
                                void act('Deletion', async () => {
                                  await aiccQaApi.deleteCase(c.id);
                                  if (openId === c.id) setOpenId(null);
                                });
                              }}
                            >
                              Delete
                            </Button>
                          </>
                        ) : null}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!listCurrent && !list.error ? <p className="py-3 text-sm text-admin-fg-muted">Loading...</p> : null}
            {listCurrent && !list.loading && !list.error && items.length === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No case matches.</p> : null}
          </div>
        </CardContent>
      </Card>

      {detail.error ? <Notice tone="error">{detail.error}</Notice> : null}
      {openId && !open && detail.loading ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
      {open ? (
        <Card>
          <CardHeader>
            <CardTitle>{open.d.summary.name}</CardTitle>
            <CardDescription>
              {open.d.summary.skill}
              {open.d.summary.profession ? `, ${open.d.summary.profession}` : ''}, {open.d.summary.assetType}. Content hash {open.d.contentHash.slice(0, 12)}. Added {formatTime(open.d.summary.createdAt)}.
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-4 text-sm">
            {open.d.notes ? <p>{open.d.notes}</p> : null}
            {open.d.expectedDefects.length > 0 ? (
              <div className="space-y-1">
                <h4 className="text-sm font-medium">Planted defects</h4>
                <ul className="space-y-1">
                  {open.d.expectedDefects.map((d) => (
                    <li key={d.id} className="flex flex-wrap items-center gap-2">
                      <SeverityBadge severity={d.severity} />
                      <span>{d.description}</span>
                      <span className="text-xs text-admin-fg-muted">
                        {d.category.replace(/_/g, ' ')}
                        {d.anchor ? ` at ${d.anchor}` : ''}
                        {d.machineCheckable ? ', machine-checkable' : ''}
                      </span>
                    </li>
                  ))}
                </ul>
              </div>
            ) : (
              <p className="text-admin-fg-muted">A clean case: no defect was planted.</p>
            )}
            <details className="rounded-admin-lg border border-admin-border p-2">
              <summary className="cursor-pointer text-xs font-medium">Content</summary>
              <pre className="mt-2 max-h-96 overflow-auto whitespace-pre-wrap text-xs">{open.d.contentJson}</pre>
            </details>
            <div className="space-y-1">
              <h4 className="text-sm font-medium">QA Lab history of this case</h4>
              <HistoryTable items={open.h} />
            </div>
          </CardContent>
        </Card>
      ) : null}

      {canEdit ? (
        <Card>
          <CardHeader>
            <CardTitle>Add a golden case</CardTitle>
            <CardDescription>The case is saved as it is and checked at once: the profession must be one the rulebooks know, and the content needs its grounding field.</CardDescription>
          </CardHeader>
          <CardContent>
            <QaCaseForm
              mode="golden"
              busy={busy}
              onSubmit={(v: CaseFormOutput) =>
                act('Saving the case', () =>
                  aiccQaApi.createCase({
                    name: v.name,
                    skill: v.skill,
                    profession: v.profession,
                    assetType: v.assetType,
                    contentJson: v.contentJson,
                    isClean: v.isClean,
                    isCanary: v.isCanary,
                    notes: v.notes,
                    expectedDefects: v.expectedDefects,
                  }),
                )
              }
            />
          </CardContent>
        </Card>
      ) : null}
    </div>
  );
}
