'use client';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { saveBlob } from '@/lib/api/aicc-library';
import { speakingApi, type SpMicSample } from '@/lib/api/aicc-speaking';
import { Notice, formatTime, tableClass, tdClass, thClass, useAccData } from './shared';

const clock = (s: number) => `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;

/** One CSV cell: a value that starts with = + - or @ is prefixed so a spreadsheet never reads it as a formula, and quotes double so commas stay inside the cell. */
function csvCell(value: string | number | null | undefined): string {
  const text = value == null ? '' : String(value);
  const safe = /^[=+\-@\t\r]/.test(text) ? `'${text}` : text;
  return /[",\r\n]/.test(safe) ? `"${safe.replace(/"/g, '""')}"` : safe;
}

/** Saves the register as a CSV built in the page from the coverage the screen already loaded (no server call). Never the transcript or audio. */
function downloadRegister(register: SpMicSample[]) {
  const table: Array<Array<string | number | null>> = [
    [
      'Card id', 'Profession', 'Attempt', 'Test id', 'Provider session id', 'Route', 'Voice', 'Duration (seconds)', 'Exchanges', 'Result',
      'Estimated cost (USD, not provider billing)', 'First reply (ms, approximate browser measure)', 'Finished', 'Why it failed',
    ],
    ...register.map((s) => [
      s.assetId, s.profession, s.attemptNumber, s.testId, s.providerSessionId, s.route, s.voice, s.durationSeconds, s.exchanges, s.passed ? 'PASS' : 'FAIL',
      s.estimatedCostUsd, s.firstReplyMs, s.finishedAt, s.blockers.join(' | '),
    ]),
  ];
  const text = table.map((row) => row.map((cell) => csvCell(cell)).join(',')).join('\r\n');
  saveBlob(new Blob(['\uFEFF' + text], { type: 'text/csv;charset=utf-8' }), `speaking-real-audio-register-${new Date().toISOString().slice(0, 10)}.csv`);
}

/** Real-audio coverage per profession (owner rule, 10 Dec 2026): every saved check on the live voice route learners get now, passed or failed, one row per
 *  check. Read only; the evidence per row is the card, exact version, route, voice, attempt, time, length, exchange count, result and estimated cost (never
 *  the transcript or audio). */
export default function SpeakingMicCoverage({ refreshKey = '' }: { refreshKey?: string }) {
  const coverage = useAccData(() => speakingApi.liveCoverage(), `mic-coverage:${refreshKey}`);
  const data = coverage.data;
  if (coverage.error) return <Notice tone="error">{coverage.error}</Notice>;
  if (!data) return <p className="text-xs text-admin-fg-muted">Loading the real-audio coverage...</p>;
  const shown = data.professions.filter((p) => p.samples.length > 0 || !p.satisfied);
  // One list for the export: by profession, then card, then attempt.
  const register = data.professions.flatMap((p) => [...p.samples].sort((a, b) => a.assetId.localeCompare(b.assetId) || a.attemptNumber - b.attemptNumber));
  const totalCost = register.reduce((sum, s) => sum + (s.estimatedCostUsd ?? 0), 0);

  return (
    <div className="space-y-2 rounded-md border border-admin-border p-3">
      <div className="flex flex-wrap items-center gap-2">
        <strong className="text-sm">Live-route audio coverage by profession</strong>
        <Badge variant={data.required ? 'muted' : 'warning'}>{data.required ? `${data.needed} different cards per profession` : 'rule switched off'}</Badge>
        <span className="text-xs text-admin-fg-muted">Current live voice route: {data.route || 'unknown'}</span>
        <Button variant="outline" size="sm" className="ml-auto" disabled={register.length === 0} onClick={() => downloadRegister(register)}>
          Download the register (CSV)
        </Button>
      </div>
      <p className="text-xs text-admin-fg-muted">
        A profession is covered when {data.needed} different cards have each passed a live-route audio check on this route. After that, a live-route audio check is optional for
        every other card of the profession. A pass made on an earlier route stays on record but is not counted until the route is checked again. A failed check is listed too,
        with why it failed, and never counts. {data.evidenceNote ?? 'These saved checks are route evidence; they are never a per-card human microphone test.'}
      </p>
      <p className="text-xs text-admin-fg-muted">
        {register.length} saved checks. Cost (est.) is an estimate: the saved length of the call times the live-voice rate in force when the check finished (checks saved before this register existed use the current rate, USD {data.costRatePerMinuteUsd} per minute,
        set in Live voice cost assumption: OpenAI). It is not provider billing. Estimated total: USD {totalCost.toFixed(2)}. Only checks that were finished and saved are listed; a call that was abandoned before it finished is not.
      </p>
      <div className="overflow-x-auto">
        <table className={tableClass}>
          <thead>
            <tr>
              <th className={thClass}>Profession</th>
              <th className={thClass}>Covered</th>
              <th className={thClass}>Card and version</th>
              <th className={thClass}>Attempt</th>
              <th className={thClass}>Route</th>
              <th className={thClass}>Voice</th>
              <th className={thClass}>Finished</th>
              <th className={thClass}>Length</th>
              <th className={thClass}>Exchanges</th>
              <th className={thClass}>Result</th>
              <th className={thClass}>Cost (est.)</th>
            </tr>
          </thead>
          <tbody>
            {shown.map((p) =>
              p.samples.length === 0 ? (
                <tr key={p.profession}>
                  <td className={tdClass}>{p.profession}</td>
                  <td className={tdClass}>
                    <Badge variant="warning">0 of {p.needed}</Badge>
                  </td>
                  <td className={tdClass} colSpan={9}>
                    <span className="text-admin-fg-muted">No saved real-audio check yet.</span>
                  </td>
                </tr>
              ) : (
                p.samples.map((s, i) => (
                  <tr key={s.testId}>
                    <td className={tdClass}>{i === 0 ? p.profession : ''}</td>
                    <td className={tdClass}>
                      {i === 0 ? <Badge variant={p.satisfied ? 'success' : 'warning'}>{p.have} of {p.needed}</Badge> : null}
                    </td>
                    <td className={tdClass}>
                      {s.cardTitle || s.assetId.slice(0, 8)} {s.versionNumber ? `v${s.versionNumber}` : ''}{' '}
                      <span className="text-xs text-admin-fg-muted">({s.versionId.slice(0, 8)}, {s.contentHash})</span>
                    </td>
                    <td className={tdClass}>#{s.attemptNumber}</td>
                    <td className={tdClass}>
                      <span className="text-xs">{s.route}</span>{' '}
                      <Badge variant={s.counts ? 'success' : 'muted'}>{s.counts ? 'counts' : !s.passed ? 'not counted' : s.onCurrentRoute ? 'same card again' : 'earlier route'}</Badge>
                    </td>
                    <td className={tdClass}>{s.voice}</td>
                    <td className={tdClass}>{formatTime(s.finishedAt)}</td>
                    <td className={tdClass}>
                      {clock(s.durationSeconds)} ({s.profile})
                      {s.firstReplyMs != null ? <span className="block text-xs text-admin-fg-muted">first reply about {(s.firstReplyMs / 1000).toFixed(1)} s (browser measure)</span> : null}
                    </td>
                    <td className={tdClass}>{s.exchanges}</td>
                    <td className={tdClass}>
                      <Badge variant={s.passed ? 'success' : 'danger'}>{s.passed ? 'PASS' : 'FAIL'}</Badge>
                      {!s.passed && s.blockers.length > 0 ? (
                        <ul className="mt-1 list-disc pl-4 text-xs text-admin-fg-muted">
                          {s.blockers.map((b, n) => (
                            <li key={n}>{b}</li>
                          ))}
                        </ul>
                      ) : !s.passed ? (
                        <span className="mt-1 block text-xs text-admin-fg-muted">Marked not passed by the tester.</span>
                      ) : null}
                    </td>
                    <td className={tdClass}>{s.estimatedCostUsd == null ? '' : `USD ${s.estimatedCostUsd.toFixed(3)}`}</td>
                  </tr>
                ))
              ),
            )}
          </tbody>
        </table>
      </div>
    </div>
  );
}
