import { apiRequest } from './client';

/**
 * The one performance picture (per-sub-test results, evidence status, Daily Learning Streak, weekly recommendation).
 * Dashboard summary, Progress, Readiness, the Study Plan summary and Sami all read the same server object, so they never
 * disagree. Nothing here is estimated: a sub-test with no valid scored result has `latest: null`, never a score of 0.
 */
export type PerformanceStatus = 'target_met' | 'below_target' | 'insufficient_evidence' | 'no_target';
export type PerformanceSubtest = 'listening' | 'reading' | 'writing' | 'speaking';

export interface PerformanceResult {
  id: string;
  title: string;
  at: string;
  /** Scaled 0-500; always a real, valid score. */
  score: number;
  display: string;
  grade: string | null;
  /** Raw marks for a Listening / Reading paper ("30/42"), or the Writing criteria score. */
  detail: string | null;
  /** "Provisional" for an estimated Speaking score. */
  note: string | null;
  href: string;
  lowConfidence: boolean;
}

/** A Part A / B / C practice with its OWN raw denominator; never converted to a 0-500 result. */
export interface PartPracticeResult {
  id: string;
  title: string;
  at: string;
  raw: number;
  max: number;
  display: string;
  href: string;
}

export interface PartPracticeSummary {
  part: string;
  label: string;
  completed: number;
  recent: PartPracticeResult[];
}

export interface SubtestPerformance {
  subtest: PerformanceSubtest;
  label: string;
  started: number;
  completed: number;
  scored: number;
  pending: number;
  failed: number;
  /** Newest first, at most five valid results. */
  recent: PerformanceResult[];
  latest: PerformanceResult | null;
  best: PerformanceResult | null;
  /** The learner's own Goals target (0-500); null when none is saved. There is no default target. */
  target: number | null;
  status: PerformanceStatus;
  statusLabel: string;
  trend: 'improving' | 'steady' | 'declining' | 'not_enough_data';
  provisional: boolean;
  parts: PartPracticeSummary[];
  weakAreas: string[];
  source: string;
  practiceHref: string;
}

export interface ReadinessSummary {
  status: PerformanceStatus;
  statusLabel: string;
  headline: string;
  evidencedCount: number;
  targetMetCount: number;
  belowTargetCount: number;
  insufficientCount: number;
  noTargetCount: number;
  weakestSubtest: string | null;
}

export interface WeeklyAllocation {
  subtest: string;
  label: string;
  hours: number;
  reason: string;
}

export interface WeeklyRecommendation {
  basis: 'evidence' | 'provisional' | 'needs_availability';
  basisLabel: string;
  hoursPerWeek: number | null;
  availabilityHours: number | null;
  weeksToExam: number | null;
  allocation: WeeklyAllocation[];
  rationale: string;
}

export interface StreakDay {
  date: string;
  active: boolean;
}

/** The ONE Daily Learning Streak, derived from recorded study in the learner's own time zone. */
export interface DailyLearningStreak {
  current: number;
  longest: number;
  activeToday: boolean;
  lastActiveDate: string | null;
  today: string;
  timeZone: string;
  freezesAvailable: number;
  last7Days: StreakDay[];
}

export interface LearnerPerformance {
  subtests: SubtestPerformance[];
  readiness: ReadinessSummary;
  streak: DailyLearningStreak;
  weeklyRecommendation: WeeklyRecommendation;
  examDate: string | null;
  daysToExam: number | null;
  examDateConfirmed: boolean;
  generatedAt: string;
}

/** The browser's IANA zone. Sent once so the server can cut study days in the learner's own time zone. */
export function browserTimeZone(): string | null {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || null;
  } catch {
    return null;
  }
}

export async function fetchPerformance(): Promise<LearnerPerformance> {
  const tz = browserTimeZone();
  return apiRequest<LearnerPerformance>(`/v1/me/performance${tz ? `?tz=${encodeURIComponent(tz)}` : ''}`);
}

export interface PracticeOffer {
  code: string;
  name: string;
  tagline: string;
  /** The CURRENT admin-managed price; never hard-coded in the UI. */
  price: number;
  currency: string;
  /** Admin-managed comparison price; the card shows it struck by one diagonal slash. Checkout charges `price`. */
  originalPrice?: number | null;
}

export interface PracticeOffers {
  eligible: boolean;
  hiddenReason: string | null;
  products: PracticeOffer[];
  showSkillPackages: boolean;
  skillPackagesHref: string;
}

export async function fetchPracticeOffers(): Promise<PracticeOffers> {
  return apiRequest<PracticeOffers>('/v1/me/practice-offers');
}
