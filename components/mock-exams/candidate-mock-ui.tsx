'use client';

import { RadioGroup } from '@/components/ui/form-controls';
import { isApiError } from '@/lib/api/client';
import type {
  MockExamBalance,
  MockExamEntitlementKind,
  MockExamPolicy,
  MockExamSectionState,
  MockExamSittingState,
  MockExamSpeakingRoute,
  MockExamWritingRoute,
} from '@/lib/api/mock-exams';

export const ACTIVE_SITTING_STATES: MockExamSittingState[] = ['selected', 'in_progress', 'awaiting_speaking', 'awaiting_results'];

export const SITTING_STATE_LABEL: Record<MockExamSittingState, string> = {
  selected: 'Not started',
  in_progress: 'In progress',
  awaiting_speaking: 'Speaking to complete',
  awaiting_results: 'Awaiting results',
  published: 'Results ready',
  incomplete: 'Incomplete',
  invalidated: 'Closed',
  cancelled: 'Cancelled',
};

export const SECTION_STATE_LABEL: Record<MockExamSectionState, string> = {
  locked: 'Not open yet',
  ready: 'Ready',
  in_progress: 'In progress',
  assessing: 'Being assessed',
  scored: 'Scored',
  forfeited: 'Forfeited',
  not_completed: 'Not completed',
};

export const COMPONENT_LABEL: Record<string, string> = {
  listening: 'Listening',
  reading: 'Reading',
  writing: 'Writing',
  speaking: 'Speaking',
};

export const ROUTE_LABEL: Record<string, string> = {
  standard: 'Standard assessment',
  personal: 'Personal assessment by Dr Ahmed Hesham',
  virtual: 'Live Virtual Patient',
  mentor: 'Real Speaking Mentor',
};

export const BALANCE_LABEL: Record<MockExamEntitlementKind, string> = {
  full_mock: 'Full Mocks',
  writing_personal: 'Personal Writing upgrades',
  speaking_mentor: 'Real Speaking Mentor upgrades',
};

export function errorText(err: unknown, fallback: string): string {
  return isApiError(err) ? err.userMessage || err.message || fallback : fallback;
}

export function heldCount(balances: MockExamBalance[] | undefined, kind: MockExamEntitlementKind): number {
  return balances?.find((b) => b.kind === kind)?.available ?? 0;
}

function duration(minutes: number): string {
  if (minutes >= 60 && minutes % 60 === 0) return `${minutes / 60} ${minutes === 60 ? 'hour' : 'hours'}`;
  return `${minutes} minutes`;
}

/** The two route choices of a Full Mock (owner brief: Writing Standard/Personal, Speaking Live Virtual Patient/Real Speaking Mentor). */
export function CandidateRoutePicker({
  policy,
  balances,
  writingRoute,
  speakingRoute,
  onWritingChange,
  onSpeakingChange,
}: {
  policy: MockExamPolicy;
  balances: MockExamBalance[] | undefined;
  writingRoute: MockExamWritingRoute;
  speakingRoute: MockExamSpeakingRoute;
  onWritingChange: (route: MockExamWritingRoute) => void;
  onSpeakingChange: (route: MockExamSpeakingRoute) => void;
}) {
  const personal = heldCount(balances, 'writing_personal');
  const mentor = heldCount(balances, 'speaking_mentor');
  return (
    <div className="grid gap-4 md:grid-cols-2">
      <RadioGroup
        name="mock-writing-route"
        label="Writing"
        value={writingRoute}
        onChange={(value) => onWritingChange(value as MockExamWritingRoute)}
        options={[
          { value: 'standard', label: 'Standard', description: `Your Writing Assessment Score within ${duration(policy.sla.standardWritingMinutes)} of submitting.` },
          {
            value: 'personal',
            label: 'Personal (Dr Ahmed Hesham)',
            description: `Assessed by Dr Ahmed Hesham within ${duration(policy.sla.personalWritingHours * 60)} of submitting, with written and voice feedback; it does not wait for Speaking. Uses one Personal Writing upgrade (you hold ${personal}).`,
          },
        ]}
      />
      <RadioGroup
        name="mock-speaking-route"
        label="Speaking"
        value={speakingRoute}
        onChange={(value) => onSpeakingChange(value as MockExamSpeakingRoute)}
        options={[
          { value: 'virtual', label: 'Live Virtual Patient', description: `Straight after the written exam; your Speaking Assessment Score within ${duration(policy.sla.virtualSpeakingMinutes)} of finishing.` },
          {
            value: 'mentor',
            label: 'Real Speaking Mentor',
            description: `A booked appointment on Zoom; your score within ${duration(policy.sla.mentorSpeakingMinutes)} of the appointment ending. Your Listening and Reading scores appear as soon as the written exam is submitted. Uses one Real Speaking Mentor upgrade (you hold ${mentor}).`,
          },
        ]}
      />
    </div>
  );
}
