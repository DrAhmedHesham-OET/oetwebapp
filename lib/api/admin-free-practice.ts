import { apiRequest } from './client';

/**
 * Admin Panel > Marketing > Free practice campaign (owner briefs of 10 and 11 Nov 2026). Every route is under
 * /v1/admin/free-practice. These types mirror backend/src/OetLearner.Api/Services/FreePractice/FreePracticeAdminModels.cs
 * (JSON is camelCase). The server decides everything (who is covered, the weighted cost, the timing, what an edit does to a
 * window already open); this file only carries the administrator's choices. Nothing here is ever shown to a candidate.
 */

/** The three audiences an administrator may choose for a campaign (Addendum A of the 11 Nov brief). */
export type FreePracticeAudienceChoice = 'NEW_ONLY' | 'EXISTING_ONLY' | 'BOTH';

/** A wave's stored audience: the two legacy values are Black Friday's original switch (FIRST_ALL = both, LATER_NEW_ONLY = new only). */
export type FreePracticeAudienceMode = FreePracticeAudienceChoice | 'FIRST_ALL' | 'LATER_NEW_ONLY';

export type FreePracticeCampaignState = 'draft' | 'scheduled' | 'active' | 'paused' | 'ended';

/** Units each activity costs from the promotional pool. Read-only: it follows the website billing prices. */
export interface FreePracticeRateCard {
  listening: number;
  reading: number;
  writing: number;
  speakingCard: number;
  speakingExam: number;
}

export interface FreePracticePolicyView {
  version: number;
  allowance: number;
  windowHours: number;
  costs: FreePracticeRateCard;
  effectiveFrom: string;
  createdBy: string;
  createdByName: string;
  createdAt: string;
  source: string;
  reason: string | null;
  previousVersion: number | null;
  isCurrent: boolean;
  openWindows: number;
}

export interface FreePracticeCampaignSummary {
  id: string;
  name: string;
  state: FreePracticeCampaignState;
  audienceChoice: FreePracticeAudienceMode;
  scheduledStartAt: string | null;
  scheduledEndAt: string | null;
  activatedAt: string | null;
  pausedAt: string | null;
  endedAt: string | null;
  endedBy: string | null;
  createdAt: string;
  createdBy: string | null;
  currentPolicyVersion: number;
  allowance: number;
  windowHours: number;
  waveId: string | null;
  enrolled: number;
}

export interface FreePracticeOverview {
  campaigns: FreePracticeCampaignSummary[];
  activeCampaignId: string | null;
  rateCard: FreePracticeRateCard;
  defaultAllowance: number;
  defaultWindowHours: number;
  allowanceMin: number;
  allowanceMax: number;
  windowHoursMin: number;
  windowHoursMax: number;
  serverNowUtc: string;
}

/** One activation of a campaign. A wave never changes after it opens; only its end stamp is added. */
export interface FreePracticeWave {
  id: string;
  sequence: number;
  audienceMode: FreePracticeAudienceMode;
  activatedAt: string;
  deactivatedAt: string | null;
  activatedBy: string;
  deactivatedBy: string | null;
  cohortEnrolled: number;
  promoAttempts: number;
  uniqueUsers: number;
}

export interface FreePracticeSkillUnits {
  skill: string;
  attempts: number;
  units: number;
}

export interface FreePracticeFundingUnits {
  source: string;
  attempts: number;
  units: number;
}

export interface FreePracticeDayUnits {
  day: string;
  listening: number;
  reading: number;
  writing: number;
  speaking: number;
  attempts: number;
}

export interface FreePracticeDiagnostics {
  uniqueUsers: number;
  totalEnrolments: number;
  reversedAttempts: number;
  releasedUnits: number;
  activeCooldowns: number;
  earliestCooldownEnd: string | null;
  latestCooldownEnd: string | null;
  openWindows: number;
  bySkill: FreePracticeSkillUnits[];
  byFunding: FreePracticeFundingUnits[];
  byDay: FreePracticeDayUnits[];
  writingSpeakingUnitsLast24h: number;
  alertThresholdUnits: number;
  alertTriggered: boolean;
}

export interface FreePracticeCommercial {
  impressions: number;
  impressionUsers: number;
  repeatUsers: number;
  clicks: number;
  clickUsers: number;
  checkoutStarts: number;
  purchasers: number;
  revenue: Array<{ currency: string; amount: number }>;
  aiCostUsd: number;
  aiCostWritingSpeakingUsd: number;
}

export interface FreePracticeAuditEntry {
  at: string;
  actor: string;
  action: string;
  details: string | null;
}

export interface FreePracticeCampaignDetail {
  campaign: FreePracticeCampaignSummary;
  policies: FreePracticePolicyView[];
  waves: FreePracticeWave[];
  diagnostics: FreePracticeDiagnostics;
  commercial: FreePracticeCommercial;
  audit: FreePracticeAuditEntry[];
  serverNowUtc: string;
}

export interface FreePracticeActivationPreview {
  campaignId: string;
  name: string;
  audienceChoice: FreePracticeAudienceMode;
  audienceExplanation: string;
  existingLearnersCovered: number;
  newSignupsQualify: boolean;
  allowance: number;
  windowHours: number;
  costs: FreePracticeRateCard;
  activationTime: string;
  startsNow: boolean;
  immediateEffect: string;
  conflict: string | null;
  canActivate: boolean;
  notes: string[];
}

export interface FreePracticePolicyPreview {
  currentVersion: number;
  currentAllowance: number;
  currentWindowHours: number;
  newAllowance: number;
  newWindowHours: number;
  changed: boolean;
  effectiveFrom: string;
  openWindows: number;
  lastOpenWindowEnds: string | null;
  treatment: string;
  warnings: string[];
}

export interface FreePracticeAuditUsage {
  at: string;
  skill: string;
  mode: string;
  funding: string;
  units: number;
  outcome: string;
  reason: string | null;
  policyVersion: number;
  attemptKey: string;
}

export interface FreePracticeAuditCampaign {
  campaignId: string;
  name: string;
  state: FreePracticeCampaignState;
  eligible: boolean;
  enrolled: boolean;
  windowUsedUnits: number | null;
  windowAllowance: number | null;
  windowRemaining: number | null;
  windowPolicyVersion: number | null;
  windowStartedAt: string | null;
  cooldownUntil: string | null;
  nextEligibleAt: string | null;
  ledger: FreePracticeAuditUsage[];
}

export interface FreePracticeAccountAudit {
  userId: string;
  email: string | null;
  createdAt: string;
  isLearner: boolean;
  campaigns: FreePracticeAuditCampaign[];
}

export interface FreePracticeLedgerReport {
  rows: Array<{ skill: string; policyVersion: number; attempts: number; units: number }>;
  windowsChecked: number;
  windowsMismatched: number;
  mismatches: Array<{ windowId: string; policyVersion: number; windowUnits: number; ledgerUnits: number }>;
}

/** One check of the self-check: W01-W12 and AUD-01..08 are the 11 Nov brief's own gates, a `D` id audits the live tables. */
export interface FreePracticeCheckRow {
  id: string;
  scenario: string;
  passed: boolean;
  detail: string;
}

export interface FreePracticeSelfCheckReport {
  generatedAt: string;
  passed: number;
  failed: number;
  rows: FreePracticeCheckRow[];
}

export interface FreePracticeCampaignCreate {
  name: string;
  audienceChoice: FreePracticeAudienceChoice;
  allowance: number;
  windowHours?: number | null;
  scheduledStartAt?: string | null;
  scheduledEndAt?: string | null;
}

export interface FreePracticeCampaignEdit {
  name?: string | null;
  audienceChoice?: FreePracticeAudienceChoice | null;
  scheduledStartAt?: string | null;
  clearScheduledStart?: boolean;
  scheduledEndAt?: string | null;
  clearScheduledEnd?: boolean;
}

const BASE = '/v1/admin/free-practice';
const WRITE = { maxRetries: 0 } as const;

function post<T>(path: string, body: unknown): Promise<T> {
  return apiRequest<T>(path, { method: 'POST', body: JSON.stringify(body) }, WRITE);
}

export const fetchFreePracticeOverview = () => apiRequest<FreePracticeOverview>(BASE);

export const fetchFreePracticeCampaign = (id: string) =>
  apiRequest<FreePracticeCampaignDetail>(`${BASE}/campaigns/${encodeURIComponent(id)}`);

export const createFreePracticeCampaign = (body: FreePracticeCampaignCreate) =>
  post<FreePracticeCampaignDetail>(`${BASE}/campaigns`, body);

export const updateFreePracticeCampaign = (id: string, body: FreePracticeCampaignEdit) =>
  apiRequest<FreePracticeCampaignDetail>(
    `${BASE}/campaigns/${encodeURIComponent(id)}`,
    { method: 'PUT', body: JSON.stringify(body) },
    WRITE,
  );

/** Review before activation: nothing is written. */
export const previewFreePracticeActivation = (id: string, startNow: boolean) =>
  post<FreePracticeActivationPreview>(`${BASE}/campaigns/${encodeURIComponent(id)}/preview`, { startNow });

export const activateFreePracticeCampaign = (id: string, expectedAudience: string, startNow: boolean) =>
  post<FreePracticeCampaignDetail>(`${BASE}/campaigns/${encodeURIComponent(id)}/activate`, {
    confirm: true,
    expectedAudience,
    startNow,
  });

export const pauseFreePracticeCampaign = (id: string) =>
  post<FreePracticeCampaignDetail>(`${BASE}/campaigns/${encodeURIComponent(id)}/pause`, { confirm: true });

export const resumeFreePracticeCampaign = (id: string) =>
  post<FreePracticeCampaignDetail>(`${BASE}/campaigns/${encodeURIComponent(id)}/resume`, { confirm: true });

export const endFreePracticeCampaign = (id: string) =>
  post<FreePracticeCampaignDetail>(`${BASE}/campaigns/${encodeURIComponent(id)}/end`, { confirm: true });

/** What an allowance or window edit would do, including what happens to windows already open. Nothing is written. */
export const previewFreePracticePolicy = (id: string, allowance: number, windowHours?: number | null) =>
  post<FreePracticePolicyPreview>(`${BASE}/campaigns/${encodeURIComponent(id)}/policy/preview`, { allowance, windowHours });

export const updateFreePracticePolicy = (id: string, allowance: number, windowHours: number | null, reason: string | null) =>
  apiRequest<FreePracticeCampaignDetail>(
    `${BASE}/campaigns/${encodeURIComponent(id)}/policy`,
    { method: 'PUT', body: JSON.stringify({ allowance, windowHours, reason, confirm: true }) },
    WRITE,
  );

export const rollbackFreePracticePolicy = (id: string, toVersion: number, reason: string | null) =>
  post<FreePracticeCampaignDetail>(`${BASE}/campaigns/${encodeURIComponent(id)}/policy/rollback`, {
    toVersion,
    reason,
    confirm: true,
  });

export const fetchFreePracticeLedger = (id: string) =>
  apiRequest<FreePracticeLedgerReport>(`${BASE}/campaigns/${encodeURIComponent(id)}/ledger`);

/** The sanitised campaign-level CSV (no account, no assessment content). */
export const exportFreePracticeCsv = (id: string) =>
  apiRequest<{ fileName: string; csv: string }>(`${BASE}/campaigns/${encodeURIComponent(id)}/export`);

export const fetchFreePracticeAccountAudit = (query: string) =>
  apiRequest<FreePracticeAccountAudit>(`${BASE}/accounts?query=${encodeURIComponent(query)}`);

/** Admin click only: runs the briefs' examples through the real rules and audits the live tables. Writes nothing. */
export const runFreePracticeSelfCheck = () =>
  apiRequest<FreePracticeSelfCheckReport>(`${BASE}/self-check`, { method: 'POST' }, WRITE);
