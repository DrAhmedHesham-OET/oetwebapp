import { apiRequest } from './client';

/**
 * Admin Panel > Marketing > Free practice campaign (owner briefs of 10 and 11 Nov 2026, extended 5 Dec 2026 with day / week / month
 * windows, separate new-and-existing cohort policies and per-account blocks). Every route is under
 * /v1/admin/free-practice. These types mirror backend/src/OetLearner.Api/Services/FreePractice/FreePracticeAdminModels.cs
 * (JSON is camelCase). The server decides everything (who is covered, the weighted cost, the timing, what an edit does to a
 * window already open); this file only carries the administrator's choices. Nothing here is ever shown to a candidate.
 */

/** The three audiences an administrator may choose for a campaign (Addendum A of the 11 Nov brief). */
export type FreePracticeAudienceChoice = 'NEW_ONLY' | 'EXISTING_ONLY' | 'BOTH';

/** A wave's stored audience: the two legacy values are Black Friday's original switch (FIRST_ALL = both, LATER_NEW_ONLY = new only). */
export type FreePracticeAudienceMode = FreePracticeAudienceChoice | 'FIRST_ALL' | 'LATER_NEW_ONLY';

export type FreePracticeCampaignState = 'draft' | 'scheduled' | 'active' | 'paused' | 'ended';

/**
 * How long one allowance window lasts. An administrator chooses day, week or month: the window is rolling, starts at each learner's own
 * first use and ends one day / seven days / one calendar month later on the learner's own clock. `hours` is the earlier fixed-length
 * rule that windows opened before 5 Dec 2026 finish under; it is never offered as a choice.
 */
export type FreePracticePeriod = 'hours' | 'day' | 'week' | 'month';

/** The periods an administrator may pick. */
export type FreePracticePeriodChoice = 'day' | 'week' | 'month';

/**
 * Who a policy is for: `BOTH` is the campaign default (every learner without a policy of their own), `NEW` is new registrations
 * (created at or after the activation time) and `EXISTING` is learners registered before it. A learner is in exactly one cohort.
 */
export type FreePracticeCohort = 'BOTH' | 'NEW' | 'EXISTING';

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
  period: FreePracticePeriod;
  cohort: FreePracticeCohort;
  /** The cohort's own policy was removed; its learners use the campaign default from their next window. */
  retired: boolean;
  costs: FreePracticeRateCard;
  effectiveFrom: string;
  createdBy: string;
  createdByName: string;
  createdAt: string;
  source: string;
  reason: string | null;
  previousVersion: number | null;
  /** The version new windows of THIS policy's cohort start under. */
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
  period: FreePracticePeriod;
  /** How many cohort policies (new / existing) the campaign has beside its default. */
  cohortPolicies: number;
  waveId: string | null;
  enrolled: number;
}

export interface FreePracticeOverview {
  campaigns: FreePracticeCampaignSummary[];
  activeCampaignId: string | null;
  rateCard: FreePracticeRateCard;
  defaultAllowance: number;
  defaultPeriod: FreePracticePeriod;
  allowanceMin: number;
  allowanceMax: number;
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

/** The rule that puts a learner in a cohort, and which cohorts the campaign's audience reaches. */
export interface FreePracticeCohortRule {
  /** The activation time: registered before it = existing, at or after it = new. Null until the campaign has one. */
  cutOff: string | null;
  /** False while the campaign is a draft or scheduled (the cut-off is its planned start); true once it has activated. */
  cutOffFixed: boolean;
  rule: string;
  /** Which of `NEW` / `EXISTING` the campaign's audience reaches. */
  cohorts: Array<'NEW' | 'EXISTING'>;
}

/** One learner blocked from the campaign. Admin only: the learner is never told. */
export interface FreePracticeExclusion {
  userId: string;
  email: string | null;
  note: string | null;
  addedByName: string;
  addedAt: string;
}

export interface FreePracticeCampaignDetail {
  campaign: FreePracticeCampaignSummary;
  policies: FreePracticePolicyView[];
  waves: FreePracticeWave[];
  diagnostics: FreePracticeDiagnostics;
  commercial: FreePracticeCommercial;
  audit: FreePracticeAuditEntry[];
  cohorts: FreePracticeCohortRule;
  exclusions: FreePracticeExclusion[];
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
  period: FreePracticePeriod;
  costs: FreePracticeRateCard;
  activationTime: string;
  startsNow: boolean;
  immediateEffect: string;
  conflict: string | null;
  canActivate: boolean;
  notes: string[];
}

export interface FreePracticePolicyPreview {
  cohort: FreePracticeCohort;
  /** False for a cohort that has no policy of its own yet: "current" is then the default it falls back to. */
  hasOwnPolicy: boolean;
  currentVersion: number;
  currentAllowance: number;
  currentPeriod: FreePracticePeriod;
  currentWindowHours: number;
  newAllowance: number;
  newPeriod: FreePracticePeriod;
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
  /** The account is on this campaign's blocked list: no free practice, paid access untouched. */
  excluded: boolean;
  /** The account holds paid training and has no window still open: not covered, paid access untouched. */
  paidTrainingExcluded: boolean;
  /** NEW or EXISTING for a learner this campaign covers. */
  cohort: string | null;
  windowPeriod: FreePracticePeriod | null;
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
  /** Why the account counts as holding paid training, e.g. "active Ultimate OET Course - Medicine (until 12 Mar 2027)". Empty when it holds none. */
  paidTraining: string[];
  campaigns: FreePracticeAuditCampaign[];
}

/** One package of the store and whether holding it counts as paid training (a learner who holds one is not covered by the campaign). */
export interface FreePracticePaidPackage {
  code: string;
  name: string;
  kind: 'course' | 'addon';
  category: string;
  counts: boolean;
  why: string;
  /** A judgement call the owner asked to have confirmed against the store. */
  confirmWithOwner: boolean;
  visible: boolean;
  status: string;
  /** Learners holding a live one right now; null for a package that does not count. */
  activeHolders: number | null;
}

/** A learner the paid-training rule keeps out of the campaign now. */
export interface FreePracticePaidLearner {
  userId: string;
  email: string | null;
  reasons: string[];
  /** When free practice returns for them (the end of the last package they hold); null while a package has no end date. */
  eligibleFrom: string | null;
}

export interface FreePracticePaidTrainingReport {
  packages: FreePracticePaidPackage[];
  learners: FreePracticePaidLearner[];
  totalLearners: number;
  skip: number;
  take: number;
  rule: string;
  serverNowUtc: string;
}

export interface FreePracticeLedgerReport {
  rows: Array<{ skill: string; policyVersion: number; attempts: number; units: number }>;
  windowsChecked: number;
  windowsMismatched: number;
  mismatches: Array<{ windowId: string; policyVersion: number; windowUnits: number; ledgerUnits: number }>;
}

/** One check of the self-check: W01-W12 and AUD-01..08 are the 11 Nov brief's own gates, P / C / X / T are the 5 Dec 2026 rows, a `D` id audits the live tables. */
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
  period: FreePracticePeriodChoice;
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

/**
 * What an allowance / window edit would do for one cohort (`BOTH` = the campaign default), including what happens to windows already
 * open. Nothing is written.
 */
export const previewFreePracticePolicy = (
  id: string,
  allowance: number,
  period: FreePracticePeriodChoice | null,
  cohort: FreePracticeCohort,
) => post<FreePracticePolicyPreview>(`${BASE}/campaigns/${encodeURIComponent(id)}/policy/preview`, { allowance, period, cohort });

export const updateFreePracticePolicy = (
  id: string,
  allowance: number,
  period: FreePracticePeriodChoice | null,
  cohort: FreePracticeCohort,
  reason: string | null,
) =>
  apiRequest<FreePracticeCampaignDetail>(
    `${BASE}/campaigns/${encodeURIComponent(id)}/policy`,
    { method: 'PUT', body: JSON.stringify({ allowance, period, cohort, reason, confirm: true }) },
    WRITE,
  );

/** Removes New's or Existing's own policy: that cohort uses the campaign default from its next window. */
export const removeFreePracticeCohortPolicy = (id: string, cohort: 'NEW' | 'EXISTING', reason: string | null) =>
  post<FreePracticeCampaignDetail>(`${BASE}/campaigns/${encodeURIComponent(id)}/policy/remove`, { cohort, reason, confirm: true });

export const rollbackFreePracticePolicy = (id: string, toVersion: number, reason: string | null) =>
  post<FreePracticeCampaignDetail>(`${BASE}/campaigns/${encodeURIComponent(id)}/policy/rollback`, {
    toVersion,
    reason,
    confirm: true,
  });

/** Blocks one learner (email address or account id) from THIS campaign's free allowance. Paid access, past usage and sign-in are untouched. */
export const addFreePracticeExclusion = (id: string, identifier: string, note: string | null) =>
  post<FreePracticeCampaignDetail>(`${BASE}/campaigns/${encodeURIComponent(id)}/exclusions`, { identifier, note });

/** Lifts a block: the learner can use the campaign again at once. */
export const removeFreePracticeExclusion = (id: string, userId: string) =>
  apiRequest<FreePracticeCampaignDetail>(
    `${BASE}/campaigns/${encodeURIComponent(id)}/exclusions/${encodeURIComponent(userId)}`,
    { method: 'DELETE' },
    WRITE,
  );

export const fetchFreePracticeLedger = (id: string) =>
  apiRequest<FreePracticeLedgerReport>(`${BASE}/campaigns/${encodeURIComponent(id)}/ledger`);

/** The sanitised campaign-level CSV (no account, no assessment content). */
export const exportFreePracticeCsv = (id: string) =>
  apiRequest<{ fileName: string; csv: string }>(`${BASE}/campaigns/${encodeURIComponent(id)}/export`);

export const fetchFreePracticeAccountAudit = (query: string) =>
  apiRequest<FreePracticeAccountAudit>(`${BASE}/accounts?query=${encodeURIComponent(query)}`);

/** Read-only: which packages count as paid training, and which learners the rule keeps out of the campaign now, with the reason. */
export const fetchFreePracticePaidTraining = (search: string, skip: number, take: number) =>
  apiRequest<FreePracticePaidTrainingReport>(
    `${BASE}/paid-training?search=${encodeURIComponent(search)}&skip=${skip}&take=${take}`,
  );

/** Admin click only: runs the briefs' examples through the real rules and audits the live tables. Writes nothing. */
export const runFreePracticeSelfCheck = () =>
  apiRequest<FreePracticeSelfCheckReport>(`${BASE}/self-check`, { method: 'POST' }, WRITE);
