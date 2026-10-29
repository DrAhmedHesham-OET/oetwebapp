/**
 * Exam format (Paper-Based / Computer-Based) as it follows from the learner's saved goal `targetExamMode`
 * (docs/FULL-CRASH-BUNDLES-2026-10-29.md sections 1-2): `paper` withholds ONLY the website Listening / Reading exams,
 * every other mode (computer, home, unsure, missing) is treated as Computer-Based by the entitlement. Dependency-free.
 */
export type ExamFormat = 'computer' | 'paper';

/** The format a saved goal stands for; null when the goal is unset or `unsure` (no usable choice). */
export function examFormatFromGoalMode(mode: string | null | undefined): ExamFormat | null {
  const normalized = (mode ?? '').trim().toLowerCase();
  if (normalized === 'paper') return 'paper';
  if (normalized === 'computer' || normalized === 'home') return 'computer';
  return null;
}

export function examFormatLabel(format: ExamFormat): string {
  return format === 'paper' ? 'Paper-Based' : 'Computer-Based';
}
