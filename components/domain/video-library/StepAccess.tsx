'use client';

/**
 * Video wizard — step 4: access & scheduling.
 * Free vs Premium tier, target professions (all or a subset), featured flag,
 * manual sort order and an optional scheduled publish time (must be in the
 * future).
 */

import { useCallback, useState } from 'react';
import { Checkbox, CheckboxGroup, Input, RadioGroup } from '@/components/ui/form-controls';
import { InlineAlert } from '@/components/ui/alert';
import { useAdminWizard } from '@/components/domain/wizard/useAdminWizard';
import { useStepRegistration } from '@/lib/wizard/use-step-registration';
import { COURSE_PROFESSIONS } from '@/lib/course-content-matrix';
import {
  adminPatchVideo,
  type AdminVideoDetail,
  type VideoAccessTier,
  type VideoLanguage,
} from '@/lib/api/video-library';

type LanguageChoice = VideoLanguage | 'unset';

/** The eight Modified Allied Health libraries: [scope, profession id, label]. Mirrors VideoVisibilityScopes.AlliedLibraryScopes. */
const ALLIED_LIBRARIES: Array<[string, string, string]> = [
  ['FULL_DENTISTRY', 'dentistry', 'Dentistry'],
  ['FULL_DIETETICS', 'dietetics', 'Dietetics'],
  ['FULL_OCCUPATIONAL_THERAPY', 'occupational-therapy', 'Occupational Therapy'],
  ['FULL_OPTOMETRY', 'optometry', 'Optometry'],
  ['FULL_PODIATRY', 'podiatry', 'Podiatry'],
  ['FULL_RADIOGRAPHY', 'radiography', 'Radiography'],
  ['FULL_SPEECH_PATHOLOGY', 'speech-pathology', 'Speech Pathology'],
  ['FULL_VETERINARY', 'veterinary', 'Veterinary Science'],
];

/** Writing/Speaking videos must target exactly one isolated scope (spec §6b). SHARED is not offered. */
const WS_SCOPE_OPTIONS = [
  { value: 'FULL_MEDICINE', label: 'Medicine: Full Course', description: 'Writing/Speaking visible to Medicine Full Course only.' },
  { value: 'FULL_NURSING', label: 'Nursing: Full Course', description: 'Visible to Nursing Full Course only (G8).' },
  { value: 'FULL_NURSING_G9', label: 'Nursing: G9 batch', description: 'Visible to the New Nursing Course - G9 only. File it in a Nursing G9 folder.' },
  { value: 'FULL_PHARMACY', label: 'Pharmacy: Full Course', description: 'Visible to Pharmacy Full Course only.' },
  { value: 'FULL_PHYSIOTHERAPY', label: 'Physiotherapy: own library', description: 'Visible to Physiotherapy learners only. Medicine videos reach Physiotherapy through Admin → Video library → Libraries, not through this choice.' },
  ...ALLIED_LIBRARIES.map(([value, , label]) => ({
    value,
    label: `${label}: own library`,
    description: `Visible to ${label} learners only. Medicine videos reach ${label} through Admin → Video library → Libraries, not through this choice.`,
  })),
  { value: 'CRASH', label: 'Crash / Fast-Track', description: 'Visible to Crash / Fast-Track packages only.' },
];

/** Listening/Reading are shared by default; an admin may upload one for the G9 Nursing batch alone. */
const LR_SCOPE_OPTIONS = [
  { value: 'SHARED', label: 'Shared', description: 'Visible to every Full Course and Crash learner across all professions, G9 included.' },
  { value: 'FULL_NURSING_G9', label: 'Nursing: G9 batch only', description: 'Visible to the New Nursing Course - G9 only.' },
];

/** ISO string → value for a `datetime-local` input (local time, minute precision). */
function toDatetimeLocal(iso: string | null): string {
  if (!iso) return '';
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '';
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

export function StepAccess() {
  const wizard = useAdminWizard<AdminVideoDetail>();
  const video = wizard.entity;

  const [accessTier, setAccessTier] = useState<VideoAccessTier>(video.accessTier ?? 'free');
  const [language, setLanguage] = useState<LanguageChoice>(video.language ?? 'unset');
  const [arabicTargets, setArabicTargets] = useState<string[]>(
    video.targetProfessionIds.filter((id) => COURSE_PROFESSIONS.some((p) => p.id === id)),
  );
  const [isFeatured, setIsFeatured] = useState(Boolean(video.isFeatured));
  const [sortOrder, setSortOrder] = useState(String(video.sortOrder ?? 0));
  const [publishAt, setPublishAt] = useState(toDatetimeLocal(video.publishAt));
  const [error, setError] = useState<string | null>(null);

  const isArabicProfessionSpecific = language === 'ar' && (video.subtestCode === 'writing' || video.subtestCode === 'speaking');
  const isWritingSpeaking = video.subtestCode === 'writing' || video.subtestCode === 'speaking';
  const isListeningReading = video.subtestCode === 'listening' || video.subtestCode === 'reading';
  const [visibilityScope, setVisibilityScope] = useState<string>(
    isWritingSpeaking ? (video.visibilityScope ?? '') : (video.visibilityScope || 'SHARED'),
  );
  const canAdvance = (accessTier === 'free' || accessTier === 'premium') && language !== 'unset' && Boolean(video.subtestCode)
    && (!isArabicProfessionSpecific || arabicTargets.length > 0)
    && (!isWritingSpeaking || WS_SCOPE_OPTIONS.some((o) => o.value === visibilityScope));

  const submit = useCallback(async () => {
    let publishAtIso: string | null = null;
    if (publishAt) {
      const scheduled = new Date(publishAt);
      if (Number.isNaN(scheduled.getTime())) {
        setError('The scheduled publish time is not a valid date.');
        throw new Error('invalid');
      }
      if (scheduled.getTime() <= Date.now()) {
        setError('The scheduled publish time must be in the future.');
        throw new Error('invalid');
      }
      publishAtIso = scheduled.toISOString();
    }
    setError(null);
    if (language === 'unset' || !video.subtestCode) {
      setError('Choose a language and a subtest before saving access.');
      throw new Error('invalid');
    }
    if (isArabicProfessionSpecific && arabicTargets.length === 0) {
      setError('Select at least one profession for this Arabic Writing/Speaking video.');
      throw new Error('invalid');
    }
    if (isWritingSpeaking && !WS_SCOPE_OPTIONS.some((o) => o.value === visibilityScope)) {
      setError('Choose a visibility target (Medicine, Nursing, Nursing G9, Pharmacy, Physiotherapy, an allied-health library, or Crash) for this Writing/Speaking video.');
      throw new Error('invalid');
    }
    // A G9 Writing/Speaking video is a Nursing video, and a Physiotherapy or allied-health library one a video of that profession, even when it is
    // not an Arabic, profession-picked one.
    const libraryProfession = visibilityScope === 'FULL_PHYSIOTHERAPY'
      ? 'physiotherapy'
      : ALLIED_LIBRARIES.find(([scope]) => scope === visibilityScope)?.[1];
    const targetProfessionIds = isWritingSpeaking && libraryProfession
      ? [libraryProfession]
      : isArabicProfessionSpecific
        ? arabicTargets
        : isWritingSpeaking && visibilityScope === 'FULL_NURSING_G9' ? ['nursing'] : [];
    await adminPatchVideo(video.videoId, {
      accessTier,
      language,
      targetProfessionIds,
      isFeatured,
      sortOrder: Number(sortOrder) || 0,
      publishAt: publishAtIso,
      visibilityScope: isWritingSpeaking || isListeningReading ? visibilityScope : 'SHARED',
    });
    await wizard.refresh();
  }, [video.videoId, video.subtestCode, accessTier, language, isArabicProfessionSpecific, arabicTargets, isFeatured, sortOrder, publishAt, visibilityScope, isWritingSpeaking, isListeningReading, wizard]);

  useStepRegistration('access', { canAdvance, submit });

  return (
    <div className="space-y-5">
      <header className="space-y-1">
        <h2 className="text-lg font-bold text-navy">Access</h2>
        <p className="text-sm text-muted">Who can watch this video and where it surfaces.</p>
      </header>

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

      <RadioGroup
        name="access-tier"
        label="Access tier"
        value={accessTier}
        onChange={(value) => setAccessTier(value as VideoAccessTier)}
        options={[
          { value: 'free', label: 'Free', description: 'Every signed-in learner can watch.' },
          { value: 'premium', label: 'Premium', description: 'Requires an active subscription/entitlement.' },
        ]}
      />

      <RadioGroup
        name="video-language"
        label="Instruction language"
        value={language}
        onChange={(value) => setLanguage(value as LanguageChoice)}
        options={[
          { value: 'en', label: 'English', description: 'Shown under the English filter (shared across professions).' },
          { value: 'ar', label: 'Arabic', description: 'Shown under the Arabic filter.' },
          { value: 'unset', label: 'Unspecified', description: 'No language tag. Appears regardless of the learner filter.' },
        ]}
      />

      {isArabicProfessionSpecific ? (
        <CheckboxGroup
          label="Professions"
          values={arabicTargets}
          onChange={setArabicTargets}
          error={arabicTargets.length === 0 ? 'Select at least one profession.' : undefined}
          options={COURSE_PROFESSIONS.map((p) => ({ value: p.id, label: p.label }))}
        />
      ) : (
        <InlineAlert variant="info">This language and subtest are shared automatically. Profession targets cannot drift.</InlineAlert>
      )}

      {isWritingSpeaking ? (
        <RadioGroup
          name="visibility-scope"
          label="Video access scope"
          value={visibilityScope}
          onChange={setVisibilityScope}
          options={WS_SCOPE_OPTIONS}
          error={WS_SCOPE_OPTIONS.some((o) => o.value === visibilityScope) ? undefined : 'Choose exactly one target.'}
        />
      ) : isListeningReading ? (
        <RadioGroup
          name="visibility-scope"
          label="Video access scope"
          value={visibilityScope}
          onChange={setVisibilityScope}
          options={LR_SCOPE_OPTIONS}
        />
      ) : (
        <InlineAlert variant="info">
          Basic English videos are shared automatically (SHARED) and visible to every Basic English Course learner.
        </InlineAlert>
      )}

      <div className="grid gap-4 md:grid-cols-2">
        <Checkbox
          label="Featured (pinned to the top of the learner library)"
          checked={isFeatured}
          onChange={(e) => setIsFeatured(e.target.checked)}
        />
        <Input
          label="Sort order"
          type="number"
          value={sortOrder}
          onChange={(e) => setSortOrder(e.target.value)}
          hint="Lower numbers surface first within a category."
        />
      </div>

      <Input
        label="Scheduled publish time (optional)"
        type="datetime-local"
        value={publishAt}
        onChange={(e) => setPublishAt(e.target.value)}
        hint="Leave empty to publish manually from the Review step. Must be in the future."
      />
    </div>
  );
}
