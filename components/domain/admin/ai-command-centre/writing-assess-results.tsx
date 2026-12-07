'use client';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import type {
  WrAssessCost,
  WrAssessFormat,
  WrAssessResult,
  WrAssessRouteRow,
  WrAssessView,
  WrFindingClassification,
  WrLetterOnlyCriterion,
  WrLetterOnlyResult,
} from '@/lib/api/aicc-writing';
import { Notice, tableClass, tdClass, thClass } from './shared';
import { percent, sourceText } from './writing-assess-detect';

const SEVERITY_TONE = (s: string) => (['critical', 'major', 'high'].includes(s) ? 'danger' : ['moderate', 'medium'].includes(s) ? 'warning' : 'muted') as 'danger' | 'warning' | 'muted';

const CRITERION_STATUS: Record<WrLetterOnlyCriterion['status'], { label: string; variant: 'success' | 'warning' | 'muted' }> = {
  assessed: { label: 'Assessed', variant: 'success' },
  provisional: { label: 'Provisional', variant: 'warning' },
  unavailable: { label: 'Not assessed: no case notes', variant: 'muted' },
};

// The same words the PDF and Word reports print, so the screen and the downloads agree.
const CLASSIFICATION_LABEL: Record<WrFindingClassification, string> = {
  error: 'Error',
  house_style: 'House style (not an error)',
  acceptable_alternative: 'Acceptable alternative (not an error)',
  verify_transcription: 'Verify against the handwriting',
};

const POINT_GROUPS: Array<{ title: string; lead: string | null; empty: string | null; has: (c: WrFindingClassification) => boolean }> = [
  { title: 'Errors', lead: null, empty: 'No errors were identified.', has: (c) => c === 'error' },
  {
    title: 'House style and acceptable alternatives',
    lead: "These are not errors. A house-style point is the platform's own preference; an acceptable alternative is correct as written.",
    empty: null,
    has: (c) => c === 'house_style' || c === 'acceptable_alternative',
  },
  {
    title: 'Verify against the handwriting',
    lead: "These rest on a word the page read could not settle. Check the handwriting before treating any of them as the candidate's error.",
    empty: null,
    has: (c) => c === 'verify_transcription',
  },
];

// The same words as the PDF and Word reports (AiccWrAssessReport.FactStatusLabel).
const FACT_STATUS_LABEL: Record<string, string> = {
  included_accurately: 'Included accurately',
  included_altered: 'Included, but altered',
  partially_included: 'Partly included',
  missing: 'Missing',
  not_required: 'Not required',
  irrelevant: 'Included, but not relevant',
  invented: 'Not in the case notes',
};
const FACT_NEEDS_ATTENTION = new Set(['missing', 'included_altered', 'partially_included', 'invented']);

function factStatusLabel(status: string): string {
  return FACT_STATUS_LABEL[status] ?? (status ? status.replace(/_/g, ' ') : 'Not recorded');
}

// The owner's final-audit house rules every Writing grading prompt must carry (AiccWrOwnerRules on the server).
const OWNER_RULES = ['WA-05', 'WA-06', 'WA-07', 'WA-08', 'WA-09', 'WA-10', 'WA-11', 'WA-12', 'WA-13'];

function ownerRulesLine(ruleIds: string[]): string {
  const have = new Set(ruleIds.map((r) => r.trim().toUpperCase()));
  const missing = OWNER_RULES.filter((r) => !have.has(r));
  return missing.length === 0 ? 'yes' : `missing ${missing.join(', ')}`;
}

/** The rule ids the run's prompt carried, and whether WA-05 to WA-13 were among them. A test stored before the ids were recorded shows nothing. */
function RuleIds({ ruleIds, summary }: { ruleIds: string[] | null | undefined; summary: string }) {
  if (!ruleIds) return null;
  return (
    <>
      <details>
        <summary className="cursor-pointer">{summary}</summary>
        <p className="mt-1 break-words font-mono">{ruleIds.join(', ') || 'none'}</p>
      </details>
      <p>WA-05 to WA-13 present: {ownerRulesLine(ruleIds)}</p>
    </>
  );
}

/** The profession and letter type the test ran on when they were detected, and whether the free text check or a model check found them. */
function DetectedLine({ view }: { view: WrAssessView }) {
  const d = view.detection;
  if (!d) return null;
  return (
    <>
      <p>
        Detected profession: {d.profession.value ?? 'none'}, {d.profession.level} confidence ({percent(d.profession.confidence)}), {sourceText(d.profession.source)}
      </p>
      <p>
        Detected letter type: {d.letterType.label}, {d.letterType.level} confidence ({percent(d.letterType.confidence)}), {sourceText(d.letterType.source)}
      </p>
    </>
  );
}

const READER_LABEL: Record<string, string> = {
  vision: 'the handwriting reader',
  ocr: 'OCR',
  pdf_text: "the PDF's own text",
  docx: "the Word file's own text",
  text: 'the text file',
  typed: 'typed by the administrator',
};

interface Props {
  view: WrAssessView;
  busy: string | null;
  canEdit: boolean;
  onDownload: (format: WrAssessFormat) => void;
  onDelete: () => void;
}

/** One point about the letter, in the shape both kinds of assessment show. */
interface Point {
  key: string;
  severity: string;
  heading: string;
  quote: string | null;
  correction: string | null;
  text: string;
  ruleId: string | null;
  classification: WrFindingClassification;
  note: string | null;
}

/** A test stored before points were classified has no classification: it reads as an error, as it was shown then. */
function classificationOf(value: string | null | undefined): WrFindingClassification {
  return value === 'house_style' || value === 'acceptable_alternative' || value === 'verify_transcription' ? value : 'error';
}

/** Dollars as the reports print them (two to four decimal places). */
function money(value: number): string {
  return `$${value.toFixed(4).replace(/0{1,2}$/, '')}`;
}

/** The points in three groups, so an error is never mixed with a house preference, an acceptable alternative or a question about the handwriting. */
function Points({ points }: { points: Point[] }) {
  return (
    <>
      {POINT_GROUPS.map((group) => {
        const rows = points.filter((p) => group.has(p.classification));
        if (rows.length === 0 && group.empty === null) return null;
        return (
          <div key={group.title}>
            <p className="mb-1 font-medium">
              {group.title} ({rows.length})
            </p>
            {rows.length === 0 ? (
              <p className="text-admin-fg-muted">{group.empty}</p>
            ) : (
              <>
                {group.lead ? <p className="mb-1 text-admin-fg-muted">{group.lead}</p> : null}
                <div className="overflow-x-auto">
                  <table className={tableClass}>
                    <thead>
                      <tr>
                        <th className={thClass}>Written</th>
                        <th className={thClass}>Suggested</th>
                        <th className={thClass}>Why</th>
                        <th className={thClass}>Rule</th>
                        <th className={thClass}>Classification</th>
                      </tr>
                    </thead>
                    <tbody>
                      {rows.map((p) => (
                        <tr key={p.key}>
                          <td className={tdClass}>
                            {/* Only an error carries a severity colour: a preference or a question about the handwriting is never shown as a serious fault. */}
                            <Badge variant={p.classification === 'error' ? SEVERITY_TONE(p.severity) : 'muted'} size="sm">
                              {p.severity}
                            </Badge>{' '}
                            {p.quote ?? '-'}
                            <span className="block text-xs text-admin-fg-muted">{p.heading}</span>
                          </td>
                          <td className={tdClass}>{p.correction ?? '-'}</td>
                          <td className={tdClass}>
                            {p.text}
                            {p.note ? <span className="block text-admin-fg-muted">{p.note}</span> : null}
                          </td>
                          <td className={tdClass}>{p.ruleId || 'not recorded'}</td>
                          <td className={tdClass}>{CLASSIFICATION_LABEL[p.classification]}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              </>
            )}
          </div>
        );
      })}
    </>
  );
}

function Words({ words }: { words: { totalWords: number; bodyWords: number; guideMin: number; guideMax: number; bodyWithinGuide: boolean; convention: string } }) {
  return (
    <p>
      <span className="font-medium">Word count (information only):</span> {words.totalWords} in total, {words.bodyWords} in the body. The approximate guide is {words.guideMin} to {words.guideMax} words, for
      information only; length alone never changes a score. <span className="text-admin-fg-muted">{words.convention}</span>
    </p>
  );
}

function LinkedTask({ view }: { view: WrAssessView }) {
  const input = view.input;
  if (!input.linkedTaskId) return null;
  return (
    <p>
      <span className="font-medium">Platform task:</span> {input.linkedTaskTitle ?? 'untitled'}
      {input.linkedTaskCode ? ` (${input.linkedTaskCode})` : ''}, id {input.linkedTaskId}.{' '}
      <span className="text-admin-fg-muted">The task and the case notes are the platform task&apos;s stored ones. Its Model Answer was not read.</span>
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

/** What was kept about each page that was read: which reader answered, how the read ended, the hash and size of the file. The page itself is not stored. */
function PagesRead({ view }: { view: WrAssessView }) {
  const reads = view.input.pageReads ?? [];
  if (reads.length === 0) return null;
  return (
    <details className="rounded-admin-lg border border-admin-border p-3">
      <summary className="cursor-pointer font-medium">Pages read ({reads.length})</summary>
      <p className="mt-2 text-xs text-admin-fg-muted">
        {view.input.transcriptConfirmed ? 'The administrator confirmed the transcript against the pages before the assessment. ' : ''}The pages themselves are not stored: only the records below.
      </p>
      <ul className="mt-2 list-disc space-y-1 pl-5 text-xs">
        {reads.map((p, i) => (
          <li key={`${p.page}-${i}`}>
            Page {p.page}
            {p.fileName ? ` (${p.fileName})` : ''}: {READER_LABEL[p.source ?? ''] ?? 'not recorded'}, outcome {p.reason ?? 'not recorded'}, {p.words} words, {p.uncertainCount} uncertain mark(s)
            {p.bytes > 0 ? `, ${(p.bytes / 1024).toFixed(1)} KB` : ''}
            {p.costUsd > 0 ? `, about ${money(p.costUsd)}` : ''}
            {p.edited ? ', text corrected by hand afterwards' : ''}.{p.sha256 ? <span className="block break-all text-admin-fg-muted">SHA-256 {p.sha256}</span> : null}
          </li>
        ))}
      </ul>
    </details>
  );
}

// What the funding class the platform read for a provider means, in the words of the funding gate (AiccLedgerService.FundingReason).
const FUNDING_LABEL: Record<string, string> = {
  api_credit: 'Verified API credit',
  cash: 'API credit spent or expired (paid API usage)',
  subscription: 'Subscription account (not API credit)',
  unverified: 'No API credit grant on record',
};

/** The providers the run was limited to, in the saved order, with the funding the platform read for each and which one served each step. A test stored before
 *  the route was recorded (7 Dec 2026), and a letter-only test, have none. */
function RouteBox({ route }: { route: WrAssessRouteRow[] | null | undefined }) {
  if (!route || route.length === 0) return null;
  return (
    <div className="rounded-admin-lg border border-admin-border p-3 text-xs">
      <p className="font-medium">Route used</p>
      <p className="text-admin-fg-muted">
        The saved Writing grading order and second-review order as they stood when the run started, the funding the platform read for each provider, and which provider and model served each step.
      </p>
      <div className="mt-2 overflow-x-auto">
        <table className={tableClass}>
          <thead>
            <tr>
              <th className={thClass}>Step</th>
              <th className={thClass}>Order</th>
              <th className={thClass}>Provider</th>
              <th className={thClass}>Model</th>
              <th className={thClass}>Funding source</th>
              <th className={thClass}>What happened</th>
            </tr>
          </thead>
          <tbody>
            {route.map((h) => (
              <tr key={`${h.step}-${h.order}`}>
                <td className={tdClass}>{h.step}</td>
                <td className={tdClass}>{h.order}</td>
                <td className={tdClass}>{h.provider}</td>
                <td className={tdClass}>{h.model ?? '-'}</td>
                <td className={tdClass}>{FUNDING_LABEL[h.funding] ?? h.funding}</td>
                <td className={tdClass}>{h.outcome}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}

/** The estimate shown before the run and what the run cost. A test stored before costs were recorded has none. */
function CostBox({ cost, finished }: { cost: WrAssessCost | null | undefined; finished: boolean }) {
  if (!cost) return null;
  const actual = cost.actualUsd;
  return (
    <div className="rounded-admin-lg border border-admin-border p-3 text-xs">
      <p className="font-medium">Cost</p>
      <p>
        Estimate shown before the run: {money(cost.estimateUsd)}
        {cost.estimateBasis ? ` (${cost.estimateBasis})` : ''}
      </p>
      <p>
        Actual cost of the assessment:{' '}
        {actual !== null && actual !== undefined ? money(actual) : finished ? 'recorded in AI usage for this run' : 'shown here when the assessment finishes'}
      </p>
      {cost.actualBasis ? <p className="text-admin-fg-muted">{cost.actualBasis}</p> : null}
      {cost.pageReadsUsd > 0 ? <p>Page reads of this letter: about {money(cost.pageReadsUsd)} (from the ledger)</p> : null}
    </div>
  );
}

function FullResult({ r, view }: { r: WrAssessResult; view: WrAssessView }) {
  const points: Point[] = r.findings
    .filter((f) => !f.isGroupedDuplicate)
    .map((f, i) => ({
      key: `${f.ruleSource}-${i}`,
      severity: f.severity,
      heading: `${f.category} - ${f.criterion.replace(/_/g, ' ')}`,
      quote: f.quote,
      correction: f.correction,
      text: f.message,
      ruleId: f.ruleId ?? f.ruleSource ?? null,
      classification: classificationOf(f.classification),
      note: [f.note, f.sourceReference ? `Case-note line: ${f.sourceReference}.` : null].filter(Boolean).join(' ') || null,
    }));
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

      <Points points={points} />

      <div>
        <p className="mb-1 font-medium">Case-note coverage (the evidence the assessment was made against)</p>
        <ul className="space-y-1">
          {r.facts.map((f, i) => (
            <li key={`${f.sourceReference}-${i}`}>
              <Badge variant={FACT_NEEDS_ATTENTION.has(f.candidateStatus) ? 'warning' : 'muted'} size="sm">
                {factStatusLabel(f.candidateStatus)}
              </Badge>{' '}
              {f.factText} <span className="text-admin-fg-muted">({f.sourceReference})</span>
              {f.explanation && (f.candidateStatus === 'included_altered' || f.candidateStatus === 'partially_included') ? (
                <span className="block text-xs text-admin-fg-muted">{f.explanation}</span>
              ) : null}
            </li>
          ))}
        </ul>
      </div>

      <Words words={r.words} />
      <SourceBlock view={view} />
      <PagesRead view={view} />
      <div className="rounded-admin-lg border border-admin-border p-3 text-xs text-admin-fg-muted">
        <p>Grading model: {r.versions.gradingModel}</p>
        <p>
          Secondary review: {r.reviewStatus}
          {r.versions.reviewModel ? ` (${r.versions.reviewProvider} / ${r.versions.reviewModel}, reviewer ${r.versions.reviewerVersion})` : ''}
        </p>
        {r.primary ? (
          <p>
            Primary grade before the review: {r.primary.rawTotal} / {r.rawMax} raw, {r.primary.estimatedScaledScore} / 500, {r.primary.findings.length} finding(s)
          </p>
        ) : null}
        <p>
          Rulebook {r.versions.rulebookVersion} ({r.versions.rulebookRulesApplied} rules applied) - rule pack {r.versions.rulePackVersion}
          {r.versions.canonVersion ? ` - canon ${r.versions.canonVersion}` : ''}
        </p>
        {r.versions.houseStyleVersion ? <p>House style and valid-wording rules: {r.versions.houseStyleVersion}</p> : null}
        {r.versions.ruleProvenanceVersion ? <p>Rule provenance register: {r.versions.ruleProvenanceVersion}</p> : null}
        <RuleIds ruleIds={r.versions.ruleIds} summary={`${r.versions.ruleIds?.length ?? 0} rule ids in the grading prompt`} />
        <DetectedLine view={view} />
        {r.notes.map((n, i) => (
          <p key={`${n}-${i}`}>{n}</p>
        ))}
      </div>
    </>
  );
}

function LetterOnlyView({ lo, view }: { lo: WrLetterOnlyResult; view: WrAssessView }) {
  const points: Point[] = lo.findings.map((f, i) => ({
    key: `${f.category}-${i}`,
    severity: f.severity,
    heading: f.criterion ? `${f.category} - ${f.criterion.replace(/_/g, ' ')}` : f.category,
    quote: f.quote,
    correction: f.correction,
    text: f.why,
    ruleId: f.ruleId ?? null,
    classification: classificationOf(f.classification),
    note: f.note ?? null,
  }));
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
      </div>

      <div className="overflow-x-auto">
        <table className={tableClass}>
          <thead>
            <tr>
              <th className={thClass}>Criterion</th>
              <th className={thClass}>Status</th>
              <th className={thClass}>Quality level (not a score)</th>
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
                  {/* Quality levels only, as in the reports: a letter-only assessment never shows a criterion score, a total or a /500 figure. */}
                  <td className={tdClass}>{c.level ? <span className="capitalize">{c.level}</span> : 'Not judged'}</td>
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

      <Points points={points} />

      {lo.layout.length > 0 ? (
        <div>
          <p className="mb-1 font-medium">Layout checks</p>
          <ul className="space-y-1">
            {lo.layout.map((l, i) => {
              // The length of the body is information only, also on a test stored before the row carried that mark: never a cross, never "needs attention".
              const info = l.info === true || l.check === 'Body length';
              return (
                <li key={`${l.check}-${i}`}>
                  {info ? (
                    <Badge variant="muted" size="sm">
                      Information
                    </Badge>
                  ) : (
                    <>
                      <span aria-hidden="true" className={l.ok ? 'text-green-700 dark:text-green-300' : 'text-red-700 dark:text-red-300'}>
                        {l.ok ? '✓' : '✗'}
                      </span>
                      <span className="sr-only">{l.ok ? 'Passed:' : 'Needs attention:'}</span>
                    </>
                  )}{' '}
                  <span className="font-medium">{l.check}</span> <span className="text-admin-fg-muted">{l.detail}</span>
                </li>
              );
            })}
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
      <PagesRead view={view} />
      <div className="rounded-admin-lg border border-admin-border p-3 text-xs text-admin-fg-muted">
        <p>
          Model: {lo.model.provider} / {lo.model.model}
        </p>
        {lo.promptVersion ? <p>Letter-only instructions: {lo.promptVersion}</p> : null}
        {lo.houseStyleVersion ? <p>House style and valid-wording rules: {lo.houseStyleVersion}</p> : null}
        {lo.rulebookVersion ? <p>Rulebook version: {lo.rulebookVersion}</p> : null}
        <RuleIds
          ruleIds={lo.ruleIds}
          summary={`${lo.ruleIds?.length ?? 0} rules applied (the profession's rules for this letter type plus the rules for every letter type)`}
        />
        <DetectedLine view={view} />
        {lo.notes.map((n, i) => (
          <p key={`${n}-${i}`}>{n}</p>
        ))}
      </div>
    </>
  );
}

/** The test: its cost in every state, and when it has finished a full assessment (score out of 500, six criteria, evidence) or a letter-only assessment
 *  (quality levels, no overall score), with the downloads. */
export default function AssessResults({ view, busy, canEdit, onDownload, onDelete }: Props) {
  const full = view.mode === 'full' ? view.result : null;
  const letterOnly = view.mode === 'letter_only' ? view.letterOnly : null;
  const active = view.status === 'queued' || view.status === 'running';
  if (!full && !letterOnly) {
    // A failed test has no result to show, but it must still be deletable. A test that is still running is not.
    return (
      <>
        <LinkedTask view={view} />
        <RouteBox route={view.route} />
        <CostBox cost={view.cost} finished={!active} />
        {active ? null : (
          <div className="flex flex-wrap gap-2">
            <Button size="sm" variant="ghost" disabled={!canEdit || busy !== null} onClick={onDelete}>
              Delete this test
            </Button>
          </div>
        )}
      </>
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
      <LinkedTask view={view} />
      {full ? <FullResult r={full} view={view} /> : null}
      {letterOnly ? <LetterOnlyView lo={letterOnly} view={view} /> : null}
      <RouteBox route={view.route} />
      <CostBox cost={view.cost} finished />
    </>
  );
}
