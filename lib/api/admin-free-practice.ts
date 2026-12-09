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

// ── One-time Free Practice Trial (owner specification of 8 Dec 2026) ────────────────────────────────────────────
// Routes under /v1/admin/free-practice/trial (FreeTrialEndpoints.cs, FreeTrialAdminService*.cs). The master switch, the eligibility
// policy, overrides, accounts and their actions, bulk audience actions, the curated catalogue, analytics, the audit trail and the
// legacy reconciliation. Every write needs a reason and is audited.

export type FreeTrialMode = 'off' | 'weekly' | 'one_time';
export type FreeTrialAccountStatus = 'granted' | 'pending_review' | 'denied' | 'not_offered' | 'redeemed';
export type FreeTrialSkillCode = 'listening' | 'reading' | 'writing' | 'speaking';

export interface FreeTrialAdminConfig {
  allocation: number;
  costs: Record<FreeTrialSkillCode, number>;
  lowBalanceThreshold: number;
  catalogMax: Record<FreeTrialSkillCode, number>;
  activeMinutes: Record<FreeTrialSkillCode, number>;
  settleAbandonedHours: number;
  retryLimit: number;
  requireVerifiedEmail: boolean;
  blockDisposableEmail: boolean;
  ipWindowDays: number;
  deviceReview: boolean;
  vpnRestriction: boolean;
  upgradeUrl: string;
  supportUrl: string;
  promoTitle: string;
  promoText: string;
  promoStartsAt: string;
  promoEndsAt: string;
  promoLive: boolean;
  publicBanner: boolean;
  eventRetentionDays: number;
  creditStep: number;
  bulkMax: number;
  reevaluateMinutes: number;
  deviceLinkRetentionDays: number;
}

export interface FreeTrialAdminOverview {
  master: boolean;
  mode: FreeTrialMode;
  effectiveMode: FreeTrialMode;
  live: boolean;
  startsAt: string;
  endsAt: string;
  activatedAt: string;
  policy: { version: number; saved: boolean; preset: string; savedAt: string | null };
  config: FreeTrialAdminConfig;
  counts: Record<FreeTrialAccountStatus, number>;
  weeklyCampaign: { id: string; name: string; state: string } | null;
  catalog: Array<{ skill: FreeTrialSkillCode; professionId: string; count: number }>;
}

export interface FreeTrialAdminAccountRow {
  userId: string;
  displayName: string;
  maskedEmail: string;
  status: FreeTrialAccountStatus;
  reasonCodes: string | null;
  allocated: number;
  balance: number;
  reserved: number;
  spent: number;
  createdAt: string;
  grantedAt: string | null;
  reviewedAt: string | null;
  reviewedByName: string | null;
  grantSource: string | null;
  deviceCleared: boolean;
  overrideAction: 'allow' | 'deny' | null;
  /** When the wallet's validity ends (null = no expiry). */
  expiresAt?: string | null;
}

export interface FreeTrialAdminLinkedAccount {
  userId: string;
  displayName: string;
  maskedEmail: string;
  source: string;
  trialStatus: string | null;
  usedWeeklyFreePractice: boolean;
  paidAccess: boolean;
}

export interface FreeTrialAdminLedgerEntry {
  id: string;
  kind: string;
  units: number;
  balanceAfter: number;
  reservationId: string | null;
  skill: string | null;
  contentId: string | null;
  reason: string | null;
  actorName: string | null;
  createdAt: string;
}

export interface FreeTrialAdminReservation {
  id: string;
  skill: string;
  mode: string;
  contentId: string | null;
  units: number;
  status: string;
  activeUntil: string;
  createdAt: string;
  settledAt: string | null;
  refundedAt: string | null;
  outcomeReason: string | null;
}

export interface FreeTrialAdminEvent {
  id: string;
  kind: string;
  detail: string | null;
  createdAt: string;
}

/** A device association: counts and dates only (the identifier is stored hashed and never shown). */
export interface FreeTrialAdminDevice {
  kind: string;
  claimDevice: boolean;
  firstSeenAt: string;
  lastSeenAt: string;
  seenCount: number;
  otherAccounts: number;
}

/** What the saved policy and any override say about the account today (verified email, VPN and device protections are separate). */
export interface FreeTrialAdminEligibility {
  eligible: boolean;
  reasons: string[];
  reasonLabels: string[];
  activePaid: string[];
  pastPaid: string[];
  weeklyUsed: boolean;
  weeklyEnrolled: boolean;
  sampleUser: boolean;
  overrideAction: 'allow' | 'deny' | null;
  policyVersion: number;
}

export interface FreeTrialAdminAccountDetail {
  userId: string;
  displayName: string;
  maskedEmail: string;
  registeredAt: string;
  emailVerified: boolean;
  /** Null: the account has no trial record yet (never opened free practice and never granted). */
  account: FreeTrialAdminAccountRow | null;
  eligibility: FreeTrialAdminEligibility;
  evidence: Record<string, unknown> | null;
  reviewNote: string | null;
  linked: FreeTrialAdminLinkedAccount[];
  devices: FreeTrialAdminDevice[];
  ledger: FreeTrialAdminLedgerEntry[];
  reservations: FreeTrialAdminReservation[];
  events: FreeTrialAdminEvent[];
}

export interface FreeTrialAdminAnalytics {
  days: number;
  trialsGranted: number;
  trialsGrantedRecent: number;
  trialsUsed: number;
  trialsExhausted: number;
  creditsAllocated: number;
  creditsSpent: number;
  creditsReserved: number;
  bySkill: Array<{ skill: FreeTrialSkillCode; settledCredits: number; reservedCredits: number; refundedCredits: number; attempts: number; uniqueUsers: number }>;
  uniqueUsers: number;
  blockedAttempts: number;
  blockedAttemptsRecent: number;
  vpnEvents: number;
  vpnEventsRecent: number;
  pendingReviews: number;
  upgradeClicks: number;
  upgradeClicksRecent: number;
  paidConversions: number;
  paidConversionRate: number;
  generatedAt: string;
}

export interface FreeTrialLegacyReconciliation {
  enrolledAccounts: number;
  usedFreePractice: number;
  unusedEnrolments: number;
  unusedEnrolmentsQualifying: number;
  unusedEnrolmentsWithPaidAccess: number;
  openWeeklyWindows: number;
  rule: string;
  generatedAt: string;
}

export interface FreeTrialContentRow {
  id: string;
  skill: FreeTrialSkillCode;
  professionId: string;
  contentId: string;
  title: string;
  sortOrder: number;
  active: boolean;
  qualityApproved: boolean;
  approvedByName: string | null;
  approvedAt: string | null;
  published: boolean;
  url: string;
}

export interface FreeTrialContentList {
  items: FreeTrialContentRow[];
  limits: Record<FreeTrialSkillCode, number>;
  costs: Record<FreeTrialSkillCode, number>;
}

export interface FreeTrialContentCandidate {
  contentId: string;
  title: string;
  professionId: string | null;
}

const TRIAL = `${BASE}/trial`;

function send<T>(path: string, method: string, body?: unknown): Promise<T> {
  return apiRequest<T>(path, { method, body: body === undefined ? undefined : JSON.stringify(body) }, WRITE);
}

export const fetchFreeTrialAdminOverview = () => apiRequest<FreeTrialAdminOverview>(TRIAL);

export const fetchFreeTrialAdminAnalytics = (days: number) => apiRequest<FreeTrialAdminAnalytics>(`${TRIAL}/analytics?days=${days}`);

export const fetchFreeTrialReconciliation = () => apiRequest<FreeTrialLegacyReconciliation>(`${TRIAL}/reconciliation`);

/** Cost and spend-cap monitoring (owner directive 9 Dec 2026): what the caps count, by day and month, and the recorded alerts. */
export interface FreeTrialCostSkill {
  skill: FreeTrialSkillCode;
  attempts: number;
  countedUsd: number;
  estimatedUsd: number;
  actualUsd: number;
  reconciled: number;
  /** Per-skill cap for the period (0 = none). */
  capUsd: number;
  /** Per-skill start limit for the period (0 = none). */
  startsLimit: number;
}

export interface FreeTrialCostPeriod {
  scope: 'daily' | 'monthly';
  key: string;
  start: string;
  resetsAt: string;
  usageLimitsEnabled: boolean;
  capEnabled: boolean;
  capUsd: number;
  startsLimit: number;
  claimsLimit: number;
  claims: number;
  attempts: number;
  countedUsd: number;
  percentOfCap: number | null;
  bySkill: FreeTrialCostSkill[];
}

export interface FreeTrialCosts {
  generatedAt: string;
  timeZone: string;
  timeZoneLabel: string;
  alertPercents: string[];
  estimates: Record<FreeTrialSkillCode, number>;
  switches: {
    grants: boolean;
    redemption: boolean;
    skills: Record<FreeTrialSkillCode, boolean>;
    validityDays: number;
    maxAttemptsPerUser: number;
  };
  periods: FreeTrialCostPeriod[];
  outstanding: { reservations: number; countedUsd: number };
  last30Days: {
    attempts: number;
    refunded: number;
    refundRatePercent: number;
    estimatedUsd: number;
    actualUsd: number;
    countedUsd: number;
    reconciledAttempts: number;
  };
  grants: { total: number; thisMonth: number; byAuto: number; byAdmin: number; byBulk: number };
  alerts: Array<{ createdAt: string; detail: string | null }>;
  note: string;
}

export const fetchFreeTrialCosts = () => apiRequest<FreeTrialCosts>(`${TRIAL}/costs`);

/** Sets (ISO date-time) or clears (null) one granted wallet's expiry; audited, reason required. */
export const setFreeTrialExpiry = (userId: string, expiresAt: string | null, reason: string) =>
  send<FreeTrialAdminAccountDetail>(`${TRIAL}/accounts/${encodeURIComponent(userId)}/expiry`, 'POST', { expiresAt, reason, confirm: true });

export const applyFreeTrialReconciliation = (reason: string) =>
  send<{ pausedCampaign: string | null }>(`${TRIAL}/reconciliation/apply`, 'POST', { reason, confirm: true });

export interface FreeTrialControlRequest {
  master?: boolean;
  mode?: FreeTrialMode;
  /** UTC ISO instants; an empty string clears the date; undefined leaves it. */
  startsAt?: string;
  endsAt?: string;
  allocation?: number;
  reason: string;
  /** Required to start the one-time trial ("TURN ON FREE TRIAL") or to resume the legacy weekly mode ("RESUME WEEKLY"). */
  confirmText?: string;
}

/**
 * The one control: master switch, mode (off / weekly / one-time, never both), start and stop dates and the welcome allocation
 * (a multiple of 100; 0 behaves like the master switch OFF). Switching the one-time trial on pauses the active weekly campaign.
 */
export const setFreeTrialControl = (body: FreeTrialControlRequest) =>
  send<{ master: boolean; mode: FreeTrialMode; effectiveMode: FreeTrialMode; startsAt: string; endsAt: string; allocation: number; pausedCampaign: string | null }>(
    `${TRIAL}/control`, 'PUT', { ...body, confirm: true });

export interface FreeTrialReadinessCheck {
  key: string;
  label: string;
  status: 'pass' | 'warn' | 'block' | 'info';
  detail: string;
}

export interface FreeTrialReadiness {
  canActivate: boolean;
  checks: FreeTrialReadinessCheck[];
  generatedAt: string;
}

export const fetchFreeTrialReadiness = () => apiRequest<FreeTrialReadiness>(`${TRIAL}/readiness`);

export interface FreeTrialDeviceProtection {
  enabled: boolean;
  claimDevices: number;
  deniedAtClaim: number;
  deniedAtClaimRecent: number;
  correctedBySupport: number;
  correctionRatePercent: number;
  limitations: string[];
}

export const fetchFreeTrialDeviceProtection = () => apiRequest<FreeTrialDeviceProtection>(`${TRIAL}/device-protection`);

export const fetchFreeTrialAccounts = (params: { status?: string; reason?: string; search?: string; grantSource?: string; skip: number; take: number }) => {
  const q = new URLSearchParams();
  if (params.grantSource) q.set('grantSource', params.grantSource);
  if (params.status) q.set('status', params.status);
  if (params.reason) q.set('reason', params.reason);
  if (params.search) q.set('search', params.search);
  q.set('skip', String(params.skip));
  q.set('take', String(params.take));
  return apiRequest<{ total: number; skip: number; take: number; items: FreeTrialAdminAccountRow[] }>(`${TRIAL}/accounts?${q.toString()}`);
};

export const exportFreeTrialAccounts = (params: { status?: string; reason?: string; search?: string; grantSource?: string; format: 'csv' | 'xlsx' }) => {
  const q = new URLSearchParams();
  if (params.grantSource) q.set('grantSource', params.grantSource);
  if (params.status) q.set('status', params.status);
  if (params.reason) q.set('reason', params.reason);
  if (params.search) q.set('search', params.search);
  q.set('format', params.format);
  return apiRequest<{ fileName: string; mime: string; contentBase64: string }>(`${TRIAL}/accounts/export?${q.toString()}`);
};

export const fetchFreeTrialAccount = (query: string) =>
  apiRequest<FreeTrialAdminAccountDetail>(`${TRIAL}/accounts/detail?query=${encodeURIComponent(query)}`);

export const approveFreeTrialAccount = (userId: string, reason: string) =>
  send<FreeTrialAdminAccountDetail>(`${TRIAL}/accounts/${encodeURIComponent(userId)}/approve`, 'POST', { reason, confirm: true });

export const denyFreeTrialAccount = (userId: string, reason: string) =>
  send<FreeTrialAdminAccountDetail>(`${TRIAL}/accounts/${encodeURIComponent(userId)}/deny`, 'POST', { reason, confirm: true });

export const linkFreeTrialAccounts = (userId: string, other: string, note: string) =>
  send<FreeTrialAdminAccountDetail>(`${TRIAL}/accounts/${encodeURIComponent(userId)}/links`, 'POST', { other, note });

export const unlinkFreeTrialAccounts = (userId: string, otherUserId: string, reason: string) =>
  send<FreeTrialAdminAccountDetail>(
    `${TRIAL}/accounts/${encodeURIComponent(userId)}/links/${encodeURIComponent(otherUserId)}?reason=${encodeURIComponent(reason)}`,
    'DELETE',
  );

/** Corrects one granted wallet in steps of 100: a positive delta adds credits, a negative one removes spendable credits (never below 0). */
export const adjustFreeTrialAccount = (userId: string, delta: number, reason: string) =>
  send<FreeTrialAdminAccountDetail>(`${TRIAL}/accounts/${encodeURIComponent(userId)}/adjust`, 'POST', { delta, reason, confirm: true });

export const fetchFreeTrialContent = (skill?: string, professionId?: string) => {
  const q = new URLSearchParams();
  if (skill) q.set('skill', skill);
  if (professionId) q.set('professionId', professionId);
  const query = q.toString();
  return apiRequest<FreeTrialContentList>(`${TRIAL}/content${query ? `?${query}` : ''}`);
};

export const searchFreeTrialContent = (skill: string, professionId: string, query: string) =>
  apiRequest<FreeTrialContentCandidate[]>(
    `${TRIAL}/content/search?skill=${encodeURIComponent(skill)}&professionId=${encodeURIComponent(professionId)}&q=${encodeURIComponent(query)}`,
  );

export const addFreeTrialContent = (body: { skill: string; professionId: string; contentId: string; sortOrder?: number; approve: boolean }) =>
  send<FreeTrialContentRow>(`${TRIAL}/content`, 'POST', body);

export const updateFreeTrialContent = (id: string, body: { sortOrder?: number; active?: boolean; qualityApproved?: boolean }) =>
  send<FreeTrialContentRow>(`${TRIAL}/content/${encodeURIComponent(id)}`, 'PATCH', body);

export const removeFreeTrialContent = (id: string) => send<void>(`${TRIAL}/content/${encodeURIComponent(id)}`, 'DELETE');

// ── Eligibility policy, overrides, individual and bulk actions, audit ────────────────────────────────────────────

export type FreeTrialPolicyChoice = 'allow' | 'exclude';
export type FreeTrialRegistrationMode = 'all' | 'from' | 'before' | 'range' | 'last_days';

/** Mirrors FreeTrialPolicy.cs. Decides ordinary commercial and date eligibility only; the protections and a denial sit around it. */
export interface FreeTrialPolicy {
  paidActive: FreeTrialPolicyChoice;
  paidPast: FreeTrialPolicyChoice;
  paidProducts: 'all' | 'selected';
  paidProductCodes: string[];
  paidExceptionCodes: string[];
  weeklyUsed: FreeTrialPolicyChoice;
  weeklyNeverUsed: FreeTrialPolicyChoice;
  sampleUsers: FreeTrialPolicyChoice;
  registrationMode: FreeTrialRegistrationMode;
  registrationFrom: string | null;
  registrationTo: string | null;
  registrationLastDays: number;
  inclusiveBoundary: boolean;
  timeZone: string;
  allowExisting: boolean;
  allowNew: boolean;
  newAccountsFrom: string | null;
}

export interface FreeTrialPreviewCounts {
  totalLearners: number;
  alreadyGranted: number;
  eligible: number;
  eligibleExisting: number;
  eligibleNew: number;
  eligibleUnverifiedEmail: number;
  excluded: number;
  deniedByOverride: number;
  allowedByOverride: number;
  deniedByProtection: number;
  livePaid: number;
  pastPaidOnly: number;
  neverPaid: number;
  weeklyUsed: number;
  weeklyEnrolledNeverUsed: number;
  sampleOnly: number;
  reasonCounts: Record<string, number>;
}

export interface FreeTrialPolicyPreset {
  key: 'strict' | 'proposal' | 'open';
  label: string;
  description: string;
  policy: FreeTrialPolicy;
}

export interface FreeTrialProductOption {
  code: string;
  name: string;
  kind: 'plan' | 'addon';
  category: string | null;
}

export interface FreeTrialPolicyState {
  saved: boolean;
  version: number;
  preset: string;
  savedAt: string | null;
  policy: FreeTrialPolicy;
  describe: string[];
  history: Array<{ version: number; preset: string; reason: string | null; createdByName: string | null; createdAt: string; counts: FreeTrialPreviewCounts | null }>;
  products: FreeTrialProductOption[];
  nursingFullCodes: string[];
  presets: FreeTrialPolicyPreset[];
  activatedAt: string;
  note: string | null;
}

export interface FreeTrialPolicyPreview {
  policy: FreeTrialPolicy;
  counts: FreeTrialPreviewCounts;
  describe: string[];
  warnings: string[];
  timeZone: string;
}

export const fetchFreeTrialPolicy = () => apiRequest<FreeTrialPolicyState>(`${TRIAL}/policy`);

export const previewFreeTrialPolicy = (policy: FreeTrialPolicy) =>
  apiRequest<FreeTrialPolicyPreview>(`${TRIAL}/policy/preview`, { method: 'POST', body: JSON.stringify({ policy }) }, WRITE);

export const saveFreeTrialPolicy = (policy: FreeTrialPolicy, preset: string, reason: string) =>
  send<FreeTrialPolicyState>(`${TRIAL}/policy`, 'PUT', { policy, preset, reason, confirm: true });

export interface FreeTrialOverrideRow {
  id: string;
  email: string;
  userId: string | null;
  action: 'allow' | 'deny';
  note: string | null;
  createdByName: string;
  createdAt: string;
  walletStatus: string | null;
  walletBalance: number | null;
}

export const fetchFreeTrialOverrides = (params: { action?: string; search?: string; skip: number; take: number }) => {
  const q = new URLSearchParams();
  if (params.action) q.set('action', params.action);
  if (params.search) q.set('search', params.search);
  q.set('skip', String(params.skip));
  q.set('take', String(params.take));
  return apiRequest<{ total: number; skip: number; take: number; items: FreeTrialOverrideRow[] }>(`${TRIAL}/overrides?${q.toString()}`);
};

export interface FreeTrialOverridePreview {
  action: 'allow' | 'deny';
  total: number;
  matched: number;
  unknown: number;
  conflicts: number;
  alreadySet: number;
  invalid: string[];
  rows: Array<{
    email: string;
    key: string;
    userId: string | null;
    displayName: string | null;
    state: 'matched' | 'unknown' | 'conflict' | 'already_set';
    existing: string | null;
    walletStatus: string | null;
    walletBalance: number | null;
  }>;
  rowsTruncated: boolean;
}

export const previewFreeTrialOverrides = (emails: string, action: 'allow' | 'deny') =>
  apiRequest<FreeTrialOverridePreview>(`${TRIAL}/overrides/preview`, { method: 'POST', body: JSON.stringify({ emails, action }) }, WRITE);

export const applyFreeTrialOverrides = (body: { emails: string; action: 'allow' | 'deny'; includeUnknown: boolean; replaceConflicts: boolean; grantNow: boolean; note?: string; reason: string }) =>
  send<{ action: string; requested: number; applied: number; unchanged: number; conflicts: number; unknownSkipped: number; invalid: number; granted: number; grantSkipped: number }>(
    `${TRIAL}/overrides/apply`, 'POST', { ...body, confirm: true });

export const removeFreeTrialOverride = (id: string, reason: string) =>
  send<{ removed: string }>(`${TRIAL}/overrides/${encodeURIComponent(id)}?reason=${encodeURIComponent(reason)}`, 'DELETE');

/** Enable (allow, optionally granting now), disable (deny) or clear one account's override. */
export const setFreeTrialAccountOverride = (userId: string, action: 'allow' | 'deny' | 'clear', reason: string, grantNow = false) =>
  send<{ grant: { granted: boolean; outcome: string; reasons: string[] } | null; detail: FreeTrialAdminAccountDetail }>(
    `${TRIAL}/accounts/${encodeURIComponent(userId)}/override`, 'POST', { action, reason, grantNow, confirm: true });

/** Grants the welcome allocation now through the same engine as the learner's own claim (every protection and the saved policy apply). */
export const grantFreeTrialAccount = (userId: string, reason: string) =>
  send<{ grant: { granted: boolean; outcome: string; reasons: string[] }; detail: FreeTrialAdminAccountDetail }>(
    `${TRIAL}/accounts/${encodeURIComponent(userId)}/grant`, 'POST', { reason, confirm: true });

/** Support's correction of a demonstrated false device match on a wallet that was already granted. */
export const clearFreeTrialDeviceMatch = (userId: string, reason: string) =>
  send<FreeTrialAdminAccountDetail>(`${TRIAL}/accounts/${encodeURIComponent(userId)}/clear-device`, 'POST', { reason, confirm: true });

export interface FreeTrialAudience {
  currentAccess: 'any' | 'holds' | 'none';
  previousAccess: 'any' | 'had' | 'never';
  productCodes: string[];
  registrationMode: FreeTrialRegistrationMode;
  registrationFrom: string | null;
  registrationTo: string | null;
  registrationLastDays: number;
  inclusiveBoundary: boolean;
  timeZone: string;
  wallet: 'any' | 'none' | 'granted' | 'exhausted';
}

export type FreeTrialBulkAction = 'grant' | 'allow' | 'deny' | 'clear' | 'adjust';

export interface FreeTrialBulkPreview {
  action: FreeTrialBulkAction;
  matched: number;
  withWallet: number;
  withoutWallet: number;
  eligibleForGrant: number;
  allowedByOverride: number;
  deniedByOverride: number;
  excludedByPolicy: number;
  reasons: Record<string, number>;
  adjustable: number;
  adjustSkipped: number;
  bulkMax: number;
  tooLarge: boolean;
  sample: Array<{ userId: string; email: string; registeredAt: string; hasWallet: boolean }>;
  note: string;
}

export const previewFreeTrialBulk = (audience: FreeTrialAudience, action: FreeTrialBulkAction, delta: number) =>
  apiRequest<FreeTrialBulkPreview>(`${TRIAL}/bulk/preview`, { method: 'POST', body: JSON.stringify({ audience, action, delta }) }, WRITE);

export const applyFreeTrialBulk = (audience: FreeTrialAudience, action: FreeTrialBulkAction, delta: number, reason: string, expectedMatched: number) =>
  send<{ run: string; action: string; matched: number; counts: Record<string, number> }>(
    `${TRIAL}/bulk/apply`, 'POST', { audience, action, delta, reason, confirm: true, expectedMatched });

export interface FreeTrialAuditRow {
  id: string;
  occurredAt: string;
  actorName: string;
  action: string;
  resourceType: string;
  resourceId: string | null;
  details: unknown;
}

export const fetchFreeTrialAudit = (params: { search?: string; action?: string; skip: number; take: number }) => {
  const q = new URLSearchParams();
  if (params.search) q.set('search', params.search);
  if (params.action) q.set('action', params.action);
  q.set('skip', String(params.skip));
  q.set('take', String(params.take));
  return apiRequest<{ total: number; skip: number; take: number; actions: string[]; items: FreeTrialAuditRow[] }>(`${TRIAL}/audit?${q.toString()}`);
};

export const exportFreeTrialAudit = (params: { search?: string; action?: string }) => {
  const q = new URLSearchParams();
  if (params.search) q.set('search', params.search);
  if (params.action) q.set('action', params.action);
  return apiRequest<{ fileName: string; mime: string; contentBase64: string }>(`${TRIAL}/audit/export?${q.toString()}`);
};

/** Admin click only: invented learners through the real trial rules, then read-only audits of the live tables. Writes nothing. */
export const runFreeTrialSelfCheck = () =>
  apiRequest<FreePracticeSelfCheckReport>(`${TRIAL}/self-check`, { method: 'POST' }, WRITE);
