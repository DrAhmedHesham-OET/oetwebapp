'use client';

import { useEffect, useMemo, useState } from 'react';
import { Checkbox, Select } from '@/components/ui/form-controls';
import type { AdminBillingPlan } from '@/lib/types/admin';
import {
  adminExamModeOptionsFor,
  adminPaperGrantAllowed,
  buildPlanPickerOptions,
  type AdminExamMode,
} from '@/lib/billing/admin-plan-picker';
import { fetchAdminExamFormat, type AdminExamFormat } from '@/lib/api/admin-exam-format';

interface AdminPlanPickerProps {
  plans: AdminBillingPlan[];
  /** Selected plan code ('' = none). */
  value: string;
  onChange: (planCode: string) => void;
  /** The learner's registered profession. `undefined` = unknown to the caller: every profession's courses are listed. */
  learnerProfessionId?: string | null;
  label?: string;
  id?: string;
  disabled?: boolean;
}

/**
 * The single plan selector for every admin grant entry point (Packages, Add User, Quick Grant, Billing manual
 * subscription). Ordering, grouping, labels and the retired / Nursing / archived filters live in
 * `lib/billing/admin-plan-picker.ts`; this component only renders them and owns the "Show all professions" switch.
 */
export function AdminPlanPicker({
  plans,
  value,
  onChange,
  learnerProfessionId,
  label = 'Plan',
  id,
  disabled,
}: AdminPlanPickerProps) {
  const [showAll, setShowAll] = useState(false);
  const { options, hiddenOtherProfessions } = useMemo(
    () => buildPlanPickerOptions(plans, { learnerProfessionId, showAllProfessions: showAll }),
    [plans, learnerProfessionId, showAll],
  );

  return (
    <div className="space-y-2">
      <Select
        id={id}
        label={label}
        value={value}
        onChange={(event) => onChange(event.target.value)}
        options={[{ value: '', label: 'Select a plan...' }, ...options]}
        disabled={disabled}
      />
      {learnerProfessionId !== undefined && (showAll || hiddenOtherProfessions > 0) ? (
        <Checkbox
          label={
            showAll
              ? 'Showing every profession. Granting another profession’s course is audited as a profession override.'
              : `Show all professions (${hiddenOtherProfessions} more plans for other professions)`
          }
          checked={showAll}
          onChange={(event) => {
            const next = event.target.checked;
            setShowAll(next);
            if (!next && value && !buildPlanPickerOptions(plans, { learnerProfessionId }).options.some((o) => o.value === value)) {
              onChange('');
            }
          }}
          disabled={disabled}
        />
      ) : null}
    </div>
  );
}

interface AdminExamModeSelectProps {
  value: AdminExamMode | '';
  onChange: (mode: AdminExamMode | '') => void;
  /**
   * The learner's registered profession. Paper-Based is offered only for Medicine and Nursing (product rule 5 Dec 2026), so for any
   * other profession the option is not listed at all. `undefined` = unknown to the caller: both modes are listed, the server decides.
   */
  learnerProfessionId?: string | null;
  /** A saved learner: the field also reads the profession and the CURRENT format from the server and shows them. */
  userId?: string;
  /** True when the chosen plan grants website Listening / Reading exams: the format must then be stated, never defaulted or guessed. */
  required?: boolean;
  id?: string;
  disabled?: boolean;
}

/**
 * Exam Format on a package booking or grant (owner change request 5 Dec 2026). Separate from the exam TYPE (OET, IELTS, PTE). Shows the
 * learner's profession and current format; the choice is saved as the learner's format the moment the booking or grant is saved, with no
 * separate visit to their profile. Left blank it keeps the current format.
 */
export function AdminExamModeSelect({ value, onChange, learnerProfessionId, userId, required = false, id, disabled }: AdminExamModeSelectProps) {
  const [learner, setLearner] = useState<AdminExamFormat | null>(null);
  useEffect(() => {
    if (!userId) {
      setLearner(null);
      return;
    }
    let cancelled = false;
    // Debounced: the Billing form types the learner ID by hand.
    const timer = setTimeout(() => {
      fetchAdminExamFormat(userId)
        .then((next) => !cancelled && setLearner(next))
        .catch(() => !cancelled && setLearner(null));
    }, 350);
    return () => {
      cancelled = true;
      clearTimeout(timer);
    };
  }, [userId]);

  // The server's own reading of the learner wins over what the caller passed.
  const professionId = learner ? (learner.professionId ?? '') : learnerProfessionId;
  const paperAllowed = adminPaperGrantAllowed(professionId);
  // A Paper pick made before the profession changed to a Computer-Based-only one is dropped, never submitted.
  useEffect(() => {
    if (!paperAllowed && value === 'paper') onChange('');
  }, [paperAllowed, value, onChange]);

  const professionLabel = learner?.professionLabel ?? (learnerProfessionId?.trim() || null);
  const currentLabel = learner?.currentFormatLabel ?? null;
  return (
    <div className="space-y-1">
      {professionLabel || currentLabel ? (
        <p className="text-xs text-muted">
          {professionLabel ? <>Registered profession: <strong className="text-navy">{professionLabel}</strong></> : null}
          {professionLabel && currentLabel ? ' · ' : null}
          {currentLabel ? <>Current exam format: <strong className="text-navy">{currentLabel}</strong></> : null}
        </p>
      ) : null}
      <Select
        id={id}
        label="Exam Format"
        value={paperAllowed || value !== 'paper' ? value : ''}
        onChange={(event) => onChange(event.target.value as AdminExamMode | '')}
        options={[
          { value: '', label: required ? 'Choose the exam format...' : `Keep the current format${currentLabel ? ` (${currentLabel})` : ''}` },
          ...adminExamModeOptionsFor(professionId),
        ]}
        hint={
          (required ? 'Required for this bundle. ' : '') +
          (paperAllowed
            ? 'Computer-Based receives all entitled website practice; Paper-Based receives website Writing and Speaking but not the extra Listening and Reading exams. Applied as soon as this is saved. Separate from the exam type (OET, IELTS or PTE).'
            : 'This learner’s profession is Computer-Based only (Paper-Based is for Medicine and Nursing), so the package is granted with all entitled website practice.')
        }
        disabled={disabled}
      />
    </div>
  );
}
