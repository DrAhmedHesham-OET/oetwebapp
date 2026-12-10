'use client';

import { Badge } from '@/components/admin/ui/badge';
import { speakingApi } from '@/lib/api/aicc-speaking';
import { Notice, formatTime, tableClass, tdClass, thClass, useAccData } from './shared';

const clock = (s: number) => `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;

/** Real-audio coverage per profession (owner rule, 10 Dec 2026): the saved passes on the live voice route learners get now, one row per card. Read only; the
 *  evidence per sample is the card, exact version, route, voice, time, length and exchange count (never the transcript). */
export default function SpeakingMicCoverage({ refreshKey = '' }: { refreshKey?: string }) {
  const coverage = useAccData(() => speakingApi.liveCoverage(), `mic-coverage:${refreshKey}`);
  const data = coverage.data;
  if (coverage.error) return <Notice tone="error">{coverage.error}</Notice>;
  if (!data) return <p className="text-xs text-admin-fg-muted">Loading the real-audio coverage...</p>;
  const shown = data.professions.filter((p) => p.samples.length > 0 || !p.satisfied);

  return (
    <div className="space-y-2 rounded-md border border-admin-border p-3">
      <div className="flex flex-wrap items-center gap-2">
        <strong className="text-sm">Real-audio coverage by profession</strong>
        <Badge variant={data.required ? 'muted' : 'warning'}>{data.required ? `${data.needed} different cards per profession` : 'rule switched off'}</Badge>
        <span className="text-xs text-admin-fg-muted">Current live voice route: {data.route || 'unknown'}</span>
      </div>
      <p className="text-xs text-admin-fg-muted">
        A profession is covered when {data.needed} different cards have each passed a real-audio check on this route. After that, a real-audio check is optional for every other card of the profession. A pass made on an
        earlier route stays on record but is not counted until the route is checked again.
      </p>
      <div className="overflow-x-auto">
        <table className={tableClass}>
          <thead>
            <tr>
              <th className={thClass}>Profession</th>
              <th className={thClass}>Covered</th>
              <th className={thClass}>Card and version</th>
              <th className={thClass}>Route</th>
              <th className={thClass}>Voice</th>
              <th className={thClass}>Finished</th>
              <th className={thClass}>Length</th>
              <th className={thClass}>Exchanges</th>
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
                  <td className={tdClass} colSpan={6}>
                    <span className="text-admin-fg-muted">No saved real-audio pass yet.</span>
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
                    <td className={tdClass}>
                      <span className="text-xs">{s.route}</span>{' '}
                      <Badge variant={s.counts ? 'success' : 'muted'}>{s.counts ? 'counts' : s.onCurrentRoute ? 'same card again' : 'earlier route'}</Badge>
                    </td>
                    <td className={tdClass}>{s.voice}</td>
                    <td className={tdClass}>{formatTime(s.finishedAt)}</td>
                    <td className={tdClass}>{clock(s.durationSeconds)} ({s.profile})</td>
                    <td className={tdClass}>{s.exchanges}</td>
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
