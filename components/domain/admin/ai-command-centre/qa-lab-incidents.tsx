'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccQaApi, type QaIncidentDetail } from '@/lib/api/aicc-qa';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useCanEdit } from './shared';
import { Field, QA_CATEGORIES, SeverityBadge, Stat, pct, ratio, roleLabel } from './qa-lab-shared';

const INCIDENT_TONE = { reported: 'warning', confirmed: 'danger', dismissed: 'muted' } as const;

/**
 * Post-release escape tracking (spec F13): record a problem found after publication, see which reviewer roles and models reviewed that exact version and did not
 * flag it, and turn a confirmed incident into a permanent regression case. Escape rates are small-number estimates, shown with their counts.
 */
export default function QaIncidentsSection() {
  const canEdit = useCanEdit();
  const [days, setDays] = useState(365);
  const escapes = useAccData(() => aiccQaApi.escapes(days), String(days));
  const [filter, setFilter] = useState<'' | 'reported' | 'confirmed' | 'dismissed'>('');
  // The key travels inside the loaded data, so a list loaded for a previous filter is never shown as the current one.
  const list = useAccData(async () => {
    const r = await aiccQaApi.incidents({ status: filter || undefined });
    return { key: filter, items: r.items };
  }, filter);
  const listCurrent = list.data?.key === filter;
  const [openId, setOpenId] = useState<string | null>(null);
  const detail = useAccData<{ id: string; d: QaIncidentDetail } | null>(
    async () => (openId ? { id: openId, d: await aiccQaApi.incident(openId) } : null),
    openId ?? 'none',
  );
  const open = detail.data && detail.data.id === openId ? detail.data.d : null;
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [busy, setBusy] = useState(false);

  const [versionId, setVersionId] = useState('');
  const [description, setDescription] = useState('');
  const [severity, setSeverity] = useState('high');
  const [category, setCategory] = useState('clinical_error');
  const [anchor, setAnchor] = useState('');
  const [discoveredBy, setDiscoveredBy] = useState('');
  const [discoveredAt, setDiscoveredAt] = useState('');
  const [note, setNote] = useState('');
  const [corrected, setCorrected] = useState('');

  async function act(label: string, fn: () => Promise<unknown>): Promise<boolean> {
    setBusy(true);
    setMessage(null);
    try {
      const custom = await fn();
      setMessage({ tone: 'ok', text: typeof custom === 'string' ? custom : `${label} done.` });
      list.reload();
      detail.reload();
      escapes.reload();
      return true;
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
      return false;
    } finally {
      setBusy(false);
    }
  }

  const items = list.data && listCurrent ? list.data.items : [];
  // The report states the period it covers, so a report for a previously chosen period is never shown for the current one.
  const report = escapes.data && escapes.data.days === days ? escapes.data : null;

  return (
    <div className="space-y-4">
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

      <Card>
        <CardHeader>
          <CardTitle>Escape rate by reviewer role</CardTitle>
          <CardDescription>
            Only confirmed incidents count. A role &quot;missed&quot; an incident when it reviewed that exact version and raised no finding with the incident&apos;s category or location.
            &quot;Flagged but released&quot; means it did flag it and a person set the finding aside.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          <div className="flex items-center gap-2 text-xs text-admin-fg-muted">
            <label htmlFor="qa-esc-days">Period</label>
            <select id="qa-esc-days" className="rounded-admin-lg border border-admin-border bg-admin-bg-surface px-2 py-1 text-sm" value={days} onChange={(e) => setDays(Number(e.target.value))}>
              <option value={30}>Last 30 days</option>
              <option value={90}>Last 90 days</option>
              <option value={180}>Last 180 days</option>
              <option value={365}>Last year</option>
              <option value={1095}>Last 3 years</option>
            </select>
          </div>
          {escapes.error ? <Notice tone="error">{escapes.error}</Notice> : null}
          {!report && !escapes.error ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
          {report ? (
            <>
              <div className="grid gap-2 sm:grid-cols-4">
                <Stat label="Confirmed incidents" value={report.confirmedIncidents} hint={`${report.reportedIncidents} reported, not yet decided`} />
                <Stat label="Versions released" value={report.releasedVersions} hint="Published in the period" />
                <Stat label="Overall escape rate" value={pct(report.overallEscapeRate, 1)} hint="Escaped versions divided by released versions" />
              </div>
              {report.byRole.length > 0 ? (
                <div className="overflow-x-auto">
                  <table className={tableClass}>
                    <thead>
                      <tr>
                        <th className={thClass}>Role</th>
                        <th className={thClass}>Released versions it reviewed</th>
                        <th className={thClass}>Escapes it missed</th>
                        <th className={thClass}>Escape rate</th>
                        <th className={thClass}>Flagged but released</th>
                      </tr>
                    </thead>
                    <tbody>
                      {report.byRole.map((r) => (
                        <tr key={r.role}>
                          <td className={tdClass}>{r.label}</td>
                          <td className={tdClass}>{r.releasedVersionsReviewed}</td>
                          <td className={tdClass}>{ratio(r.escapesMissed, r.releasedVersionsReviewed)}</td>
                          <td className={tdClass}>{pct(r.escapeRate, 1)}</td>
                          <td className={tdClass}>{r.escapesFlaggedButReleased}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              ) : (
                <p className="text-sm text-admin-fg-muted">Nothing to attribute yet: no confirmed incident and no released version reviewed by a model in this period.</p>
              )}
              <ul className="list-disc space-y-1 pl-5 text-xs text-admin-fg-muted">
                {report.notes.map((n) => (
                  <li key={n}>{n}</li>
                ))}
              </ul>
            </>
          ) : null}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Release incidents</CardTitle>
          <CardDescription>A problem discovered after a version was published. Reported is a claim; confirm it once you have checked.</CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          <div className="flex items-center gap-2 text-xs text-admin-fg-muted">
            <label htmlFor="qa-inc-filter">Show</label>
            <select id="qa-inc-filter" className="rounded-admin-lg border border-admin-border bg-admin-bg-surface px-2 py-1 text-sm" value={filter} onChange={(e) => setFilter(e.target.value as '' | 'reported' | 'confirmed' | 'dismissed')}>
              <option value="">All</option>
              <option value="reported">Reported</option>
              <option value="confirmed">Confirmed</option>
              <option value="dismissed">Dismissed</option>
            </select>
          </div>
          {list.error ? <Notice tone="error">{list.error}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Asset</th>
                  <th className={thClass}>Problem</th>
                  <th className={thClass}>Severity</th>
                  <th className={thClass}>Found by</th>
                  <th className={thClass}>Status</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {items.map((i) => (
                  <tr key={i.id} className={openId === i.id ? 'bg-admin-bg-muted/40' : undefined}>
                    <td className={tdClass}>
                      {i.assetTitle}
                      <span className="block text-xs text-admin-fg-muted">{i.skill}</span>
                    </td>
                    <td className={tdClass}>
                      {i.description}
                      <span className="block text-xs text-admin-fg-muted">{i.category.replace(/_/g, ' ')}</span>
                    </td>
                    <td className={tdClass}>
                      <SeverityBadge severity={i.severity} />
                    </td>
                    <td className={tdClass}>
                      {i.discoveredBy}
                      <span className="block text-xs text-admin-fg-muted">{formatTime(i.discoveredAt)}</span>
                    </td>
                    <td className={tdClass}>
                      <Badge variant={INCIDENT_TONE[i.status] ?? 'default'}>{i.status}</Badge>
                      {i.linkedRegressionId ? <Badge variant="info" className="ml-1">regression case</Badge> : null}
                    </td>
                    <td className={tdClass}>
                      <Button variant="outline" size="sm" onClick={() => { setOpenId(i.id); setMessage(null); setNote(''); setCorrected(''); }}>
                        Open
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!listCurrent && !list.error ? <p className="py-3 text-sm text-admin-fg-muted">Loading...</p> : null}
            {listCurrent && !list.loading && !list.error && items.length === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No incident recorded.</p> : null}
          </div>
        </CardContent>
      </Card>

      {detail.error ? <Notice tone="error">{detail.error}</Notice> : null}
      {openId && !open && detail.loading ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
      {open ? (
        <Card>
          <CardHeader>
            <CardTitle>{open.summary.assetTitle}</CardTitle>
            <CardDescription>
              Version {open.summary.assetVersionId}, found by {open.summary.discoveredBy} on {formatTime(open.summary.discoveredAt)}. {open.description}
              {open.anchor ? ` Location: ${open.anchor}.` : ''}
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-4 text-sm">
            <div className="flex flex-wrap items-center gap-2">
              <SeverityBadge severity={open.summary.severity} />
              <Badge variant="outline">{open.summary.category.replace(/_/g, ' ')}</Badge>
              <Badge variant={INCIDENT_TONE[open.summary.status] ?? 'default'}>{open.summary.status}</Badge>
              {open.note ? <span className="text-xs text-admin-fg-muted">Note: {open.note}</span> : null}
            </div>

            <div className="grid gap-3 sm:grid-cols-2">
              <div className="space-y-1">
                <h4 className="text-sm font-medium">Roles that missed it</h4>
                {open.attribution.rolesMissed.length === 0 ? (
                  <p className="text-xs text-admin-fg-muted">None: every role that reviewed this version flagged it.</p>
                ) : (
                  <ul className="flex flex-wrap gap-1">
                    {open.attribution.rolesMissed.map((r) => (
                      <li key={r}>
                        <Badge variant="danger">{roleLabel(r)}</Badge>
                      </li>
                    ))}
                  </ul>
                )}
              </div>
              <div className="space-y-1">
                <h4 className="text-sm font-medium">Roles that flagged it</h4>
                {open.attribution.rolesFlagged.length === 0 ? (
                  <p className="text-xs text-admin-fg-muted">None.</p>
                ) : (
                  <ul className="flex flex-wrap gap-1">
                    {open.attribution.rolesFlagged.map((r) => (
                      <li key={r}>
                        <Badge variant="warning">{roleLabel(r)}</Badge>
                      </li>
                    ))}
                  </ul>
                )}
              </div>
            </div>
            <p className="text-xs text-admin-fg-muted">{open.attribution.note}</p>

            <div className="space-y-1">
              <h4 className="text-sm font-medium">Reviewers of this exact version</h4>
              {open.attribution.reviewers.length === 0 ? (
                <p className="text-xs text-admin-fg-muted">No review was recorded for this version (it may have been approved without a model review).</p>
              ) : (
                <div className="overflow-x-auto">
                  <table className={tableClass}>
                    <thead>
                      <tr>
                        <th className={thClass}>Role</th>
                        <th className={thClass}>Provider and model</th>
                        <th className={thClass}>Review</th>
                        <th className={thClass}>Flagged it</th>
                      </tr>
                    </thead>
                    <tbody>
                      {open.attribution.reviewers.map((r, i) => (
                        <tr key={`${r.runId}:${r.role}:${r.model}:${i}`}>
                          <td className={tdClass}>{r.roleLabel}</td>
                          <td className={tdClass}>{r.provider ? `${r.provider} / ${r.model ?? 'Not recorded'}` : 'the platform'}</td>
                          <td className={tdClass}>
                            {r.profile}, round {r.round}
                          </td>
                          <td className={tdClass}>{r.flagged ? <Badge variant="warning">yes</Badge> : <Badge variant="danger">no</Badge>}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>

            {open.attribution.findings.length > 0 ? (
              <details className="rounded-admin-lg border border-admin-border p-2">
                <summary className="cursor-pointer text-xs font-medium">Findings that existed on this version ({open.attribution.findings.length})</summary>
                <ul className="mt-2 space-y-2">
                  {open.attribution.findings.map((f) => (
                    <li key={f.id} className="text-xs">
                      <SeverityBadge severity={f.severity} /> {roleLabel(f.role)}, {f.category.replace(/_/g, ' ')} at <code>{f.anchor}</code> <StatusBadge status={f.status} />
                      {!f.quoteVerified ? <Badge variant="warning" className="ml-1">check quote</Badge> : null}
                      <span className="block text-admin-fg-muted">{f.explanation}</span>
                    </li>
                  ))}
                </ul>
              </details>
            ) : null}

            {canEdit ? (
              <div className="space-y-3 rounded-admin-lg border border-admin-border p-3">
                <Field label="Note for a decision (required to dismiss)" htmlFor="qa-inc-note">
                  <input id="qa-inc-note" className={fieldClass} value={note} maxLength={1000} onChange={(e) => setNote(e.target.value)} />
                </Field>
                <div className="flex flex-wrap gap-2">
                  {open.summary.status !== 'confirmed' ? (
                    <Button disabled={busy} onClick={() => void act('Confirmation', async () => { await aiccQaApi.setIncidentStatus(open.summary.id, 'confirmed', note.trim() || undefined); })}>
                      Confirm this incident
                    </Button>
                  ) : null}
                  {open.summary.status !== 'dismissed' ? (
                    <Button variant="destructive" disabled={busy || note.trim().length < 5} onClick={() => void act('Dismissal', async () => { await aiccQaApi.setIncidentStatus(open.summary.id, 'dismissed', note.trim()); })}>
                      Dismiss
                    </Button>
                  ) : null}
                  {open.summary.status !== 'reported' ? (
                    <Button variant="outline" disabled={busy} onClick={() => void act('Reopening', async () => { await aiccQaApi.setIncidentStatus(open.summary.id, 'reported', note.trim() || undefined); })}>
                      Back to reported
                    </Button>
                  ) : null}
                </div>

                {open.summary.status === 'confirmed' && !open.summary.linkedRegressionId ? (
                  <div className="space-y-2 border-t border-admin-border pt-3">
                    <h4 className="text-sm font-medium">Convert to regression case</h4>
                    <p className="text-xs text-admin-fg-muted">
                      The exact content of this version becomes the fixture and the incident&apos;s own description is the defect, stored with the reviewers that missed it.
                    </p>
                    <Field label="Corrected version (optional JSON)" htmlFor="qa-inc-corrected" hint="When given, evaluations also run it as a clean case, so the fix is proven to pass.">
                      <textarea id="qa-inc-corrected" className={`${fieldClass} font-mono`} rows={5} value={corrected} onChange={(e) => setCorrected(e.target.value)} />
                    </Field>
                    <Button
                      variant="outline"
                      disabled={busy}
                      onClick={() =>
                        void act('Conversion', async () => {
                          if (corrected.trim()) JSON.parse(corrected);
                          const created = await aiccQaApi.regressionFromIncident({ incidentId: open.summary.id, correctedContentJson: corrected.trim() || undefined });
                          return `Regression case "${created.summary.name}" saved.`;
                        })
                      }
                    >
                      Save regression case
                    </Button>
                  </div>
                ) : null}
              </div>
            ) : null}
          </CardContent>
        </Card>
      ) : null}

      {canEdit ? (
        <Card>
          <CardHeader>
            <CardTitle>Record an incident</CardTitle>
            <CardDescription>Use the id of the exact asset version that was published (shown in the Library and publishing screen).</CardDescription>
          </CardHeader>
          <CardContent>
            <form
              className="space-y-3"
              onSubmit={(e) => {
                e.preventDefault();
                void act('Recording the incident', async () => {
                  const created = await aiccQaApi.createIncident({
                    assetVersionId: versionId.trim(),
                    description: description.trim(),
                    severity,
                    category,
                    anchor: anchor.trim() || undefined,
                    discoveredBy: discoveredBy.trim(),
                    discoveredAt: discoveredAt ? new Date(discoveredAt).toISOString() : undefined,
                  });
                  setOpenId(created.summary.id);
                  setNote('');
                  setCorrected('');
                  setVersionId('');
                  setDescription('');
                  setAnchor('');
                  return 'Incident recorded. It stays reported until you confirm it.';
                });
              }}
            >
              <div className="grid gap-3 sm:grid-cols-2">
                <Field label="Asset version id" htmlFor="qa-inc-version">
                  <input id="qa-inc-version" className={fieldClass} value={versionId} maxLength={64} onChange={(e) => setVersionId(e.target.value)} required />
                </Field>
                <Field label="Found by" htmlFor="qa-inc-by" hint="For example candidate report, tutor, admin audit.">
                  <input id="qa-inc-by" className={fieldClass} value={discoveredBy} maxLength={128} onChange={(e) => setDiscoveredBy(e.target.value)} required />
                </Field>
                <Field label="Severity" htmlFor="qa-inc-severity">
                  <select id="qa-inc-severity" className={fieldClass} value={severity} onChange={(e) => setSeverity(e.target.value)}>
                    <option value="critical">critical</option>
                    <option value="high">high</option>
                    <option value="medium">medium</option>
                    <option value="low">low</option>
                  </select>
                </Field>
                <Field label="Category" htmlFor="qa-inc-category">
                  <select id="qa-inc-category" className={fieldClass} value={category} onChange={(e) => setCategory(e.target.value)}>
                    {QA_CATEGORIES.map((c) => (
                      <option key={c} value={c}>
                        {c.replace(/_/g, ' ')}
                      </option>
                    ))}
                  </select>
                </Field>
                <Field label="Location (optional)" htmlFor="qa-inc-anchor" hint="The path in the content, for example notes[2]. Helps tell a miss from a different problem.">
                  <input id="qa-inc-anchor" className={fieldClass} value={anchor} maxLength={256} onChange={(e) => setAnchor(e.target.value)} />
                </Field>
                <Field label="When it was found (optional)" htmlFor="qa-inc-when">
                  <input id="qa-inc-when" type="datetime-local" className={fieldClass} value={discoveredAt} onChange={(e) => setDiscoveredAt(e.target.value)} />
                </Field>
              </div>
              <Field label="What was found" htmlFor="qa-inc-description">
                <textarea id="qa-inc-description" className={fieldClass} rows={3} value={description} maxLength={2000} onChange={(e) => setDescription(e.target.value)} required />
              </Field>
              <Button type="submit" disabled={busy || versionId.trim().length === 0 || description.trim().length < 5 || discoveredBy.trim().length === 0}>
                Record incident
              </Button>
            </form>
          </CardContent>
        </Card>
      ) : null}
    </div>
  );
}
