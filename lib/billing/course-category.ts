/**
 * Course category resolver (owner brief 28 Oct 2026; docs/FULL-CRASH-BUNDLES-2026-10-29.md section 3).
 *
 * A candidate keeps the real registered profession (`activeProfessionId`, for example `radiography`); the system
 * resolves a COURSE CATEGORY for eligibility and fulfilment. Same table as the backend `CourseCategoryResolver`:
 * medicine / nursing / pharmacy / physiotherapy resolve to themselves; EVERYTHING else (radiography, optometry,
 * veterinary, dentistry, dietetics, occupational therapy, podiatry, speech pathology, `other`, unknown, blank)
 * resolves to `other-allied-health`, shown as "Modified Allied Health". The profile is never rewritten.
 *
 * Dependency-free so it can be imported anywhere (storefront, admin warnings) without growing a chunk graph.
 */

export type CourseCategoryId = 'medicine' | 'nursing' | 'pharmacy' | 'physiotherapy' | 'other-allied-health';

/** Selector order, identical on every surface. */
export const COURSE_CATEGORY_IDS: readonly CourseCategoryId[] = [
  'medicine',
  'nursing',
  'pharmacy',
  'physiotherapy',
  'other-allied-health',
];

const COURSE_CATEGORY_LABELS: Record<CourseCategoryId, string> = {
  medicine: 'Medicine',
  nursing: 'Nursing',
  pharmacy: 'Pharmacy',
  physiotherapy: 'Physiotherapy',
  'other-allied-health': 'Modified Allied Health',
};

const PRIMARY_CATEGORIES: ReadonlySet<string> = new Set(['medicine', 'nursing', 'pharmacy', 'physiotherapy']);

function normalizeProfession(value: string | null | undefined): string {
  return (value ?? '').trim().toLowerCase();
}

/** Resolves any registered profession (or plan profession) to one of the five course categories. */
export function resolveCourseCategory(professionId: string | null | undefined): CourseCategoryId {
  const normalized = normalizeProfession(professionId);
  return PRIMARY_CATEGORIES.has(normalized) ? (normalized as CourseCategoryId) : 'other-allied-health';
}

export function courseCategoryLabel(category: CourseCategoryId): string {
  return COURSE_CATEGORY_LABELS[category];
}

export function isCourseCategoryId(value: unknown): value is CourseCategoryId {
  return typeof value === 'string' && (COURSE_CATEGORY_IDS as readonly string[]).includes(value);
}

const FULL_CRASH_SKU = /^(?:plan_)?crash-(?:essential|letters|complete|course|3letters|5letters)$/;
const NURSING_EXCLUDED_BUNDLE = /^(?:plan_)?(?:ultimate|full-practice|full-tutorbook)-nursing$/;

/**
 * Final Master brief (30 Oct 2026): Nursing candidates are never sold Ultimate, the GBP 140 / 165 Full bundles or ANY Full Crash tier
 * (the three current ones and the three retired ones). Same rule as the backend `CourseBundlePolicy.IsBlockedForCategory`; change both
 * together. The independent Writing / Speaking Crash products are not Full Crash and are never matched here.
 */
export function isPlanBlockedForCategory(
  planCode: string | null | undefined,
  category: CourseCategoryId | 'all',
): boolean {
  const code = (planCode ?? '').trim().toLowerCase();
  if (NURSING_EXCLUDED_BUNDLE.test(code)) return true;
  return category === 'nursing' && FULL_CRASH_SKU.test(code);
}

/**
 * True when a plan's `profession` belongs under a storefront category filter. A plan for `all` professions
 * (the Crash family) belongs under every category; a blank plan profession belongs only under "all".
 */
export function planProfessionMatchesCategory(
  planProfession: string | null | undefined,
  category: CourseCategoryId | 'all',
): boolean {
  if (category === 'all') return true;
  const normalized = normalizeProfession(planProfession);
  if (normalized === 'all') return true;
  if (!normalized) return false;
  return resolveCourseCategory(normalized) === category;
}
