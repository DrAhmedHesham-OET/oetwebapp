import { apiRequest } from './client';

/**
 * Admin Panel > Marketing > Free practice campaign (Black Friday 2026, brief of 10 Nov 2026).
 * Both routes are under /v1/admin/free-practice. These types mirror `FreePracticeAdminStatus` in
 * backend/src/OetLearner.Api/Services/FreePractice/FreePracticeService.cs (JSON is camelCase).
 * The server decides everything (who is covered, the timing, the allowance); this file only carries the switch.
 */

export type FreePracticeAudienceMode = 'FIRST_ALL' | 'LATER_NEW_ONLY';

export interface FreePracticeSkillCount {
  skill: string;
  attempts: number;
}

/** One ON of the campaign. The history is append-only: a wave only ever gains its OFF stamp. */
export interface FreePracticeWave {
  id: string;
  sequence: number;
  audienceMode: FreePracticeAudienceMode;
  activatedAt: string;
  deactivatedAt: string | null;
  activatedBy: string;
  deactivatedBy: string | null;
  /** Accounts enrolled by the first-activation cohort migration (0 for every later wave). */
  cohortEnrolled: number;
  promoAttempts: number;
  uniqueUsers: number;
}

export interface FreePracticeAdminStatus {
  enabled: boolean;
  currentWaveId: string | null;
  currentSequence: number | null;
  currentAudienceMode: FreePracticeAudienceMode | null;
  currentActivatedAt: string | null;
  firstActivatedAt: string | null;
  /** What the next ON would mean: FIRST_ALL until the first ON has ever happened, then LATER_NEW_ONLY. */
  nextOnAudience: FreePracticeAudienceMode;
  allowance: number;
  windowHours: number;
  attemptsBySkill: FreePracticeSkillCount[];
  uniquePromoUsers: number;
  reversedAttempts: number;
  activeCooldowns: number;
  earliestCooldownEnd: string | null;
  latestCooldownEnd: string | null;
  totalEnrolments: number;
  history: FreePracticeWave[];
  serverNowUtc: string;
}

export function fetchFreePracticeStatus(): Promise<FreePracticeAdminStatus> {
  return apiRequest<FreePracticeAdminStatus>('/v1/admin/free-practice');
}

/** Switches the campaign. `confirm` must be true: the page shows the wave-specific confirmation first. Idempotent on the server. */
export function switchFreePractice(enabled: boolean): Promise<FreePracticeAdminStatus> {
  return apiRequest<FreePracticeAdminStatus>(
    '/v1/admin/free-practice/switch',
    { method: 'POST', body: JSON.stringify({ enabled, confirm: true }) },
    { maxRetries: 0 },
  );
}
