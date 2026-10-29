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
