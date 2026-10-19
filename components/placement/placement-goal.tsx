import { ArrowRight } from 'lucide-react';
import { PLACEMENT_GOALS, PLACEMENT_GOAL_DETAIL_MAX, type PlacementGoal } from '@/lib/api/placement';
import { PRIMARY_BUTTON } from './placement-shared';

/** "IELTS · my target text", or just the goal when there is no target text. */
export function formatGoalSummary(goal: PlacementGoal, detail: string): string {
  const trimmed = detail.trim();
  return trimmed ? `${goal} · ${trimmed}` : goal;
}

/**
 * First step of a new attempt: what the learner is preparing for. The choice
 * only shapes the study guidance in the result; the questions, their difficulty
 * and the level estimate are the same for every goal.
 */
export function GoalCard({
  goal,
  detail,
  onGoalChange,
  onDetailChange,
  onContinue,
}: {
  goal: PlacementGoal;
  detail: string;
  onGoalChange: (goal: PlacementGoal) => void;
  onDetailChange: (detail: string) => void;
  onContinue: () => void;
}) {
  return (
    <section className="space-y-5 rounded-2xl border border-border bg-surface p-5 sm:p-6">
      <div className="space-y-2">
        <h2 className="text-xl font-semibold text-navy">What are you preparing for?</h2>
        <p className="text-sm leading-relaxed text-muted">
          Choose your goal so your result can include study guidance for it. Your goal changes only the guidance in your
          result. It never changes the questions, how hard they are, or your level estimate.
        </p>
      </div>

      <div role="radiogroup" aria-label="Your goal" className="space-y-2.5">
        {PLACEMENT_GOALS.map((option) => (
          <label
            key={option.value}
            className="flex min-h-11 w-full cursor-pointer items-start gap-3 rounded-xl border border-border bg-background-light px-4 py-3 text-sm text-navy transition hover:border-primary/60 has-[:checked]:border-primary has-[:checked]:bg-primary/5 has-[:focus-visible]:ring-2 has-[:focus-visible]:ring-primary/40"
          >
            <input
              type="radio"
              name="placement-goal"
              className="mt-0.5 h-4 w-4 shrink-0 accent-primary"
              value={option.value}
              checked={goal === option.value}
              onChange={() => onGoalChange(option.value)}
            />
            <span className="min-w-0">
              <span className="block font-semibold">{option.label}</span>
              <span className="block text-xs text-muted">{option.description}</span>
            </span>
          </label>
        ))}
      </div>

      <div className="space-y-1.5">
        <label htmlFor="placement-goal-detail" className="block text-sm font-semibold text-navy">
          Your target (optional)
        </label>
        <input
          id="placement-goal-detail"
          type="text"
          value={detail}
          maxLength={PLACEMENT_GOAL_DETAIL_MAX}
          onChange={(event) => onDetailChange(event.target.value.slice(0, PLACEMENT_GOAL_DETAIL_MAX))}
          placeholder="For example: a score, course or date you are aiming for"
          className="min-h-11 w-full rounded-xl border border-border bg-background-light px-4 py-2.5 text-base text-navy focus:outline-none focus:ring-2 focus:ring-primary/40 sm:text-sm"
          autoComplete="off"
        />
        <p className="text-xs text-muted">
          {detail.length} / {PLACEMENT_GOAL_DETAIL_MAX} characters. It is shown back to you in your result guidance.
        </p>
      </div>

      <button type="button" onClick={onContinue} className={PRIMARY_BUTTON}>
        <ArrowRight className="h-4 w-4" aria-hidden /> Continue
      </button>
    </section>
  );
}
