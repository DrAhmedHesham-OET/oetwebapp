// Mirror of backend CompanionPackagePolicy (Services/Entitlements/CompanionPackagePolicy.cs).
// Owner's FINAL SAMI COMMERCIAL + ACCESS DECISIONS (11 Oct 2026): Sami is a benefit of the Full
// Course / Full OET Crash Course ecosystem (and every bundle containing one) plus the Mega Special
// and Double Special packages. Writing/Speaking crash courses, speaking sessions, assessments,
// recalls, Tutor Book and Basic English are excluded until the owner approves them. Keep the two
// tables identical.

/** The mandatory headline every eligible package carries (owner decision 3, 11 Oct 2026). */
export const SAMI_PACKAGE_FEATURE = 'Full access to Sami — your Personal OET Learning Companion';

/**
 * Supporting lines, in the owner's own wording. Only what Sami does today: no letter grading or
 * correction, no live Speaking role-play, no protected workshop content is promised.
 */
export const SAMI_SUPPORTING_FEATURES = [
  'Personalised study planning based on your goals and progress',
  'Ask questions about your preparation and platform navigation',
  'Upload supported PDFs, images and voice notes',
  'Sami remembers your goals, progress and learning history',
] as const;

// Earlier wordings an overlay may still carry; they are replaced, never shown twice.
const LEGACY_SAMI_FEATURES = [
  'Full access to Sami AI Chatbot',
  'Full access to Sami — your Personal OET AI Learning Companion',
];

const ELIGIBLE_CATEGORIES = new Set([
  'full_course',
  'full_course_bundle',
  'crash_course',
  'crash_course_bundle',
  'combo_mega',
  'combo_double',
]);

// Used only when a plan has no category, exactly like the backend.
const ELIGIBLE_CODE_PREFIXES = ['full-', 'crash-', 'mega-special', 'double-special'];

// Owner brief 28 Oct 2026: the new Full Course + Practice / + TutorBook plans and the three Crash tiers carry NO Sami
// (Ultimate only), whatever category they are stored with. Mirrors backend CourseBundlePolicy.IsBundlePlanCode.
const SAMI_EXCLUDED_BUNDLE_CODE =
  /^(?:plan_)?(?:(?:full-practice|full-tutorbook)-(?:medicine|nursing|pharmacy|physiotherapy|allied-health)|crash-(?:essential|letters|complete))$/;

export function isCompanionEligiblePackage(
  productCategory: string | null | undefined,
  planCode: string | null | undefined,
): boolean {
  if (SAMI_EXCLUDED_BUNDLE_CODE.test((planCode ?? '').trim().toLowerCase())) return false;
  const category = (productCategory ?? '').trim().toLowerCase();
  if (category !== '') return ELIGIBLE_CATEGORIES.has(category);
  const code = (planCode ?? '').trim().toLowerCase();
  return ELIGIBLE_CODE_PREFIXES.some((prefix) => code.startsWith(prefix));
}

function samiLineKeys(): Set<string> {
  return new Set(
    [SAMI_PACKAGE_FEATURE, ...SAMI_SUPPORTING_FEATURES, ...LEGACY_SAMI_FEATURES].map((line) => line.toLowerCase()),
  );
}

export function hasSamiPackageFeature(features: readonly string[]): boolean {
  const keys = new Set([SAMI_PACKAGE_FEATURE, ...LEGACY_SAMI_FEATURES].map((line) => line.toLowerCase()));
  return features.some((line) => keys.has(line.trim().toLowerCase()));
}

/**
 * Puts the Sami block (headline + supporting lines) at the end of the list exactly once. Any earlier
 * wording of those lines is removed first, so repeated application never duplicates or stacks.
 */
export function withSamiPackageFeature(features: string[]): string[] {
  const keys = samiLineKeys();
  const rest = features.filter((line) => !keys.has(line.trim().toLowerCase()));
  return [...rest, SAMI_PACKAGE_FEATURE, ...SAMI_SUPPORTING_FEATURES];
}
