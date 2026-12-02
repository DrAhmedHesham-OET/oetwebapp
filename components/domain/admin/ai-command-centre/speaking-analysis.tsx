'use client';

import { Badge } from '@/components/admin/ui/badge';
import type { SpAnalysis, SpDisclosure } from '@/lib/api/aicc-speaking';
import { tableClass, tdClass, thClass } from './shared';
import { IssueList } from './speaking-shared';

const DISCLOSURE_TONE: Record<SpDisclosure, 'success' | 'info' | 'warning' | 'danger'> = {
  volunteered: 'success',
  open_question: 'info',
  specific_question: 'info',
  after_reassurance: 'warning',
  never: 'danger',
};

/** The paired cards rendered from ONE scenario record, the task-to-prompt coverage report, every deterministic check and how the scenario maps onto the
 *  platform's role-play card. The interlocutor card is private to admins and tutors: the candidate card is built without any of it. */
export default function SpeakingAnalysisView({ analysis }: { analysis: SpAnalysis }) {
  if (!analysis.readable || !analysis.cards) {
    return <p role="alert" className="text-sm text-red-700 dark:text-red-300">{analysis.problem ?? 'The scenario cannot be read.'}</p>;
  }

  const { candidate, interlocutor, coverage } = analysis.cards;
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-2 text-xs">
        <Badge variant={analysis.blocking === 0 ? 'success' : 'danger'}>{analysis.blocking === 0 ? 'no blocking issues' : `${analysis.blocking} blocking issue(s)`}</Badge>
        <Badge variant={coverage.covered ? 'success' : 'danger'}>{coverage.covered ? 'every task has a prompt' : 'task coverage incomplete'}</Badge>
        <span className="text-admin-fg-muted">
          Clinical core <code>{analysis.clinicalCoreHash.slice(0, 12)}</code>
        </span>
      </div>

      <div className="grid gap-3 lg:grid-cols-2">
        <section aria-label="Candidate card" className="space-y-2 rounded-admin-lg border border-admin-border bg-admin-bg-surface p-3 text-sm">
          <h4 className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Candidate card (what the candidate sees)</h4>
          <p className="font-medium text-admin-fg-default">{candidate.title}</p>
          <p>
            <span className="text-admin-fg-muted">Setting:</span> {candidate.setting}
          </p>
          <p>
            <span className="text-admin-fg-muted">You are the:</span> {candidate.candidateRole}
          </p>
          <p>
            <span className="text-admin-fg-muted">Patient:</span> {candidate.patient || '-'}
          </p>
          <p>{candidate.background}</p>
          <ol className="list-decimal space-y-1 pl-5">
            {candidate.tasks.map((t) => (
              <li key={`${t.index}-${t.id}`}>
                {t.text} <code className="text-xs text-admin-fg-muted">{t.id}</code>
              </li>
            ))}
          </ol>
        </section>

        <section aria-label="Role-player card and internal persona" className="space-y-2 rounded-admin-lg border border-dashed border-admin-border bg-admin-bg-surface p-3 text-sm">
          <h4 className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Role-player card and internal AI persona (private: never sent to a candidate)</h4>
          <p>
            <span className="text-admin-fg-muted">Role:</span> {interlocutor.role} / <span className="text-admin-fg-muted">stance:</span> {interlocutor.persona.emotionalStance}
          </p>
          <p>{interlocutor.background}</p>
          <p>
            <span className="text-admin-fg-muted">Opening line:</span> &quot;{interlocutor.persona.openingLine}&quot;
          </p>
          <ol className="list-decimal space-y-1 pl-5">
            {interlocutor.prompts.map((p) => (
              <li key={`${p.index}-${p.id}`}>
                {p.text} <code className="text-xs text-admin-fg-muted">{p.id} covers {p.coversTaskIds.join(', ') || 'nothing'}</code>
              </li>
            ))}
          </ol>
          <div>
            <p className="text-xs font-medium text-admin-fg-muted">Hidden facts and disclosure rules</p>
            <ul className="space-y-1">
              {interlocutor.hiddenFacts.map((f) => (
                <li key={`${f.index}-${f.id}`}>
                  <Badge variant={DISCLOSURE_TONE[f.disclosure as SpDisclosure] ?? 'muted'}>{f.disclosure.replace(/_/g, ' ') || 'no rule'}</Badge> {f.text}
                  {f.trigger ? <span className="block text-xs text-admin-fg-muted">trigger: {f.trigger}</span> : null}
                </li>
              ))}
              {interlocutor.hiddenFacts.length === 0 ? <li className="text-admin-fg-muted">None.</li> : null}
            </ul>
          </div>
          <p className="text-xs text-admin-fg-muted">Exam Mode: {interlocutor.examNoCoaching ? 'no coaching, no hidden hints' : 'coaching is NOT forbidden: fix this'}</p>
        </section>
      </div>

      <section aria-label="Coverage" className="space-y-1">
        <h4 className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Candidate task to interlocutor prompt coverage</h4>
        <div className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Task</th>
                <th className={thClass}>Covered by prompt(s)</th>
              </tr>
            </thead>
            <tbody>
              {coverage.rows.map((r) => (
                <tr key={r.taskId}>
                  <td className={tdClass}>
                    {r.taskText} <code className="text-xs text-admin-fg-muted">{r.taskId}</code>
                  </td>
                  <td className={tdClass}>{r.promptIds.length > 0 ? r.promptIds.join(', ') : <Badge variant="danger">not covered</Badge>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        {coverage.unknownTaskReferences.length > 0 ? <p className="text-xs text-red-700 dark:text-red-300">Unknown task references: {coverage.unknownTaskReferences.join('; ')}</p> : null}
      </section>

      <section aria-label="Checks" className="space-y-1">
        <h4 className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Deterministic checks</h4>
        <IssueList issues={analysis.issues} />
      </section>

      {analysis.platform ? (
        <section aria-label="Platform card" className="space-y-1 text-sm">
          <h4 className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">As the platform&apos;s role-play card</h4>
          <p className="text-xs text-admin-fg-muted">
            Profession {analysis.platform.professionSlug ?? 'unknown'} / category {analysis.platform.primaryCategory ?? 'chosen by the platform classifier'}. Hidden information goes only into the
            interlocutor script.
          </p>
          {analysis.platform.warnings.length > 0 ? (
            <ul className="list-disc pl-5 text-xs text-red-700 dark:text-red-300">
              {analysis.platform.warnings.map((w, k) => (
                <li key={k}>{w}</li>
              ))}
            </ul>
          ) : (
            <p className="text-xs text-green-800 dark:text-green-300">The scenario fits the platform card fields.</p>
          )}
          <details className="text-xs">
            <summary className="cursor-pointer text-admin-fg-muted">Hidden information written into the interlocutor script</summary>
            <pre className="mt-1 whitespace-pre-wrap rounded-admin-lg border border-admin-border p-2">{analysis.platform.hiddenInformation || '(none)'}</pre>
          </details>
        </section>
      ) : null}
    </div>
  );
}
