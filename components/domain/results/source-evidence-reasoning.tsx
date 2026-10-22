import { cn } from '@/lib/utils';
import type { ReadingQuestionType, ReadingReasoningDto } from '@/lib/reading-authoring-api';

interface SourceEvidenceReasoningProps {
  /** The stored, validated panel for this question. Null while it is being prepared or held for review. */
  reasoning: ReadingReasoningDto | null | undefined;
  questionType: ReadingQuestionType;
  className?: string;
}

/** "Why the correct option fits" for a choice, "Why this text matches" for matching, "Why this answer fits" for a completion. */
function fitHeading(questionType: ReadingQuestionType): string {
  if (questionType === 'MatchingTextReference') return 'Why this text matches';
  if (questionType === 'MultipleChoice3' || questionType === 'MultipleChoice4') return 'Why the correct option fits';
  return 'Why this answer fits';
}

/**
 * The one explanation module of a Reading review item: the exact wording from the paper, what it means in context and why
 * the approved answer follows. It replaces the former "Explanation" and "Source evidence" boxes, which repeated the printed
 * key. Content is authored once, checked against the paper's own text and stored, so nothing is generated when it is viewed.
 */
export function SourceEvidenceReasoning({ reasoning, questionType, className }: SourceEvidenceReasoningProps) {
  if (!reasoning) {
    return (
      <section
        className={cn('rounded-xl border border-dashed border-border bg-background-light p-4', className)}
        data-testid="reading-reasoning-pending"
        aria-label="Source Evidence & Reasoning"
      >
        <h4 className="eyebrow text-muted">Source Evidence &amp; Reasoning</h4>
        <p className="mt-1 text-sm leading-6 text-muted">
          The evidence and reasoning for this question are being prepared. They appear here once they have been checked against the paper.
        </p>
      </section>
    );
  }

  return (
    <section
      className={cn('space-y-3 rounded-xl border border-skill-reading/25 bg-skill-reading/5 p-4', className)}
      data-testid="reading-source-evidence-reasoning"
      aria-label="Source Evidence & Reasoning"
    >
      <h4 className="eyebrow text-skill-reading">Source Evidence &amp; Reasoning</h4>

      <div>
        <p className="eyebrow text-muted">Source evidence · {reasoning.sourceReference}</p>
        <blockquote className="mt-1 border-s-2 border-skill-reading/40 ps-3 text-sm leading-6 text-navy">
          {reasoning.sourceEvidence}
        </blockquote>
      </div>

      <div>
        <p className="eyebrow text-muted">What the passage means</p>
        <p className="mt-1 text-sm leading-6 text-navy">{reasoning.meaning}</p>
      </div>

      <div>
        <p className="eyebrow text-muted">{fitHeading(questionType)}</p>
        <p className="mt-1 text-sm leading-6 text-navy">{reasoning.whyCorrect}</p>
        {reasoning.whyNotOthers ? (
          <p className="mt-2 text-sm leading-6 text-muted">{reasoning.whyNotOthers}</p>
        ) : null}
      </div>
    </section>
  );
}
