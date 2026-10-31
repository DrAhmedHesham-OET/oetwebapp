'use client';

import { useMemo, useState } from 'react';
import { Checkbox, Select } from '@/components/ui/form-controls';
import type { AdminBillingPlan } from '@/lib/types/admin';
import {
  ADMIN_EXAM_MODE_OPTIONS,
  buildPlanPickerOptions,
  type AdminExamMode,
} from '@/lib/billing/admin-plan-picker';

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
  id?: string;
  disabled?: boolean;
}

/** Required for any bundle that grants website Listening / Reading exams: the mode is never defaulted or guessed. */
export function AdminExamModeSelect({ value, onChange, id, disabled }: AdminExamModeSelectProps) {
  return (
    <Select
      id={id}
      label="Candidate exam mode"
      value={value}
      onChange={(event) => onChange(event.target.value as AdminExamMode | '')}
      options={[{ value: '', label: 'Choose the exam mode...' }, ...ADMIN_EXAM_MODE_OPTIONS]}
      hint="Required for this bundle. Computer-Based receives all entitled website practice; Paper-Based receives website Writing and Speaking but not the extra Listening and Reading exams."
      disabled={disabled}
    />
  );
}
