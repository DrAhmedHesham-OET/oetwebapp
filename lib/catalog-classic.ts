// Final v4 pricing brief (owner, 29 Oct 2026): the Classic recorded courses stay on sale with their ORIGINAL benefits (any
// personal Writing corrections, tutor sessions, SAMI access and promotional credits listed for that exact SKU) and do not add
// the newly created paid Website Practice Exam Package. "Not included" refers to that package only, so the card says exactly
// this and offers the upgrade path. Mirrored word for word by the public website's pricing page.

export const CLASSIC_COURSE_LABEL = 'Classic Full Course + SAMI';
export const CLASSIC_NURSING_LABEL = 'Classic Nursing OET Course';
export const WEBSITE_PRACTICE_UPSELL = 'Enhance your preparation with website practice';
export const NURSING_PREMIUM_UPSELL = 'Upgrade to Nursing Premium Bundle';
export const CLASSIC_NO_WEBSITE_PRACTICE_LINE = 'Additional Website Practice Exams Not Included';
export const WEBSITE_PRACTICE_CTA = 'Want more exam practice? Explore Website Practice Packages';
export const WEBSITE_PRACTICE_HREF = '/ai-packages';

// The legacy recorded Full courses (the old Nursing + Assessment package and the old Full Crash GBP 65/75/85 left sale on 30 Oct 2026). Deliberately NOT the Nursing Premium Bundle (it keeps its own
// prominent card), Basic English, or any of the six new bundles / Ultimate.
const CLASSIC_COURSE_CODES: ReadonlySet<string> = new Set([
  'full-condensed-medicine',
  'full-condensed-medicine-tbook',
  'full-condensed-medicine-crash',
  'full-recorded-intensive',
  'full-recorded-vip',
  'full-recorded-pass-guarantee',
  'full-nursing',
  'full-pharmacy',
  'full-physiotherapy',
  'full-allied-health',
]);

/** The label a Classic card carries: Nursing has its own Classic course, every other category the Classic Full Course + SAMI. */
export function classicCourseLabel(code: string | null | undefined): string {
  const value = (code ?? '').trim().toLowerCase().replace(/^plan_/, '');
  return value.startsWith('full-nursing') ? CLASSIC_NURSING_LABEL : CLASSIC_COURSE_LABEL;
}

const CLASSIC_UPSELL_SUFFIX: Record<string, string> = {
  'full-condensed-medicine': 'medicine',
  'full-condensed-medicine-tbook': 'medicine',
  'full-pharmacy': 'pharmacy',
  'full-physiotherapy': 'physiotherapy',
  'full-allied-health': 'allied-health',
};

/**
 * The next relevant offer under a Classic card (Final Master brief, 30 Oct 2026): the Full OET Course + website practice tier of the
 * same profession, or the Nursing Premium Bundle for Classic Nursing. The card shows the tier's own live price; a learner who
 * already holds the Classic course is quoted only the difference at checkout (server-side, `ClassicUpgradeSourceCode`), so the
 * card copy never promises a lower fee to a visitor who does not hold it. Null when there is nothing to offer.
 */
export function classicUpsellTarget(code: string | null | undefined): { label: string; href: string } | null {
  const value = (code ?? '').trim().toLowerCase().replace(/^plan_/, '');
  if (value === 'full-nursing') return { label: NURSING_PREMIUM_UPSELL, href: '#pkg-full-nursing-premium' };
  const suffix = CLASSIC_UPSELL_SUFFIX[value];
  return suffix ? { label: WEBSITE_PRACTICE_UPSELL, href: `#bundle-full-practice-${suffix}` } : null;
}

/** True for a Classic course code (a plan Id of the form `plan_<code>` is accepted too). */
export function isClassicCourseCode(code: string | null | undefined): boolean {
  const value = (code ?? '').trim().toLowerCase();
  return CLASSIC_COURSE_CODES.has(value.startsWith('plan_') ? value.slice(5) : value);
}
