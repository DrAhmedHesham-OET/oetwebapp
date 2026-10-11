// Mirror of backend CompanionPackagePolicy (Services/Entitlements/CompanionPackagePolicy.cs).
// Owner's FINAL SAMI CHATBOT ACCESS RULE (11 Oct 2026): Sami is a benefit of the Full Course /
// Full OET Crash Course ecosystem and of every bundle containing one. Writing/Speaking crash
// courses, speaking sessions, assessments, recalls, Tutor Book, Basic English and combo packs
// are excluded until the owner approves them. Keep the two tables identical.

/** The mandatory bullet every eligible package carries (owner rule 5). */
export const SAMI_PACKAGE_FEATURE = 'Full access to Sami AI Chatbot';

const ELIGIBLE_CATEGORIES = new Set([
  'full_course',
  'full_course_bundle',
  'crash_course',
  'crash_course_bundle',
]);

// Used only when a plan has no category, exactly like the backend.
const ELIGIBLE_CODE_PREFIXES = ['full-', 'crash-'];

export function isCompanionEligiblePackage(
  productCategory: string | null | undefined,
  planCode: string | null | undefined,
): boolean {
  const category = (productCategory ?? '').trim().toLowerCase();
  if (category !== '') return ELIGIBLE_CATEGORIES.has(category);
  const code = (planCode ?? '').trim().toLowerCase();
  return ELIGIBLE_CODE_PREFIXES.some((prefix) => code.startsWith(prefix));
}

export function hasSamiPackageFeature(features: readonly string[]): boolean {
  return features.some((line) => line.trim().toLowerCase() === SAMI_PACKAGE_FEATURE.toLowerCase());
}

/** Appends the mandatory bullet once; the list is returned untouched when it is already there. */
export function withSamiPackageFeature(features: string[]): string[] {
  return hasSamiPackageFeature(features) ? features : [...features, SAMI_PACKAGE_FEATURE];
}
