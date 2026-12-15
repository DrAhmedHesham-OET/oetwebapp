'use client';

import { useState } from 'react';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccQaApi, type QaConflictRow } from '@/lib/api/aicc-qa';
import { Notice, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData } from './shared';
import { Field, QA_SKILLS, Stat, dateInput, dayToIso, pct, roleLabel } from './qa-lab-shared';

function ConflictTable({ rows, empty }: { rows: QaConflictRow[]; empty: string }) {
  if (rows.length === 0) return <p className="text-sm text-admin-fg-muted">{empty}</p>;
  return (
    <div className="overflow-x-auto">
      <table className={tableClass}>
        <thead>
          <tr>
            <th className={thClass}>Category</th>
            <th className={thClass}>Rule</th>
            <th className={thClass}>Times</th>
            <th className={thClass}>Reviewers involved</th>
            <th className={thClass}>Most common disagreement</th>
            <th className={thClass}>Examples</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={`${r.kind}:${r.label}:${r.ruleId ?? ''}`}>
              <td className={tdClass}>{r.label.replace(/_/g, ' ')}</td>
              <td className={tdClass}>{r.ruleId ?? 'None'}</td>
              <td className={tdClass}>{r.count}</td>
              <td className={tdClass}>{r.roles.map(roleLabel).join(', ')}</td>
              <td className={tdClass}>
                <ul className="space-y-0.5 text-xs">
                  {r.patterns.map((p) => (
                    <li key={p}>{p}</li>
                  ))}
                </ul>
              </td>
              <td className={tdClass}>
                <ul className="space-y-1 text-xs text-admin-fg-muted">
                  {r.examples.map((x) => (
                    <li key={`${x.versionId}:${x.anchor}`}>
                      <code>{x.anchor}</code> in version {x.versionId.slice(0, 8)}: &quot;{x.quote}&quot;
                    </li>
                  ))}
                </ul>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/**
 * Disagreement mining (spec F15): where reviewers keep disagreeing, and which rules people keep dismissing, across completed reviews. A read-only report for the
 * owner: nothing here changes a finding, a rule or a review. Planted-defect QA cases are left out unless you ask for them.
 */
export default function QaDisagreementsSection() {
  const [since, setSince] = useState(dateInput(-90));
  const [until, setUntil] = useState(dateInput(0));
  const [skill, setSkill] = useState('');
  const [includeQa, setIncludeQa] = useState(false);
  const [applied, setApplied] = useState({ since: dateInput(-90), until: dateInput(0), skill: '', includeQa: false });
  const appliedKey = JSON.stringify(applied);
  // The key travels inside the loaded data, so a report run for earlier inputs is never shown as the current one.
  const report = useAccData(
    async () => ({
      key: appliedKey,
      report: await aiccQaApi.disagreements({
        since: dayToIso(applied.since),
        until: dayToIso(applied.until, true),
        skill: applied.skill || undefined,
        includeQa: applied.includeQa || undefined,
      }),
    }),
    appliedKey,
  );
  const r = report.data && report.data.key === appliedKey ? report.data.report : null;

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Reviewer disagreements</CardTitle>
          <CardDescription>
            Pick a period and run the report. It reads completed model reviews only; the validators are not reviewers and are left out.
          </CardDescription>
        </CardHeader>
        <CardContent>
          <form
            className="grid gap-3 sm:grid-cols-5"
            onSubmit={(e) => {
              e.preventDefault();
              const next = { since, until, skill, includeQa };
              // The same inputs give the same key, which would not load again: run the report again explicitly.
              if (JSON.stringify(next) === appliedKey) report.reload();
              else setApplied(next);
            }}
          >
            <Field label="From" htmlFor="qa-dis-since">
              <input id="qa-dis-since" type="date" className={fieldClass} value={since} max={until} onChange={(e) => setSince(e.target.value)} />
            </Field>
            <Field label="To (included)" htmlFor="qa-dis-until">
              <input id="qa-dis-until" type="date" className={fieldClass} value={until} min={since} onChange={(e) => setUntil(e.target.value)} />
            </Field>
            <Field label="Skill" htmlFor="qa-dis-skill">
              <select id="qa-dis-skill" className={fieldClass} value={skill} onChange={(e) => setSkill(e.target.value)}>
                <option value="">All skills</option>
                {QA_SKILLS.map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
              </select>
            </Field>
            <div className="flex items-end pb-1.5">
              <label className="flex items-center gap-2 text-sm">
                <input type="checkbox" checked={includeQa} onChange={(e) => setIncludeQa(e.target.checked)} />
                Include QA lab cases
              </label>
            </div>
            <div className="flex items-end">
              <Button type="submit" disabled={report.loading || !since || !until}>
                Run report
              </Button>
            </div>
          </form>
        </CardContent>
      </Card>

      {report.error ? <Notice tone="error">{report.error}</Notice> : null}
      {report.loading && !r ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
      {r ? (
        <>
          <div className="grid gap-2 sm:grid-cols-4">
            <Stat label="Reviews read" value={r.runsAnalysed} hint={`${formatTime(r.from)} to ${formatTime(r.to)}`} />
            <Stat label="Findings read" value={r.findingsRead} hint={r.truncated ? 'Bound reached: older findings left out' : 'All of them'} />
            <Stat label="Severity disagreements reported by the engine" value={r.severityDisagreementsReported} hint="Same issue, rated differently" />
            <Stat label="Duplicates merged" value={r.duplicatesMerged} hint="One issue seen by several reviewers" />
          </div>

          <Card>
            <CardHeader>
              <CardTitle>Rated differently</CardTitle>
              <CardDescription>The same place and category, with different severities from different reviewers, most frequent first.</CardDescription>
            </CardHeader>
            <CardContent>
              <ConflictTable rows={r.severityConflicts} empty="No recurring severity conflict in this period." />
            </CardContent>
          </Card>

          <Card>
            <CardHeader>
              <CardTitle>Flagged for different reasons</CardTitle>
              <CardDescription>The same place flagged by different reviewers under different categories.</CardDescription>
            </CardHeader>
            <CardContent>
              <ConflictTable rows={r.categoryConflicts} empty="No recurring category conflict in this period." />
            </CardContent>
          </Card>

          <Card>
            <CardHeader>
              <CardTitle>Rules people keep dismissing</CardTitle>
              <CardDescription>A rule that reviewers raise and people keep dismissing may be ambiguous, outdated or wrong: a candidate for an owner clarification.</CardDescription>
            </CardHeader>
            <CardContent className="overflow-x-auto">
              {r.dismissedRules.length === 0 ? (
                <p className="text-sm text-admin-fg-muted">No rule was dismissed often enough to list.</p>
              ) : (
                <table className={tableClass}>
                  <thead>
                    <tr>
                      <th className={thClass}>Rule</th>
                      <th className={thClass}>Raised</th>
                      <th className={thClass}>Dismissed</th>
                      <th className={thClass}>Dismissed share</th>
                      <th className={thClass}>Resolved</th>
                      <th className={thClass}>Open</th>
                      <th className={thClass}>Overridden</th>
                      <th className={thClass}>Categories</th>
                    </tr>
                  </thead>
                  <tbody>
                    {r.dismissedRules.map((x) => (
                      <tr key={x.ruleId}>
                        <td className={tdClass}>{x.ruleId}</td>
                        <td className={tdClass}>{x.raised}</td>
                        <td className={tdClass}>{x.dismissed}</td>
                        <td className={tdClass}>{pct(x.dismissedShare)}</td>
                        <td className={tdClass}>{x.resolved}</td>
                        <td className={tdClass}>{x.open}</td>
                        <td className={tdClass}>{x.overridden}</td>
                        <td className={tdClass}>{x.categories.map((c) => c.replace(/_/g, ' ')).join(', ')}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </CardContent>
          </Card>

          <Card>
            <CardHeader>
              <CardTitle>By category</CardTitle>
              <CardDescription>How often each category was raised, set aside, or backed by a quotation the software could not find.</CardDescription>
            </CardHeader>
            <CardContent className="overflow-x-auto">
              {r.categories.length === 0 ? (
                <p className="text-sm text-admin-fg-muted">No finding in this period.</p>
              ) : (
                <table className={tableClass}>
                  <thead>
                    <tr>
                      <th className={thClass}>Category</th>
                      <th className={thClass}>Raised</th>
                      <th className={thClass}>Dismissed</th>
                      <th className={thClass}>Dismissed share</th>
                      <th className={thClass}>Quote not found</th>
                      <th className={thClass}>Still open</th>
                    </tr>
                  </thead>
                  <tbody>
                    {r.categories.map((c) => (
                      <tr key={c.category}>
                        <td className={tdClass}>{c.category.replace(/_/g, ' ')}</td>
                        <td className={tdClass}>{c.raised}</td>
                        <td className={tdClass}>{c.dismissed}</td>
                        <td className={tdClass}>{pct(c.dismissedShare)}</td>
                        <td className={tdClass}>{c.quoteUnverified}</td>
                        <td className={tdClass}>{c.open}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </CardContent>
          </Card>

          {r.roleFailures.length > 0 ? (
            <Card>
              <CardHeader>
                <CardTitle>Reviewers that did not complete</CardTitle>
                <CardDescription>A role that fails often makes reviews degraded, and a degraded review can never be a PASS.</CardDescription>
              </CardHeader>
              <CardContent className="overflow-x-auto">
                <table className={tableClass}>
                  <thead>
                    <tr>
                      <th className={thClass}>Role</th>
                      <th className={thClass}>Failures</th>
                      <th className={thClass}>Most common reasons</th>
                    </tr>
                  </thead>
                  <tbody>
                    {r.roleFailures.map((f) => (
                      <tr key={f.role}>
                        <td className={tdClass}>{f.label}</td>
                        <td className={tdClass}>{f.failures}</td>
                        <td className={tdClass}>{f.topReasons.join('; ')}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </CardContent>
            </Card>
          ) : null}

          <ul className="list-disc space-y-1 pl-5 text-xs text-admin-fg-muted">
            {r.notes.map((n) => (
              <li key={n}>{n}</li>
            ))}
          </ul>
        </>
      ) : null}
    </div>
  );
}
