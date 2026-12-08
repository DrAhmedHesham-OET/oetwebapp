import { apiRequest, type ApiRecord } from './client';
import { minutesToLabel, toSubTest } from './task-mappers';
import { normalizeAppRoute } from './route-normalizer';
import { type StudyPlanTask } from '../mock-data';
import type { DailyLearningStreak, PerformanceStatus, WeeklyRecommendation } from './performance';

/**
 * Study plan tasks + swap.
 * Extracted verbatim from `lib/api.ts`; re-exported there.
 */
export async function fetchStudyPlan(): Promise<StudyPlanTask[]> {
  const plan = await apiRequest<ApiRecord>('/v1/study-plan');
  return (plan.items ?? []).map(toStudyPlanTask);
}

/**
 * What the candidate has really done in one OET subtest, counted from recorded attempts and released results. Attempted,
 * completed, graded, pending and failed are different things; an opened page or a spent credit is never progress.
 */
export interface StudyPlanSubtestProgress {
  subtest: 'listening' | 'reading' | 'writing' | 'speaking';
  label: string;
  attempted: number;
  completed: number;
  graded: number;
  pending: number;
  failed: number;
  /** Scaled 0-500; null when the subtest has no valid scored result (never 0). */
  latestScore: number | null;
  latestDisplay: string | null;
  latestAt: string | null;
  previousScore: number | null;
  previousDisplay: string | null;
  trend: 'improving' | 'steady' | 'declining' | 'not_enough_data';
  targetScore: number | null;
  weakAreas: string[];
  source: string;
  /** Evidence status against the learner's own Goals target. */
  status: PerformanceStatus;
  statusLabel: string;
  bestScore: number | null;
  bestDisplay: string | null;
}

/**
 * The one factual summary (saved goal, plan state, verified four-subtest progress) read by the dashboard section, the
 * Study Plan page and Sami. `state` is `not_set_up` (no goal yet), `plan_pending` (goal saved, plan not built yet) or `ready`.
 */
export interface StudyPlanSummary {
  state: 'not_set_up' | 'plan_pending' | 'ready';
  hasGoals: boolean;
  hasPlan: boolean;
  examDate: string | null;
  daysToExam: number | null;
  studyHoursPerWeek: number | null;
  planItemsTotal: number;
  planItemsCompleted: number;
  planItemsPending: number;
  ctaLabel: string;
  ctaHref: string;
  progress: StudyPlanSubtestProgress[];
  generatedAt: string;
  weeklyRecommendation: WeeklyRecommendation;
  streak: DailyLearningStreak;
}

export async function fetchStudyPlanSummary(): Promise<StudyPlanSummary> {
  return apiRequest<StudyPlanSummary>('/v1/study-plan/summary');
}

/**
 * F-076 (G04) — the final-24-hours mode. `examDate` is null unless the learner's
 * date is CONFIRMED (a placeholder written at onboarding is refused, so the
 * countdown never invents a deadline); `daysRemaining` is then null too.
 */
export interface StudyPlanFinalDayDrill {
  pattern: string;
  category: string;
  subtest: string;
  evidenceCount: number;
  masteryScore: number;
  dueForReview: boolean;
  route: string;
}

export interface StudyPlanFinalDay {
  examDate: string | null;
  daysRemaining: number | null;
  examDateConfirmed: boolean;
  examDateSource: string;
  isFinalDay: boolean;
  isFinalWeek: boolean;
  drills: StudyPlanFinalDayDrill[];
  note: string;
}

/**
 * Optional upgrades, shown apart from the plan and never as a task (management review 8 Dec 2026): Reading or Listening
 * papers the learner's current access does not include. `kind` is `subtest` for the sub-test note, `task` for a planned
 * paper that is still locked.
 */
export interface StudyPlanOptionalUpgrade {
  subtest: string;
  kind: 'subtest' | 'task';
  title: string;
  description: string;
  route: string;
}

/**
 * One request for both the plan and the final-day block: the countdown and the
 * last-minute drills come from the same payload, so the page never renders a
 * plan without its countdown.
 */
export async function fetchStudyPlanSnapshot(): Promise<{
  tasks: StudyPlanTask[];
  finalDay: StudyPlanFinalDay | null;
  building: boolean;
  optionalUpgrades: StudyPlanOptionalUpgrade[];
}> {
  const plan = await apiRequest<ApiRecord>('/v1/study-plan');
  return {
    tasks: (plan.items ?? []).map(toStudyPlanTask),
    finalDay: (plan.finalDay as StudyPlanFinalDay | null) ?? null,
    optionalUpgrades: Array.isArray(plan.optionalUpgrades) ? (plan.optionalUpgrades as StudyPlanOptionalUpgrade[]) : [],
    // The plan is being built (or rebuilt) in the background right now.
    building: plan.state === 'queued' || plan.state === 'processing',
  };
}

function toStudyPlanTask(item: ApiRecord): StudyPlanTask {
  return {
    id: item.itemId,
    title: item.title,
    subTest: toSubTest(item.subtest),
    duration: minutesToLabel(item.durationMinutes),
    rationale: item.rationale,
    dueDate: item.dueDate,
    status: item.status,
    section: item.section,
    contentId: item.contentId ?? undefined,
    type: item.itemType ?? undefined,
    route: typeof item.route === 'string' ? normalizeAppRoute(item.route) : undefined,
  };
}

export interface StudyPlanTaskUpdate extends Partial<StudyPlanTask> {
  feedbackRating?: number;
  actualMinutesSpent?: number;
}

export async function updateStudyPlanTask(taskId: string, updates: StudyPlanTaskUpdate): Promise<StudyPlanTask> {
  let result: ApiRecord;
  if (updates.status === 'completed') {
    const body: Record<string, unknown> = {};
    if (updates.feedbackRating !== undefined) body.feedbackRating = updates.feedbackRating;
    if (updates.actualMinutesSpent !== undefined) body.actualMinutesSpent = updates.actualMinutesSpent;
    result = await apiRequest(`/v1/study-plan/items/${taskId}/complete`, {
      method: 'POST',
      body: Object.keys(body).length > 0 ? JSON.stringify(body) : undefined,
    });
  } else if (updates.status === 'not_started') {
    result = await apiRequest(`/v1/study-plan/items/${taskId}/reset`, { method: 'POST' });
  } else if (updates.dueDate) {
    result = await apiRequest(`/v1/study-plan/items/${taskId}/reschedule`, { method: 'POST', body: JSON.stringify({ dueDate: updates.dueDate ?? null }) });
  } else {
    result = await apiRequest(`/v1/study-plan/items/${taskId}/skip`, { method: 'POST' });
  }

  return {
    id: result.itemId,
    title: result.title,
    subTest: toSubTest(result.subtest),
    duration: minutesToLabel(result.durationMinutes),
    rationale: result.rationale,
    dueDate: result.dueDate,
    status: result.status,
    section: result.section,
    contentId: result.contentId ?? undefined,
    type: result.itemType ?? undefined,
    route: typeof result.route === 'string' ? result.route : undefined,
  };
}

export interface StudyPlanSwapCandidate {
  contentId: string | null;
  title: string;
  route: string;
  durationMinutes: number;
}

export async function fetchStudyPlanSwapCandidates(taskId: string): Promise<StudyPlanSwapCandidate[]> {
  const result = await apiRequest<ApiRecord>(`/v1/study-plan/items/${taskId}/swap`, {
    method: 'POST',
    body: JSON.stringify({}),
  });
  const candidates = (result.candidates as ApiRecord[] | undefined) ?? [];
  return candidates.map((c) => ({
    contentId: (c.contentId as string | null) ?? null,
    title: String(c.title ?? ''),
    route: String(c.route ?? ''),
    durationMinutes: Number(c.durationMinutes ?? 0),
  }));
}

export async function applyStudyPlanSwap(taskId: string, replacementContentId: string): Promise<StudyPlanTask> {
  const result = await apiRequest<ApiRecord>(`/v1/study-plan/items/${taskId}/swap`, {
    method: 'POST',
    body: JSON.stringify({ replacementContentId }),
  });
  return {
    id: result.itemId,
    title: result.title,
    subTest: toSubTest(result.subtest),
    duration: minutesToLabel(result.durationMinutes),
    rationale: result.rationale,
    dueDate: result.dueDate,
    status: result.status,
    section: result.section,
    contentId: result.contentId ?? undefined,
    type: result.itemType ?? undefined,
    route: typeof result.route === 'string' ? result.route : undefined,
  };
}

// `fetchWritingTask` is retained: it is still used by `submitWritingTask` below
// to resolve the task title after a submit. The V1 `fetchWritingTasks` (list),
// `fetchWritingChecklist`, and `submitWritingDraft` were removed with the
// retired /writing/library and /writing/player surfaces.
