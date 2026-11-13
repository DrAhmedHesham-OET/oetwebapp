'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccQaApi, type QaCaseHistoryItem, type QaRegressionDetail } from '@/lib/api/aicc-qa';
import { Notice, StatusBadge, errorText, formatTime, tableClass, tdClass, thClass, useAccData, useCanEdit, useIsSuperAdmin } from './shared';
import QaCaseForm, { type CaseFormOutput } from './qa-lab-case-form';
import { HistoryTable } from './qa-lab-cases';
import { SeverityBadge, roleLabel } from './qa-lab-shared';

const SOURCE_LABEL: Record<string, string> = {
  missed_defect: 'missed in an evaluation',
  release_incident: 'post-release incident',
  manual: 'added by hand',
};

/**
 * Regression cases (spec F13, AT-X10): a defect the reviewers missed, or a confirmed post-release bug, kept as a permanent test. The fixture must reproduce the
 * defect and, when a corrected version is stored, the correction must pass. Every evaluation that includes the case adds to its QA Lab history.
 */
export default function QaRegressionsSection() {
  const canEdit = useCanEdit();
  const isSuper = useIsSuperAdmin();
  const [status, setStatus] = useState<'active' | 'archived'>('active');
  // The key travels inside the loaded data, so a list loaded for a previous filter is never shown as the current one.
  const list = useAccData(async () => {
    const r = await aiccQaApi.regressions({ status });
    return { key: status, items: r.items };
  }, status);
  const listCurrent = list.data?.key === status;
  const [openId, setOpenId] = useState<string | null>(null);
  const detail = useAccData<{ id: string; d: QaRegressionDetail; h: QaCaseHistoryItem[] } | null>(async () => {
    if (!openId) return null;
    const [d, h] = await Promise.all([aiccQaApi.regression(openId), aiccQaApi.regressionHistory(openId)]);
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
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
      <Card>
        <CardHeader>
          <CardTitle>Regression cases</CardTitle>
          <CardDescription>
            Create one from a missed defect on the Evaluations screen, from a confirmed release incident on the Escapes screen, or by hand below. A regression case is never lost: it
            stays until a Super Admin archives it.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          <div className="flex items-center gap-2 text-xs text-admin-fg-muted">
            <label htmlFor="qa-reg-status">Show</label>
            <select id="qa-reg-status" className="rounded-admin-lg border border-admin-border bg-admin-bg-surface px-2 py-1 text-sm" value={status} onChange={(e) => setStatus(e.target.value as 'active' | 'archived')}>
              <option value="active">Active</option>
              <option value="archived">Archived</option>
            </select>
          </div>
          {list.error ? <Notice tone="error">{list.error}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Case</th>
                  <th className={thClass}>Source</th>
                  <th className={thClass}>Defects</th>
                  <th className={thClass}>Missed by</th>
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
                        {c.skill}
                        {c.hasCorrectedVersion ? ', with a corrected version' : ''}
                      </span>
                    </td>
                    <td className={tdClass}>{SOURCE_LABEL[c.sourceKind] ?? c.sourceKind}</td>
                    <td className={tdClass}>{c.defectCount}</td>
                    <td className={tdClass}>{c.missedBy.length === 0 ? '-' : Array.from(new Set(c.missedBy.map((r) => roleLabel(r.role)))).join(', ')}</td>
                    <td className={tdClass}>
                      <StatusBadge status={c.status} />
                    </td>
                    <td className={tdClass}>
                      <div className="flex flex-wrap gap-1">
                        <Button variant="outline" size="sm" onClick={() => { setOpenId(c.id); setMessage(null); }}>
                          Open
                        </Button>
                        {isSuper ? (
                          <Button variant="outline" size="sm" disabled={busy} onClick={() => void act(c.status === 'active' ? 'Archiving' : 'Restoring', () => aiccQaApi.archiveRegression(c.id, c.status === 'active'))}>
                            {c.status === 'active' ? 'Archive' : 'Restore'}
                          </Button>
                        ) : null}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!listCurrent && !list.error ? <p className="py-3 text-sm text-admin-fg-muted">Loading...</p> : null}
            {listCurrent && !list.loading && !list.error && items.length === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No regression case yet.</p> : null}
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
              {open.d.summary.skill}, {open.d.assetType}. Source: {SOURCE_LABEL[open.d.summary.sourceKind] ?? open.d.summary.sourceKind}
              {open.d.summary.sourceRef ? ` (${open.d.summary.sourceRef})` : ''}. Added {formatTime(open.d.summary.createdAt)}.
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-4 text-sm">
            {open.d.notes ? <p>{open.d.notes}</p> : null}
            <div className="space-y-1">
              <h4 className="text-sm font-medium">Defects the fixture must reproduce</h4>
              <ul className="space-y-1">
                {open.d.expectedDefects.map((d) => (
                  <li key={d.id} className="flex flex-wrap items-center gap-2">
                    <SeverityBadge severity={d.severity} />
                    <span>{d.description}</span>
                    <span className="text-xs text-admin-fg-muted">
                      {d.category.replace(/_/g, ' ')}
                      {d.anchor ? ` at ${d.anchor}` : ''}
                    </span>
                  </li>
                ))}
              </ul>
            </div>
            {open.d.summary.missedBy.length > 0 ? (
              <div className="space-y-1">
                <h4 className="text-sm font-medium">The reviewer set that missed it</h4>
                <ul className="flex flex-wrap gap-1">
                  {open.d.summary.missedBy.map((r, i) => (
                    <li key={`${r.role}:${r.provider}:${r.model}:${i}`}>
                      <Badge variant="outline">
                        {roleLabel(r.role)}
                        {r.provider ? `, ${r.provider}` : ''}
                        {r.model ? ` / ${r.model}` : ''}
                      </Badge>
                    </li>
                  ))}
                </ul>
              </div>
            ) : null}
            <details className="rounded-admin-lg border border-admin-border p-2">
              <summary className="cursor-pointer text-xs font-medium">Fixture content</summary>
              <pre className="mt-2 max-h-96 overflow-auto whitespace-pre-wrap text-xs">{open.d.contentJson}</pre>
            </details>
            {open.d.correctedContentJson ? (
              <details className="rounded-admin-lg border border-admin-border p-2">
                <summary className="cursor-pointer text-xs font-medium">Corrected version (must pass as a clean case)</summary>
                <pre className="mt-2 max-h-96 overflow-auto whitespace-pre-wrap text-xs">{open.d.correctedContentJson}</pre>
              </details>
            ) : null}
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
            <CardTitle>Add a regression case by hand</CardTitle>
            <CardDescription>For a confirmed bug you already hold as text. The fixture is the exact content that held the defect.</CardDescription>
          </CardHeader>
          <CardContent>
            <QaCaseForm
              mode="regression"
              busy={busy}
              onSubmit={(v: CaseFormOutput) =>
                act('Saving the regression case', () =>
                  aiccQaApi.createRegression({
                    name: v.name,
                    skill: v.skill,
                    profession: v.profession,
                    assetType: v.assetType,
                    contentJson: v.contentJson,
                    correctedContentJson: v.correctedContentJson,
                    expectedDefects: v.expectedDefects,
                    sourceKind: 'manual',
                    notes: v.notes,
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
