export const COURSE_PROFESSIONS = [
  { id: 'medicine', label: 'Medicine' },
  { id: 'nursing', label: 'Nursing' },
  { id: 'pharmacy', label: 'Pharmacy' },
  { id: 'physiotherapy', label: 'Physiotherapy' },
  { id: 'dentistry', label: 'Dentistry' },
  { id: 'radiography', label: 'Radiography' },
  // The other Modified Allied Health disciplines (15 Dec 2026): a video may be tagged for any of the twelve professions.
  { id: 'dietetics', label: 'Dietetics' },
  { id: 'occupational-therapy', label: 'Occupational Therapy' },
  { id: 'optometry', label: 'Optometry' },
  { id: 'podiatry', label: 'Podiatry' },
  { id: 'speech-pathology', label: 'Speech Pathology' },
  { id: 'veterinary', label: 'Veterinary Science' },
] as const;

export const COURSE_SUBTESTS = ['listening', 'reading', 'writing', 'speaking'] as const;
export const COURSE_BASIC_ENGLISH_SUBTEST = 'basic-english' as const;
export type CourseProfessionId = (typeof COURSE_PROFESSIONS)[number]['id'];
export type CourseSubtest = (typeof COURSE_SUBTESTS)[number];
export type CourseVideoSubtest = CourseSubtest | typeof COURSE_BASIC_ENGLISH_SUBTEST;

export function isBasicEnglishSubtest(subtest: string | null | undefined): boolean {
  const code = subtest?.trim().toLowerCase() ?? '';
  return code === COURSE_BASIC_ENGLISH_SUBTEST || code === 'general' || code === 'general-english' || code === 'general_english';
}

export function expectedVideoTargets(
  language: 'en' | 'ar',
  subtest: CourseVideoSubtest,
  profession: CourseProfessionId,
): string[] | null {
  if (subtest === COURSE_BASIC_ENGLISH_SUBTEST || language === 'en' || subtest === 'listening' || subtest === 'reading') return [];
  // Each profession is targeted individually by default — admins can add more
  // professions afterwards from the Access step's checkbox list.
  return [profession];
}
