import { resolveCourseCategory, type CourseCategoryId } from './course-category';

/**
 * Exam format (Paper-Based / Computer-Based) as it follows from the learner's saved goal `targetExamMode`
 * (docs/FULL-CRASH-BUNDLES-2026-10-29.md sections 1-2): `paper` withholds ONLY the website Listening / Reading exams,
 * every other mode (computer, home, unsure, missing) is treated as Computer-Based by the entitlement. Dependency-free
 * (it imports only the equally dependency-free course category resolver).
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

/**
 * Product rule (change request "Exam Format and Package Availability by Profession", 5 Dec 2026): ONLY Medicine and Nursing keep both
 * exam formats. Every other profession (Pharmacy, Dentistry, Physiotherapy, Modified Allied Health and any future profession) is offered
 * Computer-Based courses and packages only. An ALLOWLIST, never a deny-list: a profession that is not named here (blank or unknown
 * included) cannot choose or buy Paper-Based. Same table as the backend `ExamFormatPolicy` and the public website
 * (`assets/js/oet-bundles.js`): change them together.
 *
 * It only ever gates a NEW choice or purchase. Nothing here rewrites a stored goal, a subscription or an entitlement (no migration).
 */
export const PAPER_ELIGIBLE_CATEGORIES: readonly CourseCategoryId[] = ['medicine', 'nursing'];

/** True when the profession (a registered profession or a course category) may choose and buy Paper-Based. */
export function isPaperEligibleProfession(professionId: string | null | undefined): boolean {
  return PAPER_ELIGIBLE_CATEGORIES.includes(resolveCourseCategory(professionId));
}

/** The exam formats a profession is offered, in selector order: both for Medicine and Nursing, Computer-Based only for every other profession. */
export function examFormatsForProfession(professionId: string | null | undefined): readonly ExamFormat[] {
  return isPaperEligibleProfession(professionId) ? ['computer', 'paper'] : ['computer'];
}

/** A Paper-Based choice for a profession that is not offered it becomes Computer-Based; every other value is returned unchanged. */
export function offeredExamFormat(professionId: string | null | undefined, format: ExamFormat): ExamFormat {
  return format === 'paper' && !isPaperEligibleProfession(professionId) ? 'computer' : format;
}
