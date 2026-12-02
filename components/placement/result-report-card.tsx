'use client';

import { useState } from 'react';
import { CheckCircle2, Clock3, Download, Info, RotateCcw } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { isNativeDownloadPlatform, saveBlobNative } from '@/lib/mobile/file-download';
import {
  PLACEMENT_ASSESSING_NOTE,
  PLACEMENT_NOT_ASSESSABLE_NOTE,
  PLACEMENT_TECHNICAL_NOTE,
  fetchPlacementResultPdf,
  isPlacementReportProcessing,
  placementReportNeedsRetry,
  retryPlacementAssessment,
  type PlacementDiagnosticArea,
  type PlacementResultReport,
  type PlacementSkillResult,
  type PlacementSubskillGroup,
  type PlacementSubskillItem,
} from '@/lib/api/placement';
import { PRIMARY_SKILLS, SKILL_LABELS, bandText, confidenceLabel, headlineText } from './placement-shared';

/**
 * Indicative CEFR placement estimate, shared by the journey (foundation and
 * final profile) and the standalone results page. The primary profile is the
 * four skills only; Grammar and Vocabulary are a separate diagnostic, never a
 * fifth skill and never averaged in. Unmeasured, still-assessing and could-not-be-assessed
 * skills are stated honestly rather than shown as a level. Reports stored before
 * the Final Closure release lack the sub-skill, strength, priority, action-plan
 * and goal sections: those simply do not render.
 */
type HeadingLevel = 1 | 2 | 3;
type SubHeadingTag = 'h2' | 'h3' | 'h4';

export function ResultReportCard({
  title,
  report,
  primaryLabel,
  onPrimary,
  embedded = false,
  headingLevel,
}: {
  title: string;
  report: PlacementResultReport;
  primaryLabel?: string;
  onPrimary?: () => void;
  /** Render without the outer card chrome (inside another card). */
  embedded?: boolean;
  /** The title's heading level; sections sit one level below. Defaults to 3 embedded, else 2. */
  headingLevel?: HeadingLevel;
}) {
  const skills = PRIMARY_SKILLS.map((key) => (report.skills ?? []).find((skill) => skill.skill === key)).filter(
    (skill): skill is PlacementSkillResult => Boolean(skill),
  );
  // A technical outcome arrives as a skill still "processing", but it will not fill itself in: the candidate retries it.
  const needsRetry = placementReportNeedsRetry(report);
  const processing = isPlacementReportProcessing(report) && !needsRetry;
  const isPartial = skills.length < PRIMARY_SKILLS.length || skills.some((skill) => skill.status !== 'measured');
  // The overall profile needs a measured level in all four skills (specification A-03). The server applies the same
  // rule when it builds the headline; this only guards an older or partly stored report.
  const overallAllowed =
    skills.length === PRIMARY_SKILLS.length && skills.every((skill) => skill.status === 'measured' && Boolean(skill.band));
  const reasons = report.confidenceReasons ?? report.confidence_reasons ?? [];
  const retestAdvice = report.retestAdvice ?? report.retest_advice;
  // A productive skill that is still being assessed, or ended in a technical problem the candidate can retry, has no
  // verified trait profile yet. Its preliminary indicators (and the advice drawn from them) are withheld until it has
  // an assessed result - an unverified trait is never presented as a result. The skill tile says what is happening.
  const waiting = skills.filter(isWaiting);
  const waitingKeys = new Set(waiting.map((skill) => skill.skill));
  const waitingLabels = waiting.map((skill) => SKILL_LABELS[skill.skill] ?? skill.skill);
  const verifiedSubskills = (report.subskills ?? []).filter((group) => !waitingKeys.has(group.skill));
  const strengths = (report.strengths ?? []).filter((line) => !mentionsWaiting(line, waitingLabels));
  const priorities = (report.priorities ?? []).filter((line) => !mentionsWaiting(line, waitingLabels));
  // Skills that are genuinely missing evidence, as opposed to still being assessed.
  const missingSkills = skills.filter(
    (skill) => skill.status !== 'measured' && skill.status !== 'processing' && !isWaiting(skill),
  );
  const actionPlan = (report.actionPlan ?? [])
    .filter((step) => {
      if (waiting.length === 0) return true;
      // "Complete the missing evidence" asks for a retake; it must not be shown while the only gap is an
      // assessment that will fill itself in.
      return step.title.trim().toLowerCase() !== 'complete the missing evidence' || missingSkills.length > 0;
    })
    .map((step) => {
      if (waiting.length === 0 || step.title.trim().toLowerCase() !== 'complete the missing evidence') return step;
      // The stored detail lists every non-measured skill, including one still being assessed.
      return {
        ...step,
        detail: `Retake the parts that show no level yet (${missingSkills
          .map((skill) => SKILL_LABELS[skill.skill] ?? skill.skill)
          .join(', ')}) so your profile covers all four skills.`,
      };
    });
  const profileType = report.profileType ?? report.profile_type;
  const sessionId = report.sessionId ?? report.session_id;
  // The downloadable report exists for a finished attempt (a complete test or a stand-alone skill), never for progress so far.
  const canDownload = !embedded && !processing && !needsRetry && Boolean(sessionId) && (profileType === 'full' || profileType === 'skill');
  const evidence = skillEvidence(verifiedSubskills);
  // The expander exists only when it has something to open (older stored reports carry no sub-skills or diagnostics).
  const hasDetail =
    verifiedSubskills.some((group) => (group.items ?? []).length > 0) || waitingLabels.length > 0 || hasDiagnostics(report);
  const level = headingLevel ?? (embedded ? 3 : 2);
  const HeadingTag = `h${level}` as const;
  const SubHeading = `h${level + 1}` as SubHeadingTag;

  const body = (
    <div className="space-y-5">
      <header className="space-y-2">
        <p className="eyebrow text-muted">
          Indicative CEFR Placement Estimate · Diagnostic English Profile
        </p>
        <HeadingTag className="text-xl font-semibold text-navy">{title}</HeadingTag>
        <div className="flex flex-wrap items-center gap-2 text-sm">
          <Headline report={report} processing={processing} overallAllowed={overallAllowed} />
          <span className="rounded-full border border-border bg-background-light px-2.5 py-0.5 text-xs font-semibold text-navy">
            Confidence: {confidenceLabel(report.confidence)}
          </span>
          {needsRetry ? (
            <span className="rounded-full border border-warning/40 bg-warning/10 px-2.5 py-0.5 text-xs font-semibold text-navy">
              Needs a retry
            </span>
          ) : processing ? (
            <span className="rounded-full border border-warning/40 bg-warning/10 px-2.5 py-0.5 text-xs font-semibold text-navy">
              Being assessed
            </span>
          ) : isPartial ? (
            <span className="rounded-full border border-warning/40 bg-warning/10 px-2.5 py-0.5 text-xs font-semibold text-navy">
              Partial profile
            </span>
          ) : null}
        </div>
        <p className="text-xs text-muted">
          This is an estimated English diagnostic to guide your study. It is not an official OET score or a CEFR certificate.
        </p>
      </header>

      {needsRetry ? (
        <div role="status" className="space-y-2 rounded-xl border border-border bg-background-light px-4 py-3 text-sm text-navy">
          <p>A technical problem on our side stopped part of your assessment. Your answers are saved: you do not need to take the test again.</p>
          {sessionId ? <RetryAssessmentButton sessionId={sessionId} /> : null}
        </div>
      ) : processing ? (
        <p role="status" className="rounded-xl border border-border bg-background-light px-4 py-3 text-sm text-navy">
          Being assessed - your result appears in a moment. This page updates by itself.
        </p>
      ) : null}

      <section aria-label="Skill profile" className="grid grid-cols-1 gap-3 sm:grid-cols-2">
        {skills.map((skill) => (
          <SkillTile key={skill.skill} skill={skill} evidence={evidence[skill.skill]} headingTag={SubHeading} />
        ))}
      </section>

      {strengths.length > 0 || priorities.length > 0 ? (
        <section className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          {strengths.length > 0 ? (
            <div className="space-y-1.5 rounded-xl border border-border bg-background-light p-4">
              <SubHeading className="text-sm font-semibold text-navy">Your strengths</SubHeading>
              <ul className="list-disc space-y-1 ps-5 text-xs text-muted">
                {strengths.map((item) => (
                  <li key={item}>{item}</li>
                ))}
              </ul>
            </div>
          ) : null}
          {priorities.length > 0 ? (
            <div className="space-y-1.5 rounded-xl border border-border bg-background-light p-4">
              <SubHeading className="text-sm font-semibold text-navy">Your priorities</SubHeading>
              <ul className="list-disc space-y-1 ps-5 text-xs text-muted">
                {priorities.map((item) => (
                  <li key={item}>{item}</li>
                ))}
              </ul>
            </div>
          ) : null}
        </section>
      ) : null}

      {actionPlan.length > 0 ? (
        <section className="space-y-2">
          <SubHeading className="text-sm font-semibold text-navy">Your action plan</SubHeading>
          <ol className="space-y-2">
            {actionPlan.map((step, index) => {
              const skillPill = actionSkillLabel(step.skill);
              // A step whose title already names the skill ("Strengthen your Listening") would read as
              // "Listening Listening" with the pill beside it; show the pill only when it adds the skill.
              const showSkillPill = Boolean(skillPill) && !step.title.toLowerCase().includes(skillPill!.toLowerCase());
              return (
                <li key={`${step.title}-${index}`} className="flex gap-3 rounded-xl border border-border bg-background-light p-3">
                  <span
                    className="flex h-6 w-6 shrink-0 items-center justify-center rounded-full bg-primary text-xs font-semibold text-white"
                    aria-hidden
                  >
                    {index + 1}
                  </span>
                  <div className="min-w-0 space-y-0.5">
                    <p className="text-sm font-semibold text-navy">
                      <span className="sr-only">Step {index + 1}: </span>
                      {step.title}
                      {showSkillPill ? (
                        <span className="ms-2 rounded-full border border-border bg-surface px-2 py-0.5 text-xs font-normal text-muted">
                          {skillPill}
                        </span>
                      ) : null}
                    </p>
                    {step.detail ? <p className="text-xs text-muted">{step.detail}</p> : null}
                  </div>
                </li>
              );
            })}
          </ol>
        </section>
      ) : null}

      <GoalGuidance report={report} headingTag={SubHeading} />

      {reasons.length > 0 ? (
        <section className="space-y-1">
          <SubHeading className="text-sm font-semibold text-navy">About this estimate</SubHeading>
          <p className="text-xs text-muted">
            Confidence is Low or Moderate, depending on how much evidence the estimate rests on:
          </p>
          <ul className="list-disc space-y-1 ps-5 text-xs text-muted">
            {reasons.map((reason) => (
              <li key={reason}>{reason}</li>
            ))}
          </ul>
        </section>
      ) : null}

      {hasDetail ? (
        <details className="group rounded-xl border border-border bg-background-light p-4">
          <summary className="cursor-pointer text-sm font-semibold text-navy">Show the detailed breakdown</summary>
          <div className="mt-3 space-y-5">
            <SkillDetails groups={verifiedSubskills} hiddenLabels={waitingLabels} headingTag={SubHeading} />
            <Diagnostics report={report} headingTag={SubHeading} />
          </div>
        </details>
      ) : null}

      {retestAdvice || report.readiness ? (
        <section className="space-y-2 rounded-xl border border-border bg-background-light p-4">
          <SubHeading className="text-sm font-semibold text-navy">Next step</SubHeading>
          {report.readiness ? (
            <p className="text-sm text-navy">
              {report.readiness.text}{' '}
              <span className="text-xs text-muted">{report.readiness.disclaimer}</span>
            </p>
          ) : null}
          {retestAdvice ? <p className="text-xs text-muted">{retestAdvice}</p> : null}
        </section>
      ) : null}

      {canDownload ? <PdfDownloadButton sessionId={sessionId} /> : null}

      {primaryLabel && onPrimary ? (
        <Button type="button" onClick={onPrimary} className="w-full sm:w-auto">
          {primaryLabel}
        </Button>
      ) : null}
    </div>
  );

  if (embedded) return body;
  return <div className="mx-auto max-w-3xl rounded-2xl border border-border bg-surface p-5 shadow-sm sm:p-6">{body}</div>;
}

/** The candidate's own "Retry assessment" (free; the saved responses are reused), then a reload so the result is read afresh. */
function RetryAssessmentButton({ sessionId }: { sessionId: string }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const retry = async () => {
    setBusy(true);
    setError(null);
    try {
      await retryPlacementAssessment(sessionId);
      window.location.reload();
    } catch {
      setError('We could not restart the assessment just now. Please try again in a moment.');
      setBusy(false);
    }
  };

  return (
    <div className="space-y-1">
      <Button type="button" onClick={() => void retry()} disabled={busy} className="w-full sm:w-auto">
        <RotateCcw className="me-2 h-4 w-4" aria-hidden /> {busy ? 'Restarting…' : 'Retry assessment'}
      </Button>
      {error ? (
        <p role="alert" className="text-xs text-danger-strong">
          {error}
        </p>
      ) : null}
    </div>
  );
}

/** Downloads the candidate's Placement Test report (PDF), the same data as this screen. */
function PdfDownloadButton({ sessionId }: { sessionId: string }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const download = async () => {
    setBusy(true);
    setError(null);
    try {
      const blob = await fetchPlacementResultPdf(sessionId);
      // The phone apps cannot save a blob: link; they write the file and hand it to the share sheet.
      if (isNativeDownloadPlatform()) {
        await saveBlobNative(blob, 'placement-test-report.pdf');
        return;
      }
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = 'placement-test-report.pdf';
      document.body.appendChild(link);
      link.click();
      link.remove();
      window.setTimeout(() => URL.revokeObjectURL(url), 30_000);
    } catch {
      setError('We could not prepare your report just now. Please try again in a moment.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="space-y-1">
      <Button type="button" variant="outline" onClick={() => void download()} disabled={busy} className="w-full sm:w-auto">
        <Download className="me-2 h-4 w-4" aria-hidden /> {busy ? 'Preparing your report…' : 'Download your report (PDF)'}
      </Button>
      {error ? (
        <p role="alert" className="text-xs text-danger-strong">
          {error}
        </p>
      ) : null}
    </div>
  );
}

/** How much a skill's sub-skill indicators rest on, for the tile's evidence line. */
interface SkillEvidence {
  count: number;
  basis: 'items' | 'tasks';
}

/**
 * Evidence count per primary skill, read from its sub-skill totals. Objective
 * sub-skills each hold their own questions, so they add up. Speaking and Writing
 * traits are all scored on the same tasks, so adding them would count every task
 * once per trait: the largest total is the number of tasks.
 */
function skillEvidence(groups: PlacementSubskillGroup[]): Record<string, SkillEvidence> {
  const result: Record<string, SkillEvidence> = {};
  for (const group of groups) {
    const items = group.items ?? [];
    if (items.length === 0) continue;
    const onTasks = items.some((item) => item.basis === 'tasks');
    const count = onTasks
      ? Math.max(...items.map((item) => item.total))
      : items.reduce((sum, item) => sum + item.total, 0);
    if (count > 0) result[group.skill] = { count, basis: onTasks ? 'tasks' : 'items' };
  }
  return result;
}

function evidenceLine(
  skill: PlacementSkillResult,
  evidence: SkillEvidence | undefined,
  assessing: boolean,
  waiting: boolean,
): string {
  const amount = evidence
    ? `${evidence.count} ${evidence.basis === 'tasks' ? 'task' : 'item'}${evidence.count === 1 ? '' : 's'}`
    : null;
  if (assessing) return 'Evidence: being assessed';
  if (waiting) return 'Evidence: not assessed yet';
  if (isNotAssessable(skill)) return 'Evidence: no usable response to assess';
  if (skill.status === 'measured') return amount ? `Evidence: measured, based on ${amount}` : 'Evidence: measured';
  if (skill.status === 'not_measured') return 'Evidence: not measured yet';
  // No level exists here, so the count is what was answered, never "the basis" of a result.
  const done = evidence?.basis === 'tasks' ? 'rated' : 'answered';
  return amount ? `Evidence: ${amount} ${done}, not enough to confirm a level` : 'Evidence: not enough yet';
}

function Headline({
  report,
  processing,
  overallAllowed,
}: {
  report: PlacementResultReport;
  processing: boolean;
  overallAllowed: boolean;
}) {
  const { kind, band, range } = report.headline ?? { kind: 'none', band: null, range: null };
  const text = overallAllowed ? headlineText(kind, band, bandText(null, range)) : null;
  if (text) return <span className="text-sm font-semibold text-navy">{text}</span>;
  return (
    <span className="text-sm text-muted">
      {processing ? 'Overall profile appears once the assessment finishes' : 'Overall profile shown once all four skills are measured'}
    </span>
  );
}

function hasNote(skill: PlacementSkillResult, note: string): boolean {
  return (
    (skill.skill === 'SPK' || skill.skill === 'WRT') && skill.status !== 'measured' && (skill.notes ?? []).includes(note)
  );
}

/** Writing/Speaking still being assessed, or ended in a technical problem the candidate can retry: a wait, not a gap. */
function isWaiting(skill: PlacementSkillResult): boolean {
  return hasNote(skill, PLACEMENT_ASSESSING_NOTE) || hasNote(skill, PLACEMENT_TECHNICAL_NOTE);
}

/** A response that was blank, silent or unreadable: an honest "could not be assessed", never a level. */
function isNotAssessable(skill: PlacementSkillResult): boolean {
  return hasNote(skill, PLACEMENT_NOT_ASSESSABLE_NOTE);
}

/** True when a strength/priority line was drawn from a skill that is still being assessed. */
function mentionsWaiting(line: string, labels: string[]): boolean {
  const text = line.trim().toLowerCase();
  return labels.some((label) => text.startsWith(`${label.toLowerCase()}:`));
}

/** The engine's notes for a Speaking or Writing skill with too little evidence are written for staff; shown in plain words. */
const NOTE_WORDING: ReadonlyArray<readonly [RegExp, string]> = [
  [/^fewer than 3 usable spontaneous responses/i, 'Fewer than three of your spoken responses could be used as evidence for a level.'],
  [/^fewer than 2 usable scored writing tasks/i, 'Fewer than two of your written tasks could be used as evidence for a level.'],
  [/^evidence below route thresholds/i, 'Your responses did not give enough evidence to confirm a level.'],
];

function plainNote(note: string | undefined): string {
  const text = (note ?? '').trim();
  if (!text) return 'There was not enough usable evidence to place this skill.';
  const known = NOTE_WORDING.find(([pattern]) => pattern.test(text));
  const plain = known ? known[1] : text;
  return /[.!?]$/.test(plain) ? plain : `${plain}.`;
}

function actionSkillLabel(skill: string): string | null {
  if (skill === 'LS') return 'Grammar & Vocabulary';
  return SKILL_LABELS[skill] ?? null;
}

function SkillTile({
  skill,
  evidence,
  headingTag: Heading,
}: {
  skill: PlacementSkillResult;
  evidence: SkillEvidence | undefined;
  headingTag: SubHeadingTag;
}) {
  const label = SKILL_LABELS[skill.skill] ?? skill.skill;
  const canDo = (skill.canDo ?? skill.can_do ?? []).slice(0, 3);
  const growth = (skill.growthAreas ?? skill.growth_areas ?? []).slice(0, 3);
  const level = bandText(skill.band, skill.range);
  // A technical outcome arrives as status "processing" too, but it is a retry, not an assessment under way.
  const assessing = skill.status === 'processing' && !hasNote(skill, PLACEMENT_TECHNICAL_NOTE);
  const waiting = !assessing && isWaiting(skill);

  let state: { tone: string; text: string; detail?: string };
  if (skill.status === 'measured' && level) {
    state = { tone: 'text-primary', text: level };
  } else if (assessing) {
    state = { tone: 'text-navy', text: 'Being assessed', detail: 'Being assessed - your result appears in a moment.' };
  } else if (waiting) {
    const technical = hasNote(skill, PLACEMENT_TECHNICAL_NOTE);
    state = {
      tone: 'text-navy',
      text: technical ? 'Needs a retry' : 'Being assessed',
      detail: technical
        ? PLACEMENT_TECHNICAL_NOTE
        : 'Being assessed - your result appears in a moment. It is added to your profile as soon as it is ready.',
    };
  } else if (isNotAssessable(skill)) {
    state = { tone: 'text-muted', text: 'Could not be assessed', detail: PLACEMENT_NOT_ASSESSABLE_NOTE };
  } else if (skill.status === 'not_measured') {
    state = { tone: 'text-muted', text: 'Not taken yet', detail: 'Complete this part to add it to your profile.' };
  } else {
    state = {
      tone: 'text-muted',
      text: 'Not enough evidence yet',
      // Never a level: say why in plain words, then the way forward (specification A-02).
      detail: `${plainNote((skill.notes ?? [])[0])} More assessment is needed before a level is shown. Retake this part in a new attempt to add the missing evidence.`,
    };
  }

  return (
    <article className="min-w-0 space-y-2 rounded-xl border border-border bg-background-light p-4">
      <div className="flex items-start justify-between gap-2">
        <Heading className="text-sm font-semibold text-navy">{label}</Heading>
        {skill.status === 'measured' ? (
          <CheckCircle2 className="h-4 w-4 shrink-0 text-success-strong" aria-hidden />
        ) : assessing || waiting ? (
          <Clock3 className="h-4 w-4 shrink-0 text-warning-strong" aria-hidden />
        ) : (
          <Info className="h-4 w-4 shrink-0 text-muted" aria-hidden />
        )}
      </div>
      <p className={`text-lg font-semibold ${state.tone}`}>{state.text}</p>
      {state.detail ? <p className="text-xs text-muted">{state.detail}</p> : null}
      <p className="text-xs text-muted">{evidenceLine(skill, evidence, assessing, waiting)}</p>
      {skill.status === 'measured' && canDo.length > 0 ? (
        <div>
          <p className="text-xs font-semibold text-navy">You can</p>
          <ul className="list-disc space-y-0.5 ps-4 text-xs text-muted">
            {canDo.map((item) => (
              <li key={item}>{item}</li>
            ))}
          </ul>
        </div>
      ) : null}
      {skill.status === 'measured' && growth.length > 0 ? (
        <div>
          <p className="text-xs font-semibold text-navy">Focus next</p>
          <ul className="list-disc space-y-0.5 ps-4 text-xs text-muted">
            {growth.map((item) => (
              <li key={item}>{item}</li>
            ))}
          </ul>
        </div>
      ) : null}
    </article>
  );
}

// ── Skill details ────────────────────────────────────────────────────

const INDICATORS: Record<string, { label: string; filled: number; tone: string; fill: string }> = {
  strength: { label: 'Strength', filled: 3, tone: 'text-success-strong', fill: 'bg-success' },
  developing: { label: 'Developing', filled: 2, tone: 'text-primary', fill: 'bg-primary' },
  priority: { label: 'Priority', filled: 1, tone: 'text-warning-strong', fill: 'bg-warning' },
  not_enough_evidence: { label: 'Not enough evidence', filled: 0, tone: 'text-muted', fill: 'bg-border' },
};

function indicatorFor(value: string) {
  return INDICATORS[value] ?? INDICATORS.not_enough_evidence;
}

function basisText(item: PlacementSubskillItem): string {
  if (item.basis === 'tasks') return `based on ${item.total} task${item.total === 1 ? '' : 's'}`;
  // Questions: the real counts. Only answered questions are in the total, so a question that timed out is not counted.
  return item.total === 0 ? 'no answered questions yet' : `${item.correct} of ${item.total} answered correctly`;
}

function SubskillRow({ item }: { item: PlacementSubskillItem }) {
  const indicator = indicatorFor(item.indicator);
  return (
    <li className="space-y-1">
      <div className="flex flex-wrap items-baseline justify-between gap-x-3">
        <p className="text-sm text-navy">{item.label}</p>
        <p className={`text-xs font-semibold ${indicator.tone}`}>{indicator.label}</p>
      </div>
      <div className="flex items-center gap-2">
        <div className="flex h-1.5 w-24 gap-0.5" role="img" aria-label={`${item.label}: ${indicator.label}`}>
          {[0, 1, 2].map((segment) => (
            <span
              key={segment}
              className={`h-full flex-1 rounded-full ${segment < indicator.filled ? indicator.fill : 'bg-border'}`}
            />
          ))}
        </div>
        <p className="text-xs text-muted">{basisText(item)}</p>
      </div>
    </li>
  );
}

function SkillDetails({
  groups,
  hiddenLabels,
  headingTag: Heading,
}: {
  groups: PlacementSubskillGroup[];
  /** Skills whose indicators are withheld until they have an assessed result. */
  hiddenLabels: string[];
  headingTag: SubHeadingTag;
}) {
  const ordered = PRIMARY_SKILLS.map((key) => groups.find((group) => group.skill === key)).filter(
    (group): group is PlacementSubskillGroup => Boolean(group && group.items.length > 0),
  );
  if (ordered.length === 0 && hiddenLabels.length === 0) return null;

  return (
    <section className="space-y-2" aria-label="Skill details">
      <Heading className="text-sm font-semibold text-navy">Skill details</Heading>
      <p className="text-xs text-muted">
        Each indicator shows how this attempt went on one area. It is guidance for your study, not a separate score.
      </p>
      {hiddenLabels.length > 0 ? (
        <p className="text-xs text-muted">
          {hiddenLabels.join(' and ')} indicators appear as soon as the assessment of that part is complete. They are not
          shown before then, because they are not verified yet.
        </p>
      ) : null}
      {ordered.length > 0 ? (
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          {ordered.map((group) => (
            <div key={group.skill} className="space-y-2 rounded-xl border border-border bg-background-light p-4">
              <p className="text-xs font-semibold uppercase tracking-wide text-muted">{SKILL_LABELS[group.skill] ?? group.skill}</p>
              <ul className="space-y-2.5">
                {group.items.map((item) => (
                  <SubskillRow key={item.key} item={item} />
                ))}
              </ul>
            </div>
          ))}
        </div>
      ) : null}
    </section>
  );
}

// ── Goal guidance ────────────────────────────────────────────────────

function GoalGuidance({ report, headingTag: Heading }: { report: PlacementResultReport; headingTag: SubHeadingTag }) {
  const goal = report.goal;
  if (!goal) return null;
  const steps = goal.steps ?? [];
  if (!goal.goal && steps.length === 0 && !goal.note) return null;

  return (
    <section className="space-y-2 rounded-xl border border-border bg-background-light p-4" aria-label="Guidance for your goal">
      <Heading className="text-sm font-semibold text-navy">Guidance for your goal</Heading>
      {goal.goal ? (
        <p className="text-sm text-navy">
          <span className="font-semibold">{goal.goal}</span>
          {goal.detail ? <span className="block text-xs text-muted">Your target: {goal.detail}</span> : null}
        </p>
      ) : null}
      {steps.length > 0 ? (
        <ol className="list-decimal space-y-1 ps-5 text-xs text-muted">
          {steps.map((step) => (
            <li key={step}>{step}</li>
          ))}
        </ol>
      ) : null}
      {goal.note ? <p className="text-xs text-muted">{goal.note}</p> : null}
      <p className="text-xs text-muted">Your target changes only this guidance, never your questions or your level estimate.</p>
    </section>
  );
}

// ── Grammar & Vocabulary (separate diagnostic) ───────────────────────

function DiagnosticArea({ label, area }: { label: string; area: PlacementDiagnosticArea }) {
  const strengths = area.strengths ?? [];
  const weaknesses = area.weaknesses ?? [];
  return (
    <div className="space-y-1.5 rounded-xl border border-border bg-surface p-3">
      <p className="text-sm font-semibold text-navy">
        {label}{' '}
        <span className="text-xs font-normal text-muted">
          ({area.correct} of {area.total} correct)
        </span>
      </p>
      {strengths.length > 0 ? (
        <p className="text-xs text-muted">
          <span className="font-semibold text-navy">Strengths:</span> {strengths.join(', ')}
        </p>
      ) : null}
      {weaknesses.length > 0 ? (
        <p className="text-xs text-muted">
          <span className="font-semibold text-navy">Priorities:</span> {weaknesses.join(', ')}
        </p>
      ) : null}
    </div>
  );
}

/** True when the report carries a Grammar & Vocabulary diagnostic to show. */
function hasDiagnostics(report: PlacementResultReport): boolean {
  const breakdown = report.diagnostics?.language_systems ?? null;
  const constructs = report.diagnostics?.languageSystems;
  return (
    Boolean(breakdown?.grammar?.total || breakdown?.vocabulary?.total) ||
    (constructs?.constructsStrong ?? []).length > 0 ||
    (constructs?.constructsWeak ?? []).length > 0
  );
}

function Diagnostics({ report, headingTag: Heading }: { report: PlacementResultReport; headingTag: SubHeadingTag }) {
  const breakdown = report.diagnostics?.language_systems ?? null;
  const constructs = report.diagnostics?.languageSystems;
  const strong = constructs?.constructsStrong ?? [];
  const weak = constructs?.constructsWeak ?? [];
  const hasBreakdown = Boolean(breakdown?.grammar?.total || breakdown?.vocabulary?.total);
  if (!hasDiagnostics(report)) return null;

  return (
    <section className="space-y-2">
      <Heading className="text-sm font-semibold text-navy">Grammar &amp; Vocabulary diagnostics</Heading>
      <p className="text-xs text-muted">
        A diagnostic from Part 1. It guides your study plan and is not part of the skill levels above.
      </p>
      {hasBreakdown ? (
        <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
          {breakdown?.grammar?.total ? <DiagnosticArea label="Grammar" area={breakdown.grammar} /> : null}
          {breakdown?.vocabulary?.total ? <DiagnosticArea label="Vocabulary" area={breakdown.vocabulary} /> : null}
        </div>
      ) : (
        <div className="space-y-1 rounded-xl border border-border bg-surface p-3 text-xs text-muted">
          {strong.length > 0 ? (
            <p>
              <span className="font-semibold text-navy">Strengths:</span> {strong.join(', ')}
            </p>
          ) : null}
          {weak.length > 0 ? (
            <p>
              <span className="font-semibold text-navy">Priorities:</span> {weak.join(', ')}
            </p>
          ) : null}
        </div>
      )}
    </section>
  );
}
