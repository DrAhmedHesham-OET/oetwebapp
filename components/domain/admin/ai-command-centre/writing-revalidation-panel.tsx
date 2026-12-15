'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccWritingApi, type WrReadiness, type WrRevalidationReport } from '@/lib/api/aicc-writing';
import { Notice, errorText, fieldClass, formatTime, tableClass, tdClass, thClass } from './shared';

interface Props {
  readiness: WrReadiness | null;
}

const FLAG_TONE: Record<string, 'success' | 'warning' | 'danger' | 'muted'> = { ok: 'success', below_band: 'warning', above_band: 'warning', no_text: 'danger' };
const PAGE = 50;

/** The read-only revalidation report of the existing approved Model Answers (owner decision, 13 Nov 2026): each is re-counted by the platform word-count
 *  counter of the Model Answer publish gate (letter body only; W-08, 5 Dec 2026) and flagged outside 180 to 200 words. It reads the existing tables
 *  and writes nothing: no stored count, flag, status or sign-off changes, and no answer is invalidated. It runs only when you press the button. */
export default function WritingRevalidationPanel({ readiness }: Props) {
  const [scope, setScope] = useState<'approved' | 'all'>('approved');
  const [profession, setProfession] = useState('');
  const [flag, setFlag] = useState('');
  const [report, setReport] = useState<WrRevalidationReport | null>(null);
  const [skip, setSkip] = useState(0);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);

  async function run(nextSkip: number) {
    setBusy(true);
    setMessage(null);
    try {
      const r = await aiccWritingApi.revalidate({ scope, profession: profession || undefined, flag: flag || undefined, skip: nextSkip, take: PAGE });
      setReport(r);
      setSkip(nextSkip);
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Existing Model Answers: word-count revalidation</CardTitle>
        <CardDescription>
          A report only. It re-counts every existing answer by the platform convention and lists those outside the band; it never changes, re-validates or invalidates an answer.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        <div className="flex flex-wrap items-center gap-2">
          <select aria-label="Scope" className={`${fieldClass} w-auto`} value={scope} onChange={(e) => setScope(e.target.value as 'approved' | 'all')}>
            <option value="approved">Approved, candidate-visible answers</option>
            <option value="all">Every answer, including held ones</option>
          </select>
          <select aria-label="Profession" className={`${fieldClass} w-auto`} value={profession} onChange={(e) => setProfession(e.target.value)}>
            <option value="">All professions</option>
            {(readiness?.professions ?? []).map((p) => (
              <option key={p} value={p}>
                {p}
              </option>
            ))}
          </select>
          <select aria-label="Flag" className={`${fieldClass} w-auto`} value={flag} onChange={(e) => setFlag(e.target.value)}>
            <option value="">Every result</option>
            <option value="ok">Inside the band</option>
            <option value="below_band">Below the band</option>
            <option value="above_band">Above the band</option>
            <option value="no_text">No text</option>
          </select>
          <Button size="sm" loading={busy} onClick={() => void run(0)}>
            Run the report
          </Button>
        </div>
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

        {report ? (
          <>
            <div className="flex flex-wrap gap-2">
              <Badge variant="muted">{report.total} answers</Badge>
              <Badge variant="success">{report.withinBand} inside {report.min} to {report.max}</Badge>
              <Badge variant={report.belowBand > 0 ? 'warning' : 'muted'}>{report.belowBand} below</Badge>
              <Badge variant={report.aboveBand > 0 ? 'warning' : 'muted'}>{report.aboveBand} above</Badge>
              <Badge variant={report.noText > 0 ? 'danger' : 'muted'}>{report.noText} without text</Badge>
              <Badge variant="info">{report.differentFromStored} differ from the stored count</Badge>
            </div>
            <p className="text-xs text-admin-fg-muted">
              {report.convention} Report run {formatTime(report.ranAt)}. {report.note}
            </p>
            {report.truncated ? <Notice tone="info">The report stopped at its safety limit (a setting); narrow it by profession to see the rest.</Notice> : null}
            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Task</th>
                    <th className={thClass}>Profession / type</th>
                    <th className={thClass}>Status</th>
                    <th className={thClass}>Stored</th>
                    <th className={thClass}>Canonical count</th>
                    <th className={thClass}>Whitespace count</th>
                    <th className={thClass}>Result</th>
                  </tr>
                </thead>
                <tbody>
                  {report.rows.map((r) => (
                    <tr key={r.modelAnswerId}>
                      <td className={tdClass}>{r.title}</td>
                      <td className={tdClass}>
                        {r.profession} / {r.letterType}
                      </td>
                      <td className={tdClass}>
                        {r.status}
                        {r.candidateVisible ? ' (visible)' : ''}
                      </td>
                      <td className={tdClass}>{r.storedBodyWordCount ?? 'Not recorded'}</td>
                      <td className={tdClass}>{r.conventionBodyWords}</td>
                      <td className={tdClass}>{r.legacyBodyWords}</td>
                      <td className={tdClass}>
                        <Badge variant={FLAG_TONE[r.flag] ?? 'default'} size="sm">
                          {r.flag.replace(/_/g, ' ')}
                        </Badge>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
              {report.rows.length === 0 ? <p className="py-3 text-admin-fg-muted">No answers match.</p> : null}
            </div>
            <div className="flex items-center gap-2">
              <Button size="sm" variant="outline" disabled={busy || skip === 0} onClick={() => void run(Math.max(0, skip - PAGE))}>
                Previous
              </Button>
              <span className="text-xs text-admin-fg-muted">
                {report.total === 0 ? 0 : skip + 1} to {Math.min(skip + PAGE, report.total)} of {report.total}
              </span>
              <Button size="sm" variant="outline" disabled={busy || skip + PAGE >= report.total} onClick={() => void run(skip + PAGE)}>
                Next
              </Button>
            </div>
          </>
        ) : null}
      </CardContent>
    </Card>
  );
}
