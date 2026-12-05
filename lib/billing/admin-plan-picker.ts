/**
 * The ONE ordering / grouping / labelling rule for every admin screen that GRANTS a plan (User Management > Packages,
 * Add User, Quick Grant, Billing > manual subscription). Owner QA brief of 31 Oct 2026: the raw `plans.map(...)` list was
 * unsorted, repeated GBP 140 / 165 labels with no profession, and offered retired SKUs.
 *
 * Pure and dependency-light. Only the options an admin may grant TODAY are produced; existing subscriptions of a retired
 * plan are never touched (they show in the learner's package list, not here).
 */
import type { AdminBillingPlan } from '@/lib/types/admin';
import {
  courseCategoryLabel,
  isPlanBlockedForCategory,
  resolveCourseCategory,
  COURSE_CATEGORY_IDS,
  type CourseCategoryId,
} from '@/lib/billing/course-category';
import { isPaperEligibleProfession } from '@/lib/billing/exam-format';

export interface PlanPickerOption {
  value: string;
  label: string;
  group: string;
}

export interface PlanPickerResult {
  options: PlanPickerOption[];
  /** Course plans of other professions left out because "Show all professions" is off. */
  hiddenOtherProfessions: number;
}

// Withdrawn from NEW sale by the Final Master brief (30 Oct 2026): old Nursing + Assessment 75, old Full Crash 65 / 75 / 85,
// old Medicine Classic + TutorBook 140. The Nursing Ultimate / 140 / 165 rows are handled by isPlanBlockedForCategory.
const RETIRED_PLAN_CODES: ReadonlySet<string> = new Set([
  'full-nursing-assessment',
  'crash-course',
  'crash-3letters',
  'crash-5letters',
  'full-condensed-medicine-tbook',
]);

// Hidden from the storefront on purpose (never purchasable) but granted by hand: the G9 Nursing batch.
const ADMIN_ONLY_PLAN_CODES: ReadonlySet<string> = new Set(['full-nursing-g9']);

const CRASH_ORDER = ['crash-essential', 'crash-letters', 'crash-complete'];

const planCode = (plan: AdminBillingPlan): string => (plan.code ?? plan.id).trim();

type Kind = 'course' | 'crash' | 'book' | 'other';

function kindOf(plan: AdminBillingPlan): Kind {
  const code = planCode(plan).toLowerCase();
  const category = (plan.productCategory ?? '').toLowerCase();
  if (category === 'crash_course' || code.startsWith('crash-')) return 'crash';
  if (category === 'full_course' || category === 'full_course_bundle') return 'course';
  if (category === 'book' || code === 'tutor-book') return 'book';
  return 'other';
}

/** Course category a plan is sold for, or null for a plan sold to every profession (Crash, skill packages ...). */
function categoryOf(plan: AdminBillingPlan): CourseCategoryId | null {
  const profession = (plan.profession ?? '').trim().toLowerCase();
  return !profession || profession === 'all' ? null : resolveCourseCategory(profession);
}

/** 0 Ultimate, 1 Complete / Nursing Premium, 2 Full + Practice, 3 Classic. */
function courseTier(code: string): number {
  if (code.startsWith('ultimate-')) return 0;
  if (code.startsWith('full-tutorbook-') || code === 'full-nursing-premium') return 1;
  if (code.startsWith('full-practice-')) return 2;
  return 3;
}

function isGrantable(plan: AdminBillingPlan, learnerCategory: CourseCategoryId | null): boolean {
  const code = planCode(plan).toLowerCase();
  if (!code || RETIRED_PLAN_CODES.has(code)) return false;
  if ((plan.status ?? '').toLowerCase() !== 'active' || plan.archivedAt || plan.isDraft) return false;
  if (plan.isVisible === false && !ADMIN_ONLY_PLAN_CODES.has(code)) return false;
  if (isPlanBlockedForCategory(code, 'all')) return false;
  return !(learnerCategory === 'nursing' && isPlanBlockedForCategory(code, 'nursing'));
}

function formatPrice(plan: AdminBillingPlan): string {
  if (!(plan.price > 0)) return '';
  const amount = Number.isInteger(plan.price) ? String(plan.price) : plan.price.toFixed(2);
  const currency = (plan.currency ?? '').toUpperCase();
  return currency === 'GBP' ? `£${amount}` : `${currency} ${amount}`.trim();
}

/** "Full OET Course + Website Practice - Pharmacy - £140": the profession is appended only when the plan name does not already carry it. */
function labelOf(plan: AdminBillingPlan): string {
  const code = planCode(plan).toLowerCase();
  const category = categoryOf(plan);
  const parts = [plan.name];
  if (category && kindOf(plan) === 'course') {
    const label = courseCategoryLabel(category);
    if (!plan.name.toLowerCase().includes(label.toLowerCase())) parts.push(label);
  }
  const price = formatPrice(plan);
  if (price) parts.push(price);
  const recommended = code.startsWith('full-tutorbook-') || code === 'full-nursing-premium';
  return parts.join(' - ') + (recommended ? ' (Recommended)' : '');
}

function byDisplayOrder(a: AdminBillingPlan, b: AdminBillingPlan): number {
  return (a.displayOrder ?? 0) - (b.displayOrder ?? 0) || a.name.localeCompare(b.name);
}

function courseCompare(a: AdminBillingPlan, b: AdminBillingPlan): number {
  const categoryIndex = (plan: AdminBillingPlan) => {
    const category = categoryOf(plan);
    return category ? COURSE_CATEGORY_IDS.indexOf(category) : COURSE_CATEGORY_IDS.length;
  };
  return courseTier(planCode(a).toLowerCase()) - courseTier(planCode(b).toLowerCase())
    || categoryIndex(a) - categoryIndex(b)
    || byDisplayOrder(a, b);
}

function crashCompare(a: AdminBillingPlan, b: AdminBillingPlan): number {
  const rank = (plan: AdminBillingPlan) => {
    const index = CRASH_ORDER.indexOf(planCode(plan).toLowerCase());
    return index < 0 ? CRASH_ORDER.length : index;
  };
  return rank(a) - rank(b) || byDisplayOrder(a, b);
}

/**
 * Builds the grouped option list.
 *
 * @param learnerProfessionId the learner's registered profession; `undefined` = unknown to the caller (Billing), which shows
 *   every profession's courses grouped by tier instead of a recommendation.
 * @param showAllProfessions an explicit admin switch that adds the other professions' courses (a grant to a different
 *   profession still goes through the audited mismatch override).
 */
export function buildPlanPickerOptions(
  plans: readonly AdminBillingPlan[],
  { learnerProfessionId, showAllProfessions = false }: { learnerProfessionId?: string | null; showAllProfessions?: boolean },
): PlanPickerResult {
  const learnerCategory = learnerProfessionId === undefined ? null : resolveCourseCategory(learnerProfessionId);
  const includeOthers = showAllProfessions || learnerCategory === null;

  const seen = new Set<string>();
  const unique = plans.filter((plan) => {
    const code = planCode(plan).toLowerCase();
    if (seen.has(code)) return false;
    seen.add(code);
    return isGrantable(plan, learnerCategory);
  });

  let hiddenOtherProfessions = 0;
  const recommended: AdminBillingPlan[] = [];
  const otherUltimate: AdminBillingPlan[] = [];
  const otherCourses: AdminBillingPlan[] = [];
  const crash: AdminBillingPlan[] = [];
  const separate: AdminBillingPlan[] = [];
  const book: AdminBillingPlan[] = [];

  for (const plan of unique) {
    const kind = kindOf(plan);
    const category = categoryOf(plan);
    const sameProfession = learnerCategory !== null && category === learnerCategory;
    if (category && !sameProfession && !includeOthers) {
      hiddenOtherProfessions += 1;
    } else if (kind === 'crash') {
      crash.push(plan);
    } else if (kind === 'book') {
      book.push(plan);
    } else if (kind === 'course' && category) {
      if (sameProfession) recommended.push(plan);
      else if (planCode(plan).toLowerCase().startsWith('ultimate-')) otherUltimate.push(plan);
      else otherCourses.push(plan);
    } else {
      separate.push(plan);
    }
  }

  const sections: [string, AdminBillingPlan[], (a: AdminBillingPlan, b: AdminBillingPlan) => number][] = [
    [`Recommended for ${learnerCategory ? courseCategoryLabel(learnerCategory) : ''} candidates`, recommended, courseCompare],
    [learnerCategory ? 'Ultimate courses - other professions' : 'Ultimate courses', otherUltimate, courseCompare],
    [learnerCategory ? 'Full courses - other professions' : 'Full courses', otherCourses, courseCompare],
    ['Full Crash courses', crash, crashCompare],
    ['Separate courses & packages', separate, byDisplayOrder],
    ['TutorBook', book, byDisplayOrder],
  ];

  const options: PlanPickerOption[] = [];
  for (const [group, members, compare] of sections) {
    for (const plan of [...members].sort(compare)) {
      options.push({ value: planCode(plan), label: labelOf(plan), group });
    }
  }

  // Strict safety net: two distinct codes must never read the same.
  const labelCounts = new Map<string, number>();
  for (const option of options) labelCounts.set(option.label, (labelCounts.get(option.label) ?? 0) + 1);
  for (const option of options) {
    if ((labelCounts.get(option.label) ?? 0) > 1) option.label = `${option.label} [${option.value}]`;
  }

  return { options, hiddenOtherProfessions };
}

/**
 * Bundles that grant website Listening / Reading exams only to Computer-Based candidates (Final Master brief 30 Oct 2026):
 * the admin must say the exam mode explicitly. Ultimate is unlimited by plan code and carries no balances.
 */
export function planNeedsExamMode(plan: AdminBillingPlan | undefined): boolean {
  if (!plan) return false;
  if (planCode(plan).toLowerCase().startsWith('ultimate-')) return false;
  return (plan.websiteListeningExams ?? 0) + (plan.websiteReadingExams ?? 0) > 0;
}

export type AdminExamMode = 'computer' | 'paper';

export const ADMIN_EXAM_MODE_OPTIONS: { value: AdminExamMode; label: string }[] = [
  { value: 'computer', label: 'Computer-Based (website Listening and Reading exams included)' },
  { value: 'paper', label: 'Paper-Based (website Writing and Speaking only)' },
];

/**
 * True when a new grant for this learner may be Paper-Based: Medicine and Nursing only (product rule 5 Dec 2026; the server refuses a
 * new Paper grant for anyone else). `undefined` = the caller does not know the profession, so both modes are listed and the server
 * decides. A known but blank profession is not eligible, exactly like the server. Existing Paper subscriptions are never touched.
 */
export function adminPaperGrantAllowed(learnerProfessionId: string | null | undefined): boolean {
  return learnerProfessionId === undefined || isPaperEligibleProfession(learnerProfessionId);
}

/** The exam modes an admin may pick for a NEW grant to this learner: Paper-Based is dropped for a Computer-Based-only profession. */
export function adminExamModeOptionsFor(learnerProfessionId: string | null | undefined): { value: AdminExamMode; label: string }[] {
  return adminPaperGrantAllowed(learnerProfessionId)
    ? ADMIN_EXAM_MODE_OPTIONS
    : ADMIN_EXAM_MODE_OPTIONS.filter((option) => option.value !== 'paper');
}
