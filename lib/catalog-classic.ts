// Final v4 pricing brief (owner, 29 Oct 2026): the Classic recorded courses stay on sale with their ORIGINAL benefits (any
// personal Writing corrections, tutor sessions, SAMI access and promotional credits listed for that exact SKU) and do not add
// the newly created paid Website Practice Exam Package. "Not included" refers to that package only, so the card says exactly
// this and offers the upgrade path. Mirrored word for word by the public website's pricing page.

export const CLASSIC_COURSE_LABEL = 'Course + Personal Support';
export const CLASSIC_NO_WEBSITE_PRACTICE_LINE = 'Additional Website Practice Exams Not Included';
export const WEBSITE_PRACTICE_CTA = 'Want more exam practice? Explore Website Practice Packages';
export const WEBSITE_PRACTICE_HREF = '/ai-packages';

// The legacy recorded Full courses and the older Full Crash courses. Deliberately NOT the Nursing Premium Bundle (it keeps its own
// prominent card), Basic English, or any of the six new bundles / Ultimate.
const CLASSIC_COURSE_CODES: ReadonlySet<string> = new Set([
  'full-condensed-medicine',
  'full-condensed-medicine-tbook',
  'full-condensed-medicine-crash',
  'full-recorded-intensive',
  'full-recorded-vip',
  'full-recorded-pass-guarantee',
  'full-nursing',
  'full-nursing-assessment',
  'full-pharmacy',
  'full-physiotherapy',
  'full-allied-health',
  'crash-course',
  'crash-3letters',
  'crash-5letters',
]);

/** True for a Classic course code (a plan Id of the form `plan_<code>` is accepted too). */
export function isClassicCourseCode(code: string | null | undefined): boolean {
  const value = (code ?? '').trim().toLowerCase();
  return CLASSIC_COURSE_CODES.has(value.startsWith('plan_') ? value.slice(5) : value);
}
