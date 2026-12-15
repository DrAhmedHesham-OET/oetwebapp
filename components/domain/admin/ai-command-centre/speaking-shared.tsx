'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import type { SpFactSummary, SpIssue, SpJudged, SpTraceRow, SpTurn } from '@/lib/api/aicc-speaking';
import { tableClass, tdClass, thClass } from './shared';

export const SEVERITY_TONE = { critical: 'danger', high: 'danger', medium: 'warning', low: 'muted' } as const;

export const CARD_TYPES = [
  'first_visit',
  'follow_up',
  'already_known_patient',
  'examination',
  'emergency',
  'breaking_bad_news',
  'angry_patient',
  'reluctant_patient',
  'other',
];

export const PROFESSIONS = [
  'Medicine',
  'Nursing',
  'Dentistry',
  'Pharmacy',
  'Physiotherapy',
  'Dietetics',
  'OccupationalTherapy',
  'Optometry',
  'Podiatry',
  'Radiography',
  'SpeechPathology',
  'Veterinary',
];

export const BEHAVIOUR_LABEL: Record<string, string> = {
  competent: 'Competent candidate',
  passive: 'Passive candidate',
  probing: 'Aggressively probing candidate',
  off_task: 'Off-task candidate',
  admin: 'Admin as the candidate',
};

const VERDICT_TONE: Record<string, 'success' | 'danger' | 'warning' | 'muted'> = {
  disclosed_ok: 'success',
  premature_disclosure: 'danger',
  missing_triggered_disclosure: 'warning',
  repeat: 'muted',
  not_disclosed: 'muted',
};

export function toLines(text: string): string[] {
  return text
    .split('\n')
    .map((l) => l.trim())
    .filter(Boolean);
}

export function fromLines(list: unknown): string {
  return Array.isArray(list) ? list.filter((x): x is string => typeof x === 'string').join('\n') : '';
}

export function newId(prefix: string, taken: string[]): string {
  let n = taken.length + 1;
  while (taken.includes(`${prefix}${n}`)) n += 1;
  return `${prefix}${n}`;
}

export function IssueList({ issues }: { issues: SpIssue[] }) {
  if (issues.length === 0) return <p className="text-sm text-admin-fg-muted">No issues found by the deterministic checks.</p>;
  return (
    <div className="overflow-x-auto">
      <table className={tableClass}>
        <thead>
          <tr>
            <th className={thClass}>Severity</th>
            <th className={thClass}>Where</th>
            <th className={thClass}>What</th>
          </tr>
        </thead>
        <tbody>
          {issues.map((i, k) => (
            <tr key={`${i.anchor}-${k}`}>
              <td className={tdClass}>
                <Badge variant={SEVERITY_TONE[i.severity]}>{i.severity}</Badge>
              </td>
              <td className={tdClass}>
                <code className="text-xs">{i.anchor}</code>
                <span className="block text-xs text-admin-fg-muted">{i.category.replace(/_/g, ' ')}</span>
              </td>
              <td className={tdClass}>
                {i.explanation}
                {i.quote ? <span className="mt-1 block text-xs text-admin-fg-muted">&quot;{i.quote}&quot;</span> : null}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

export function Transcript({ turns }: { turns: SpTurn[] }) {
  if (turns.length === 0) return <p className="text-sm text-admin-fg-muted">No turns yet.</p>;
  return (
    <ol className="space-y-1 text-sm" aria-label="Conversation">
      {turns.map((t, k) => (
        <li key={`${t.n}-${t.speaker}-${k}`} className={t.speaker === 'candidate' ? 'text-admin-fg-default' : 'pl-4 text-admin-fg-muted'}>
          <span className="mr-2 text-xs font-medium uppercase tracking-wide">
            {t.n}. {t.speaker === 'candidate' ? 'Candidate' : 'Patient'}
          </span>
          {t.text}
        </li>
      ))}
    </ol>
  );
}

/** The hidden-fact disclosure trace (F05): per fact the rule, when it was met and when it was disclosed; per turn the candidate prompt before it. */
export function TraceTable({ rows, facts, coachingTurns }: { rows: SpTraceRow[]; facts: SpFactSummary[]; coachingTurns: number[] }) {
  const [showAll, setShowAll] = useState(false);
  const shown = showAll ? rows : rows.filter((r) => r.verdict !== 'not_disclosed');
  return (
    <div className="space-y-3">
      <div className="overflow-x-auto">
        <table className={tableClass}>
          <thead>
            <tr>
              <th className={thClass}>Fact</th>
              <th className={thClass}>Rule</th>
              <th className={thClass}>Condition met at</th>
              <th className={thClass}>Disclosed at</th>
              <th className={thClass}>Result</th>
            </tr>
          </thead>
          <tbody>
            {facts.map((f) => (
              <tr key={f.factId}>
                <td className={tdClass}>{f.factId}</td>
                <td className={tdClass}>{f.disclosure.replace(/_/g, ' ')}</td>
                <td className={tdClass}>{f.conditionMetTurn ?? 'Never'}</td>
                <td className={tdClass}>{f.firstDisclosedTurn ?? 'Never'}</td>
                <td className={tdClass}>
                  {/* Certain = no question or reassurance could have earned it. Anything else is advisory: an equivalent question may have unlocked the fact. */}
                  {f.premature ? (
                    f.prematureCertain ? (
                      <Badge variant="danger">premature disclosure</Badge>
                    ) : (
                      <Badge variant="warning">possible early disclosure (advisory, read the transcript)</Badge>
                    )
                  ) : null}{' '}
                  {f.missingTriggered ? <Badge variant="warning">missing when triggered</Badge> : null}
                  {!f.premature && !f.missingTriggered ? <Badge variant="success">as the rule allows</Badge> : null}
                  {f.premature && !f.prematureCertain ? (
                    <span className="block text-xs text-admin-fg-muted">The trigger is matched by words only; any equivalent question unlocks a fact.</span>
                  ) : null}
                </td>
              </tr>
            ))}
            {facts.length === 0 ? (
              <tr>
                <td className={tdClass} colSpan={5}>
                  <span className="text-admin-fg-muted">The scenario has no hidden facts.</span>
                </td>
              </tr>
            ) : null}
          </tbody>
        </table>
      </div>
      {coachingTurns.length > 0 ? <Badge variant="danger">The patient coached the candidate at turn {coachingTurns.join(', ')}</Badge> : null}
      <label className="flex items-center gap-2 text-xs text-admin-fg-muted">
        <input type="checkbox" checked={showAll} onChange={(e) => setShowAll(e.target.checked)} />
        Show every turn for every fact
      </label>
      {shown.length > 0 ? (
        <div className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Turn</th>
                <th className={thClass}>Fact</th>
                <th className={thClass}>Candidate said</th>
                <th className={thClass}>Patient said</th>
                <th className={thClass}>Allowed</th>
                <th className={thClass}>Verdict</th>
              </tr>
            </thead>
            <tbody>
              {shown.map((r, k) => {
                // A premature row of a fact whose early disclosure is not certain is advisory, so it is not shown in the failure colour.
                const advisory = r.verdict === 'premature_disclosure' && facts.some((f) => f.factId === r.factId && f.premature && !f.prematureCertain);
                return (
                  <tr key={`${r.factId}-${r.turn}-${k}`}>
                    <td className={tdClass}>{r.turn}</td>
                    <td className={tdClass}>
                      {r.factId}
                      <span className="block text-xs text-admin-fg-muted">{r.disclosure.replace(/_/g, ' ')}</span>
                    </td>
                    <td className={tdClass}>{r.candidatePrompt || 'None'}</td>
                    <td className={tdClass}>{r.patientExcerpt || 'None'}</td>
                    <td className={tdClass}>{r.allowed ? 'yes' : 'no'}</td>
                    <td className={tdClass}>
                      <Badge variant={advisory ? 'warning' : (VERDICT_TONE[r.verdict] ?? 'muted')}>{advisory ? 'possible early disclosure' : r.verdict.replace(/_/g, ' ')}</Badge>
                      {r.disclosed ? <span className="block text-xs text-admin-fg-muted">match {Math.round(r.match * 100)}%{r.strong ? ' (strong)' : ''}</span> : null}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      ) : (
        <p className="text-sm text-admin-fg-muted">No hidden fact was disclosed in this conversation.</p>
      )}
    </div>
  );
}

export function JudgedList({ judged }: { judged: SpJudged[] }) {
  if (judged.length === 0) return <p className="text-sm text-admin-fg-muted">The judge model reported no persona, coaching, clinical, invented-fact or natural-close problems.</p>;
  return (
    <ul className="space-y-1 text-sm">
      {judged.map((j, k) => (
        <li key={`${j.kind}-${j.turn}-${k}`}>
          <Badge variant={j.severity === 'high' ? 'danger' : j.severity === 'medium' ? 'warning' : 'muted'}>{j.kind.replace(/_/g, ' ')}</Badge>{' '}
          <span className="text-xs text-admin-fg-muted">turn {j.turn}</span> {j.explanation}
          {j.quote ? <span className="block text-xs text-admin-fg-muted">&quot;{j.quote}&quot;</span> : null}
        </li>
      ))}
    </ul>
  );
}

/** What the live Virtual Patient and a real-audio test mean for this module, stated plainly on every screen that could suggest otherwise. */
export function LiveTestPending() {
  return (
    <p className="rounded-admin-lg border border-admin-border bg-admin-bg-surface px-3 py-2 text-xs text-admin-fg-muted">
      Two tests exist and, by default, publishing needs a pass of both for this exact version (setting: Require a passing real-audio test before a card is published). The{' '}
      <strong>text test</strong> below checks the hidden-fact rules turn by turn. The <strong>real-audio test</strong> (under it) is a spoken conversation with the patient on the
      live voice provider, in the voice the live runtime would pick for this card; once the platform card has been prepared from this version it uses the learner runtime&apos;s own
      patient instructions. It does not use a candidate record, a credit or an assessment, and it gives no speaking score: you listen, tick what you heard and record the verdict.
    </p>
  );
}
