'use client';

import { useRouter } from 'next/navigation';
import { useForm, Controller, type Resolver } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { z } from 'zod';
import { Save, ArrowRight, CalendarDays, Stethoscope, Target } from 'lucide-react';
import { Button, Card, Checkbox, Input, Select } from '@/components/ui';
import { InlineAlert } from '@/components/ui/alert';
import { MotionSection } from '@/components/ui/motion-primitives';
import { LearnerPageHero, LearnerSurfaceSectionHeader, ProfessionSelector } from '@/components/domain';
import { LearnerSkillSwitcher } from '@/components/domain/learner-skill-switcher';
import { useAnalytics } from '@/hooks/use-analytics';
import { type ExamFamilyCode, type SubTest } from '@/lib/mock-data';
import { fetchExamFamilies, fetchUserProfile, updateUserProfile } from '@/lib/api';
import { TARGET_COUNTRY_OPTIONS, isTargetCountry } from '@/lib/auth/target-countries';
import { resetExamDateGateCache } from '@/hooks/use-exam-date-gate';
import { isPaperEligibleProfession } from '@/lib/billing/exam-format';
import { useProfessionSync } from '@/hooks/use-profession-sync';
import { useProfessions } from '@/lib/hooks/use-professions';
import { normalizeAuthNextPath } from '@/lib/auth/next-path';
import { useEffect, useMemo, useState } from 'react';

const SUB_TESTS: SubTest[] = ['Writing', 'Speaking', 'Reading', 'Listening'];
const EXAM_MODE_OPTIONS = [
  { value: 'paper', label: 'Paper-based' },
  { value: 'computer', label: 'Computer-based' },
  { value: 'home', label: 'OET@Home' },
  { value: 'unsure', label: 'Not sure yet' },
];
const CONFIDENCE_OPTIONS = [
  { value: 'beginner', label: 'Beginner' },
  { value: 'intermediate', label: 'Intermediate' },
  { value: 'advanced', label: 'Advanced' },
  { value: 'unsure', label: 'Not sure' },
];
const SCORE_FIELD_KEYS = ['targetWriting', 'targetSpeaking', 'targetReading', 'targetListening'] as const;
const EXAM_FAMILY_OPTIONS: Array<{ value: ExamFamilyCode; label: string }> = [
  { value: 'oet', label: 'OET' },
];

const EXAM_FAMILY_COPY: Record<ExamFamilyCode, { label: string; scoreHint: string; scorePlaceholder: string; attemptsLabel: string; studyLabel: string; helperText: string }> = {
  oet: {
    label: 'OET',
    scoreHint: 'OET scores use the 0 to 500 scale.',
    scorePlaceholder: 'e.g. 350',
    attemptsLabel: 'Previous OET Attempts',
    studyLabel: 'Hours per week for OET prep',
    helperText: 'OET remains the flagship experience, with profession-specific coaching and deeper review workflows.',
  },
  ielts: {
    label: 'IELTS',
    scoreHint: 'IELTS target bands currently use the shared 0 to 9 scale.',
    scorePlaceholder: 'e.g. 7',
    attemptsLabel: 'Previous IELTS Attempts',
    studyLabel: 'Hours per week for IELTS prep',
    helperText: 'IELTS study plans are not available yet. Your study plan is built for OET.',
  },
  pte: {
    label: 'PTE',
    scoreHint: 'PTE target scores currently use the 10 to 90 scale.',
    scorePlaceholder: 'e.g. 65',
    attemptsLabel: 'Previous PTE Attempts',
    studyLabel: 'Hours per week for PTE prep',
    helperText: 'PTE study plans are not available yet. Your study plan is built for OET.',
  },
  toefl: {
    label: 'TOEFL iBT',
    scoreHint: 'TOEFL target scores use the 0 to 120 total scale (0 to 30 per section).',
    scorePlaceholder: 'e.g. 80',
    attemptsLabel: 'Previous TOEFL Attempts',
    studyLabel: 'Hours per week for TOEFL prep',
    helperText: 'TOEFL study plans are not available yet. Your study plan is built for OET.',
  },
};

const SCORE_RANGES: Record<ExamFamilyCode, { min: number; max: number; label: string }> = {
  oet: { min: 0, max: 500, label: '0-500' },
  ielts: { min: 0, max: 9, label: '0-9' },
  pte: { min: 10, max: 90, label: '10-90' },
  toefl: { min: 0, max: 120, label: '0-120' },
};

const scoreField = z.union([z.coerce.number(), z.literal('')]).optional();

const IELTS_PATHWAY_OPTIONS = [
  { value: 'academic', label: 'Academic' },
  { value: 'general', label: 'General Training' },
] as const;

const goalSchema = z.object({
  examFamilyCode: z.enum(['oet', 'ielts', 'pte', 'toefl']),
  ieltsPathway: z.enum(['academic', 'general']).optional(),
  profession: z.string().min(1, 'Please select your profession'),
  examDate: z
    .string()
    .min(1, 'Your target exam date is required')
    .refine((value) => {
      const parsed = new Date(`${value}T00:00:00`);
      return !Number.isNaN(parsed.getTime());
    }, 'Enter a valid date'),
  examMode: z.union([z.enum(['paper', 'computer', 'home', 'unsure']), z.literal('')]).optional(),
  confidence: z.union([z.enum(['beginner', 'intermediate', 'advanced', 'unsure']), z.literal('')]).optional(),
  targetWriting: scoreField,
  targetSpeaking: scoreField,
  targetReading: scoreField,
  targetListening: scoreField,
  previousAttempts: z.union([z.coerce.number().min(0).max(20), z.literal('')]).optional(),
  weakSubTests: z.array(z.string()).optional(),
  studyHoursPerWeek: z.union([z.coerce.number().min(1, 'At least 1 hour').max(60), z.literal('')]).optional(),
  targetCountry: z
    .string()
    .min(2, 'Select your target country')
    .refine((value) => Boolean(isTargetCountry(value)), 'Select a valid target country'),
}).superRefine((data, ctx) => {
  const range = SCORE_RANGES[data.examFamilyCode];

  for (const fieldName of SCORE_FIELD_KEYS) {
    const value = data[fieldName];
    if (value === '' || value === undefined) {
      continue;
    }

    const numericValue = Number(value);
    if (!Number.isFinite(numericValue) || numericValue < range.min || numericValue > range.max) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        path: [fieldName],
        message: `Enter a score in the ${range.label} range for ${EXAM_FAMILY_COPY[data.examFamilyCode].label}.`,
      });
    }
  }
});

type GoalFormData = z.infer<typeof goalSchema>;

const COUNTRIES = TARGET_COUNTRY_OPTIONS.map((country) => ({
  value: country,
  label: country,
}));

const LEGACY_TARGET_COUNTRY_ALIASES: Readonly<Record<string, string>> = {
  australia: 'Australia',
  uk: 'United Kingdom',
  'united kingdom': 'United Kingdom',
  ireland: 'Ireland',
  'new-zealand': 'New Zealand',
  'new zealand': 'New Zealand',
  canada: 'Canada',
  us: 'USA',
  usa: 'USA',
  singapore: 'Other Countries',
  dubai: 'Gulf Countries',
  'dubai / uae': 'Gulf Countries',
  uae: 'Gulf Countries',
  other: 'Other Countries',
};

function normalizeGoalTargetCountry(value: string | null | undefined): string {
  const trimmed = value?.trim() ?? '';
  if (!trimmed) return '';
  if (isTargetCountry(trimmed)) return trimmed;
  return LEGACY_TARGET_COUNTRY_ALIASES[trimmed.toLowerCase()] ?? '';
}

function toNullableScore(value: number | '' | undefined): number | null {
  if (value === '' || value === undefined) {
    return null;
  }

  return Number(value);
}

export default function GoalSetupPage() {
  const router = useRouter();
  const { track } = useAnalytics();
  const [saving, setSaving] = useState(false);
  const [saveError, setSaveError] = useState<string | null>(null);
  const syncProfession = useProfessionSync();
  const { options: professionOptions } = useProfessions();
  const [examFamilyOptions, setExamFamilyOptions] = useState(EXAM_FAMILY_OPTIONS);

  const {
    register,
    handleSubmit,
    control,
    reset,
    watch,
    setValue,
    formState: { errors },
  } = useForm<GoalFormData>({
    // Zod v4 + @hookform/resolvers still ships a loose resolver signature that
    // doesn't line up perfectly with react-hook-form's Resolver<T>. Narrow the
    // cast through `unknown` so we at least pin the target shape, and keep the
    // entire expression typed to Resolver<GoalFormData>.
    resolver: zodResolver(goalSchema) as unknown as Resolver<GoalFormData>,
    defaultValues: {
      examFamilyCode: 'oet',
      profession: '',
      examDate: '',
      examMode: '',
      confidence: '',
      weakSubTests: [],
      studyHoursPerWeek: '',
      targetCountry: '',
    },
  });

  useEffect(() => {
    let cancelled = false;

    (async () => {
      try {
        const [profile, examFamiliesResponse] = await Promise.all([
          fetchUserProfile(),
          fetchExamFamilies().catch(() => null),
        ]);

        if (cancelled) return;

        const remoteOptions = Array.isArray((examFamiliesResponse as { examFamilies?: unknown[] } | null)?.examFamilies)
          ? ((examFamiliesResponse as { examFamilies: Array<Record<string, unknown>> }).examFamilies
              .map((item) => {
                const value = String(item.code ?? '').trim().toLowerCase();
                const label = String(item.label ?? item.code ?? '').trim();
                if (!value || !label) {
                  return null;
                }

                return { value: value as ExamFamilyCode, label };
              })
              .filter((item): item is { value: ExamFamilyCode; label: string } => item !== null && item.value === 'oet'))
          : [];

        if (remoteOptions.length > 0) {
          setExamFamilyOptions(remoteOptions);
        }

        reset({
          examFamilyCode: 'oet',
          ieltsPathway: profile.ieltsPathway ?? undefined,
          // The account's saved profession only: a goal default is never shown as if the learner had chosen it.
          profession: profile.professionId || '',
          examDate: profile.examDate || '',
          examMode: (profile.targetExamMode ?? '') as 'paper' | 'computer' | 'home' | 'unsure' | '',
          confidence: (profile.confidenceLevel ?? '') as 'beginner' | 'intermediate' | 'advanced' | 'unsure' | '',
          targetWriting: profile.targetScores.Writing ?? '',
          targetSpeaking: profile.targetScores.Speaking ?? '',
          targetReading: profile.targetScores.Reading ?? '',
          targetListening: profile.targetScores.Listening ?? '',
          previousAttempts: profile.previousAttempts > 0 ? profile.previousAttempts : '',
          weakSubTests: profile.weakSubTests ?? [],
          studyHoursPerWeek: profile.studyHoursPerWeek > 0 ? profile.studyHoursPerWeek : '',
          targetCountry: normalizeGoalTargetCountry(profile.targetCountry),
        });
      } catch {
        // Leave defaults if profile bootstrap fails.
      }
    })();

    return () => { cancelled = true; };
  }, [reset]);

  const selectedExamFamily = (watch('examFamilyCode') ?? 'oet') as ExamFamilyCode;
  const examFamilyCopy = useMemo(
    () => EXAM_FAMILY_COPY[selectedExamFamily] ?? EXAM_FAMILY_COPY.oet,
    [selectedExamFamily],
  );
  const scoreRange = useMemo(
    () => SCORE_RANGES[selectedExamFamily] ?? SCORE_RANGES.oet,
    [selectedExamFamily],
  );

  // Paper-Based is Medicine and Nursing only (product rule 5 Dec 2026): for any other profession it is not listed, never shown disabled.
  // A Paper value already saved is not sent again (an empty mode leaves the saved goal as it is), so nothing existing is rewritten.
  const selectedProfession = watch('profession');
  const selectedExamMode = watch('examMode');
  const paperOffered = isPaperEligibleProfession(selectedProfession);
  const examModeOptions = useMemo(
    () => (paperOffered ? EXAM_MODE_OPTIONS : EXAM_MODE_OPTIONS.filter((option) => option.value !== 'paper')),
    [paperOffered],
  );
  useEffect(() => {
    if (selectedProfession && !paperOffered && selectedExamMode === 'paper') {
      setValue('examMode', '');
    }
  }, [paperOffered, selectedExamMode, selectedProfession, setValue]);

  const onSubmit = async (data: GoalFormData) => {
    setSaving(true);
    setSaveError(null);
    try {
      const targetScores: Record<SubTest, number | null> = {
        Writing: toNullableScore(data.targetWriting),
        Speaking: toNullableScore(data.targetSpeaking),
        Reading: toNullableScore(data.targetReading),
        Listening: toNullableScore(data.targetListening),
      };

      await updateUserProfile({
        examFamilyCode: data.examFamilyCode as ExamFamilyCode,
        ieltsPathway: data.ieltsPathway,
        profession: data.profession,
        examDate: data.examDate,
        targetScores,
        previousAttempts: data.previousAttempts === '' || data.previousAttempts === undefined ? 0 : Number(data.previousAttempts),
        weakSubTests: (data.weakSubTests ?? []) as SubTest[],
        studyHoursPerWeek: data.studyHoursPerWeek === '' || data.studyHoursPerWeek === undefined ? 10 : Number(data.studyHoursPerWeek),
        targetCountry: data.targetCountry || '',
        targetExamMode: data.examMode || null,
        confidenceLevel: data.confidence || null,
        goalsComplete: true,
      });

      resetExamDateGateCache();
      // Awaited: the page we return to must already know the new profession and exam format.
      await syncProfession();
      if (data.examMode) track('welcome_exam_mode_set', { mode: data.examMode });
      if (data.confidence) track('welcome_confidence_set', { level: data.confidence });
      track('goals_saved', { examFamilyCode: data.examFamilyCode });
      // The exam-date gate passes the page it interrupted as `next`.
      router.push(normalizeAuthNextPath(new URLSearchParams(window.location.search).get('next')) ?? '/');
    } catch (error) {
      setSaveError(error instanceof Error && error.message ? error.message : 'Your goals could not be saved. Please try again.');
    } finally {
      setSaving(false);
    }
  };

  return (
    <>
      <LearnerPageHero
        eyebrow="Goal Setup"
        icon={Target}
        accent="primary"
        title="Set the signals your study plan should follow"
        description="Tell the platform your exam, profession, target country, and weekly commitment so your study-plan pacing stays relevant."
        highlights={[
          { icon: Stethoscope, label: 'Profession', value: professionOptions.find((option) => option.value === watch('profession'))?.label ?? 'Required' },
          { icon: CalendarDays, label: 'Exam date', value: watch('examDate') || 'Not scheduled' },
          { icon: Target, label: 'Target country', value: watch('targetCountry') || 'Required' },
        ]}
      />

      <LearnerSkillSwitcher compact />

      <form onSubmit={handleSubmit(onSubmit)} className="space-y-6">
        <MotionSection delayIndex={0}>
          <Card className="space-y-4">
            <LearnerSurfaceSectionHeader
              title="Exam Focus"
              description="Choose the exam family that should shape score ranges and preparation copy."
            />
            <Select
              label="Exam Family"
              options={examFamilyOptions}
              placeholder="Select exam family..."
              {...register('examFamilyCode')}
              error={errors.examFamilyCode?.message}
            />
            <InlineAlert variant="info">
              Your study plan is built for the OET. IELTS and PTE preparation are not available yet.
            </InlineAlert>
            {selectedExamFamily === 'ielts' && (
              <Select
                label="IELTS Pathway"
                options={[...IELTS_PATHWAY_OPTIONS]}
                placeholder="Select Academic or General Training..."
                {...register('ieltsPathway')}
                error={errors.ieltsPathway?.message}
              />
            )}
            <p className="text-sm text-muted">{examFamilyCopy.helperText}</p>
          </Card>
        </MotionSection>

        <MotionSection delayIndex={1}>
          <Card className="space-y-3">
            <LearnerSurfaceSectionHeader
              title="Profession"
              description="Profession controls the OET context used throughout learner practice."
            />
            <Controller
              name="profession"
              control={control}
              render={({ field }) => (
                <ProfessionSelector
                  value={field.value}
                  onChange={field.onChange}
                />
              )}
            />
            {errors.profession && (
              <p className="text-xs text-danger-strong">{errors.profession.message}</p>
            )}
          </Card>
        </MotionSection>

        <MotionSection delayIndex={2}>
          <Card className="space-y-4">
            <LearnerSurfaceSectionHeader
              title="Exam Details"
              description="These details help prioritize readiness, review timing, and the diagnostic route."
            />
            <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
              <Input
                label="Exam Date"
                type="date"
                {...register('examDate')}
                error={errors.examDate?.message}
              />
              <Select
                label="Target Country"
                options={COUNTRIES}
                placeholder="Select country..."
                {...register('targetCountry')}
                error={errors.targetCountry?.message}
              />
            </div>
            <Input
              label={examFamilyCopy.attemptsLabel}
              type="number"
              min={0}
              max={20}
              placeholder="0"
              {...register('previousAttempts')}
              error={errors.previousAttempts?.message}
            />
          </Card>
        </MotionSection>

        <MotionSection delayIndex={3}>
          <Card className="space-y-4">
            <LearnerSurfaceSectionHeader
              title="Exam mode & confidence"
              description={`${paperOffered ? 'OET runs on paper, on computer, or remotely (OET@Home).' : 'OET runs on computer, or remotely (OET@Home).'} Sharing your target mode and confidence helps us tailor strict-mock guidance and pacing.`}
            />
            <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
              <Select
                label="Target test mode"
                options={examModeOptions}
                placeholder="Select a mode..."
                {...register('examMode')}
                error={errors.examMode?.message}
              />
              <Select
                label="Current confidence"
                options={CONFIDENCE_OPTIONS}
                placeholder="Select your level..."
                {...register('confidence')}
                error={errors.confidence?.message}
              />
            </div>
          </Card>
        </MotionSection>

        <MotionSection delayIndex={4}>
          <Card className="space-y-4">
            <LearnerSurfaceSectionHeader
              title="Target Scores (optional)"
              description={examFamilyCopy.scoreHint + ' Leave blank if you are not ready to set a target yet.'}
            />
            <div className="grid grid-cols-2 gap-4 sm:grid-cols-4">
              {SUB_TESTS.map((subTest) => (
                <Input
                  key={subTest}
                  label={subTest}
                  type="number"
                  min={scoreRange.min}
                  max={scoreRange.max}
                  placeholder={examFamilyCopy.scorePlaceholder}
                  {...register(`target${subTest}` as keyof GoalFormData)}
                  error={
                    subTest === 'Writing'
                      ? errors.targetWriting?.message
                      : subTest === 'Speaking'
                        ? errors.targetSpeaking?.message
                        : subTest === 'Reading'
                          ? errors.targetReading?.message
                          : errors.targetListening?.message
                  }
                />
              ))}
            </div>
          </Card>
        </MotionSection>

        <MotionSection delayIndex={5}>
          <Card className="space-y-3">
            <LearnerSurfaceSectionHeader
              title="Which sub-tests feel hardest?"
              description="This helps surface practice recommendations before enough scored evidence exists."
            />
            <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
              {SUB_TESTS.map((subTest) => (
                <Checkbox
                  key={subTest}
                  label={subTest}
                  value={subTest}
                  {...register('weakSubTests')}
                />
              ))}
            </div>
          </Card>
        </MotionSection>

        <MotionSection delayIndex={5}>
          <Card className="space-y-3">
            <LearnerSurfaceSectionHeader
              title="Study Commitment"
              description="Weekly study hours pace the study plan so recommendations stay realistic."
            />
            <Input
              label={examFamilyCopy.studyLabel}
              type="number"
              min={1}
              max={60}
              placeholder="e.g. 10"
              hint="This helps us pace your study plan."
              {...register('studyHoursPerWeek')}
              error={errors.studyHoursPerWeek?.message}
            />
          </Card>
        </MotionSection>

        <MotionSection delayIndex={5}>
          <Card className="flex flex-col gap-4 border-primary/20 bg-primary/5 sm:flex-row sm:items-center sm:justify-between">
            <div className="min-w-0">
              <p className="text-sm font-bold text-navy">Ready to turn goals into evidence?</p>
              <p className="mt-1 text-sm text-muted">Saving sends you to the diagnostic flow so your plan can start with a baseline.</p>
            </div>
            {saveError ? <InlineAlert variant="error">{saveError}</InlineAlert> : null}
            <Button type="submit" variant="primary" loading={saving} fullWidth className="sm:w-auto">
              <Save className="h-4 w-4" aria-hidden="true" />
              Save & Continue to Diagnostic
              <ArrowRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
            </Button>
          </Card>
        </MotionSection>
      </form>
    </>
  );
}
