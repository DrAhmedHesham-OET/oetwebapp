'use client';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import type { WrAssessFormat, WrAssessResult, WrAssessView, WrLetterOnlyCriterion, WrLetterOnlyResult } from '@/lib/api/aicc-writing';
import { Notice, tableClass, tdClass, thClass } from './shared';
import { percent } from './writing-assess-detect';

const SEVERITY_TONE = (s: string) => (['critical', 'major', 'high'].includes(s) ? 'danger' : ['moderate', 'medium'].includes(s) ? 'warning' : 'muted') as 'danger' | 'warning' | 'muted';

const CRITERION_STATUS: Record<WrLetterOnlyCriterion['status'], { label: string; variant: 'success' | 'warning' | 'muted' }> = {
  assessed: { label: 'Assessed', variant: 'success' },
  provisional: { label: 'Provisional', variant: 'warning' },
  unavailable: { label: 'Not assessed', variant: 'muted' },
};

interface Props {
  view: WrAssessView;
  busy: string | null;
  canEdit: boolean;
  onDownload: (format: WrAssessFormat) => void;
  onDelete: () => void;
}

function Words({ words }: { words: { totalWords: number; bodyWords: number; guideMin: number; guideMax: number; bodyWithinGuide: boolean; convention: string } }) {
  return (
    <p>
      <span className="font-medium">Words:</span> {words.totalWords} in total, {words.bodyWords} in the body (guide {words.guideMin} to {words.guideMax}: {words.bodyWithinGuide ? 'within' : 'outside'}).{' '}
      <span className="text-admin-fg-muted">{words.convention}</span>
    </p>
  );
}

/** The letter as the OCR read it beside the letter as it was assessed, when the letter came from photos. */
function SourceBlock({ view }: { view: WrAssessView }) {
  const source = view.input.source;
  if (!source) return null;
  return (
    <details className="rounded-admin-lg border border-admin-border p-3">
      <summary className="cursor-pointer font-medium">Letter text as read from the photos (OCR)</summary>
      <p className="mt-2 text-xs text-admin-fg-muted">
        Read from {source.files.length > 0 ? source.files.join(', ') : 'the uploaded pages'} ({source.pages} page{source.pages === 1 ? '' : 's'}).{' '}
        {source.ocrEdited ? 'The text was corrected before it was assessed.' : 'The text was assessed exactly as it was read.'}
      </p>
      <div className="mt-2 grid gap-3 md:grid-cols-2">
        <div>
          <p className="mb-1 text-xs font-medium">Text as read (OCR)</p>
          <pre className="max-h-72 overflow-auto whitespace-pre-wrap rounded-admin-lg border border-admin-border p-2 text-xs">{source.ocrText ?? '(not kept)'}</pre>
        </div>
        <div>
          <p className="mb-1 text-xs font-medium">Text as assessed</p>
          <pre className="max-h-72 overflow-auto whitespace-pre-wrap rounded-admin-lg border border-admin-border p-2 text-xs">{view.input.letterText}</pre>
        </div>
      </div>
    </details>
  );
}

function FullResult({ r, view }: { r: WrAssessResult; view: WrAssessView }) {
  return (
    <>
      <div className="flex flex-wrap items-center gap-3">
        <span className="text-3xl font-semibold">{r.estimatedScaledScore}</span>
        <span className="text-admin-fg-muted">/ 500 Writing Assessment Score</span>
        <Badge variant={r.meetsPassAnchor ? 'success' : 'warning'}>grade {r.gradeLetter}</Badge>
        <span className="text-admin-fg-muted">
          raw {r.rawTotal} / {r.rawMax}
        </span>
        <Badge variant={r.reviewStatus === 'reviewed' ? 'success' : 'warning'}>review: {r.reviewStatus.replace('_', ' ')}</Badge>
      </div>
      <p className="text-admin-fg-muted">{r.reviewNote}</p>

      <div className="overflow-x-auto">
        <table className={tableClass}>
          <thead>
            <tr>
              <th className={thClass}>Criterion</th>
              <th className={thClass}>Score</th>
              <th className={thClass}>What to know</th>
            </tr>
          </thead>
          <tbody>
            {r.criteria.map((c) => (
              <tr key={c.code}>
                <td className={tdClass}>{c.label}</td>
                <td className={tdClass}>
                  {c.score} / {c.maxScore}
                </td>
                <td className={tdClass}>
                  {c.score >= c.maxScore ? c.strength : c.limitation}
                  {c.score < c.maxScore && c.improvement ? <span className="block text-admin-fg-muted">To improve: {c.improvement}</span> : null}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {r.priorities.length > 0 ? (
        <div>
          <p className="mb-1 font-medium">Areas for improvement</p>
          <ul className="list-disc space-y-1 pl-5">
            {r.priorities.map((p, i) => (
              <li key={`${p}-${i}`}>{p}</li>
            ))}
          </ul>
        </div>
      ) : null}

      <div>
        <p className="mb-1 font-medium">Mistakes and suggested corrections ({r.findings.filter((f) => !f.isGroupedDuplicate).length})</p>
        <div className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Written</th>
                <th className={thClass}>Suggested</th>
                <th className={thClass}>Why</th>
              </tr>
            </thead>
            <tbody>
              {r.findings
                .filter((f) => !f.isGroupedDuplicate)
                .map((f, i) => (
                  <tr key={`${f.ruleSource}-${i}`}>
                    <td className={tdClass}>
                      <Badge variant={SEVERITY_TONE(f.severity)} size="sm">
                        {f.severity}
                      </Badge>{' '}
                      {f.quote ?? '-'}
                      <span className="block text-xs text-admin-fg-muted">
                        {f.category} - {f.criterion.replace(/_/g, ' ')}
                      </span>
                    </td>
                    <td className={tdClass}>{f.correction ?? '-'}</td>
                    <td className={tdClass}>{f.message}</td>
                  </tr>
                ))}
            </tbody>
          </table>
        </div>
      </div>

      <div>
        <p className="mb-1 font-medium">Case-note coverage (the evidence the assessment was made against)</p>
        <ul className="space-y-1">
          {r.facts.map((f, i) => (
            <li key={`${f.sourceReference}-${i}`}>
              <Badge variant={f.candidateStatus === 'missing' ? 'warning' : 'muted'} size="sm">
                {f.candidateStatus}
              </Badge>{' '}
              {f.factText} <span className="text-admin-fg-muted">({f.sourceReference})</span>
            </li>
          ))}
        </ul>
      </div>

      <Words words={r.words} />
      <SourceBlock view={view} />
      <div className="rounded-admin-lg border border-admin-border p-3 text-xs text-admin-fg-muted">
        <p>Grading model: {r.versions.gradingModel}</p>
        <p>
          Secondary review: {r.reviewStatus}
          {r.versions.reviewModel ? ` (${r.versions.reviewProvider} / ${r.versions.reviewModel}, reviewer ${r.versions.reviewerVersion})` : ''}
        </p>
        <p>
          Rulebook {r.versions.rulebookVersion} ({r.versions.rulebookRulesApplied} rules applied) - rule pack {r.versions.rulePackVersion}
          {r.versions.canonVersion ? ` - canon ${r.versions.canonVersion}` : ''}
        </p>
        {r.notes.map((n, i) => (
          <p key={`${n}-${i}`}>{n}</p>
        ))}
      </div>
    </>
  );
}

function LetterOnlyView({ lo, view }: { lo: WrLetterOnlyResult; view: WrAssessView }) {
  const subtotal = lo.assessedSubtotal;
  return (
    <>
      <div className="space-y-2">
        <Notice tone="info">{lo.scoreStatement}</Notice>
        <div className="flex flex-wrap items-center gap-2">
          <Badge variant="info">letter only</Badge>
          {lo.detection ? (
            <span className="text-admin-fg-muted">
              Letter type: <strong className="text-admin-fg-default">{lo.detection.label}</strong> ({lo.detection.level} confidence, {percent(lo.detection.confidence)})
            </span>
          ) : null}
        </div>
        {lo.identifiedPurpose ? (
          <p>
            <span className="font-medium">Purpose the letter appears to serve:</span> {lo.identifiedPurpose}
          </p>
        ) : null}
        {subtotal ? (
          <p className="text-admin-fg-muted">
            Criteria that could be judged: {subtotal.score} of {subtotal.max} across {subtotal.criteria} criteri{subtotal.criteria === 1 ? 'on' : 'a'} - not an overall score.
          </p>
        ) : null}
      </div>

      <div className="overflow-x-auto">
        <table className={tableClass}>
          <thead>
            <tr>
              <th className={thClass}>Criterion</th>
              <th className={thClass}>Status</th>
              <th className={thClass}>Level</th>
              <th className={thClass}>What to know</th>
            </tr>
          </thead>
          <tbody>
            {lo.criteria.map((c) => {
              const status = CRITERION_STATUS[c.status];
              return (
                <tr key={c.code}>
                  <td className={tdClass}>{c.label}</td>
                  <td className={tdClass}>
                    <Badge variant={status.variant} size="sm">
                      {status.label}
                    </Badge>
                  </td>
                  <td className={tdClass}>
                    {c.score !== null ? `${c.score} / ${c.maxScore}` : c.level ? <span className="capitalize">{c.level}</span> : 'Not judged'}
                    {c.level && c.score === null ? <span className="block text-xs text-admin-fg-muted">quality level, not an OET score</span> : null}
                  </td>
                  <td className={tdClass}>
                    {c.note ? <span className="block text-admin-fg-muted">{c.note}</span> : null}
                    {c.strength ? <span className="block">Strength: {c.strength}</span> : null}
                    {c.limitation ? <span className="block">Limitation: {c.limitation}</span> : null}
                    {c.improvement ? <span className="block text-admin-fg-muted">To improve: {c.improvement}</span> : null}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>

      <div>
        <p className="mb-1 font-medium">Mistakes and suggested corrections ({lo.findings.length})</p>
        {lo.findings.length === 0 ? (
          <p className="text-admin-fg-muted">No mistakes were identified.</p>
        ) : (
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Written</th>
                  <th className={thClass}>Suggested</th>
                  <th className={thClass}>Why</th>
                </tr>
              </thead>
              <tbody>
                {lo.findings.map((f, i) => (
                  <tr key={`${f.category}-${i}`}>
                    <td className={tdClass}>
                      <Badge variant={SEVERITY_TONE(f.severity)} size="sm">
                        {f.severity}
                      </Badge>{' '}
                      {f.quote ?? '-'}
                      <span className="block text-xs text-admin-fg-muted">{f.category}</span>
                    </td>
                    <td className={tdClass}>{f.correction ?? '-'}</td>
                    <td className={tdClass}>{f.why}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {lo.layout.length > 0 ? (
        <div>
          <p className="mb-1 font-medium">Layout checks</p>
          <ul className="space-y-1">
            {lo.layout.map((l, i) => (
              <li key={`${l.check}-${i}`}>
                <span aria-hidden="true" className={l.ok ? 'text-green-700 dark:text-green-300' : 'text-red-700 dark:text-red-300'}>
                  {l.ok ? '✓' : '✗'}
                </span>
                <span className="sr-only">{l.ok ? 'Passed:' : 'Needs attention:'}</span> <span className="font-medium">{l.check}</span> <span className="text-admin-fg-muted">{l.detail}</span>
              </li>
            ))}
          </ul>
        </div>
      ) : null}

      {lo.organisation.length > 0 ? (
        <div>
          <p className="mb-1 font-medium">Organisation</p>
          <ul className="list-disc space-y-1 pl-5">
            {lo.organisation.map((o, i) => (
              <li key={`${o}-${i}`}>{o}</li>
            ))}
          </ul>
        </div>
      ) : null}
      {lo.genre.length > 0 ? (
        <div>
          <p className="mb-1 font-medium">Genre and style</p>
          <ul className="list-disc space-y-1 pl-5">
            {lo.genre.map((g, i) => (
              <li key={`${g}-${i}`}>{g}</li>
            ))}
          </ul>
        </div>
      ) : null}

      <Words words={lo.words} />
      <SourceBlock view={view} />
      <div className="rounded-admin-lg border border-admin-border p-3 text-xs text-admin-fg-muted">
        <p>
          Model: {lo.model.provider} / {lo.model.model}
        </p>
        {lo.notes.map((n, i) => (
          <p key={`${n}-${i}`}>{n}</p>
        ))}
      </div>
    </>
  );
}

/** The finished test: a full assessment (score out of 500, six criteria, evidence) or a letter-only assessment (no overall score), with the downloads. */
export default function AssessResults({ view, busy, canEdit, onDownload, onDelete }: Props) {
  const full = view.mode === 'full' ? view.result : null;
  const letterOnly = view.mode === 'letter_only' ? view.letterOnly : null;
  if (!full && !letterOnly) {
    // A failed test has no result to show, but it must still be deletable. A test that is still running is not.
    if (view.status === 'queued' || view.status === 'running') return null;
    return (
      <div className="flex flex-wrap gap-2">
        <Button size="sm" variant="ghost" disabled={!canEdit || busy !== null} onClick={onDelete}>
          Delete this test
        </Button>
      </div>
    );
  }

  return (
    <>
      <div className="flex flex-wrap gap-2">
        <Button className="h-auto min-h-11 whitespace-normal py-2" loading={busy === 'pdf'} disabled={busy !== null} onClick={() => onDownload('pdf')}>
          Download correction PDF
        </Button>
        <Button size="sm" variant="outline" loading={busy === 'docx'} disabled={busy !== null} onClick={() => onDownload('docx')}>
          Download Word
        </Button>
        <Button size="sm" variant="outline" loading={busy === 'json'} disabled={busy !== null} onClick={() => onDownload('json')}>
          Download JSON
        </Button>
        <Button size="sm" variant="ghost" disabled={!canEdit || busy !== null} onClick={onDelete}>
          Delete this test
        </Button>
      </div>
      {full ? <FullResult r={full} view={view} /> : null}
      {letterOnly ? <LetterOnlyView lo={letterOnly} view={view} /> : null}
    </>
  );
}
