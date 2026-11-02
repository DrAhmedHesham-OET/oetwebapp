// ── Freeze Feature Types ────────────────────────────────
// Shared between admin and learner freeze pages.

export interface FreezePolicy {
  id?: string;
  isEnabled: boolean;
  selfServiceEnabled: boolean;
  approvalMode: string;
  accessMode: string;
  minDurationDays: number;
  maxDurationDays: number;
  allowScheduling: boolean;
  entitlementPauseMode?: string;
  requireReason: boolean;
  requireInternalNotes: boolean;
  allowActivePaid: boolean;
  allowGracePeriod: boolean;
  allowTrial: boolean;
  allowComplimentary: boolean;
  allowCancelled: boolean;
  allowExpired: boolean;
  allowReviewOnly: boolean;
  allowPastDue: boolean;
  allowSuspended: boolean;
  policyNotes?: string | null;
  eligibilityReasonCodesJson?: string | null;
  updatedAt?: string | null;
  version?: number;
}

export interface FreezeCounts {
  active: number;
  pending: number;
  scheduled: number;
  cancelled?: number;
  rejected?: number;
  ended: number;
}

export interface FreezeRecord {
  id: string;
  userId: string;
  status: string;
  requestedAt: string | null;
  scheduledStartAt?: string | null;
  startedAt: string | null;
  endedAt: string | null;
  durationDays?: number | null;
  reason?: string | null;
  internalNotes?: string | null;
  isSelfService?: boolean;
  entitlementConsumed?: boolean;
  entitlementReset?: boolean;
  rejectionReason?: string | null;
  endReason?: string | null;
  cancellationReason?: string | null;
  updatedAt?: string | null;
  /** The scheduled automatic resume (endedAt becomes the actual end once the freeze has finished). */
  autoResumeAt?: string | null;
  actualResumeAt?: string | null;
  /** What this freeze paused and the exact validity saved for each item (audit trail). */
  pausedEntitlements?: PausedEntitlementSummary[];
}

/** One entitlement paused by a freeze: its own clock, saved to the second and restored on resume. */
export interface PausedEntitlementSummary {
  kind: string;
  label: string;
  /** paused | restored | skipped | superseded */
  state: string;
  internal?: boolean;
  addedDuringFreeze?: boolean;
  remainingSeconds: number;
  previousExpiresAt?: string | null;
  restoredExpiresAt?: string | null;
  skipReason?: string | null;
}

export interface FreezeEligibility {
  eligible: boolean;
  canRequest?: boolean;
  canSchedule?: boolean;
  maxDurationDays?: number;
  minDurationDays?: number;
  subscriptionState?: string;
  reasonCodes?: string[];
  policyVersion?: number;
  reason?: string | null;
}

export interface FreezeEntitlement {
  id: string;
  userId: string;
  freezeRecordId?: string | null;
  consumedAt?: string | null;
  resetAt?: string | null;
  resetByAdminId?: string | null;
  resetByAdminName?: string | null;
  resetReason?: string | null;
  used: boolean;
}

/** Shape returned by GET /v1/admin/freeze/overview and admin freeze mutation endpoints. */
export interface AdminFreezeOverview {
  generatedAt?: string;
  policy: FreezePolicy;
  counts: FreezeCounts;
  records: FreezeRecord[];
}

/** One preserved entitlement in the candidate's freeze summary. */
export interface PreservedEntitlement {
  kind: string;
  label: string;
  state: string;
  unlimited: boolean;
  remainingSeconds: number;
  remainingDays: number;
  previousExpiresAt?: string | null;
  restoredExpiresAt?: string | null;
  addedDuringFreeze?: boolean;
}

/** The one-time self-service freeze in plain terms (GET /v1/freeze -> selfFreeze). */
export interface SelfFreezeSummary {
  /** True once the account's single self-service freeze has been used. */
  used: boolean;
  canFreeze: boolean;
  /** ok | already_frozen | already_used | freeze_unavailable | no_active_access */
  reason: string;
  reasonMessage: string;
  maxDays: number;
  requiresApproval: boolean;
  isFrozen: boolean;
  freezeId?: string | null;
  freezeStatus?: string | null;
  isSelfService?: boolean | null;
  startedAt?: string | null;
  autoResumeAt?: string | null;
  actualResumeAt?: string | null;
  preserved: PreservedEntitlement[];
}

/** Shape returned by GET /v1/freeze (learner freeze status). */
export interface LearnerFreezeStatus {
  policy: FreezePolicy;
  currentFreeze: FreezeRecord | null;
  entitlement?: FreezeEntitlement | null;
  eligibility: FreezeEligibility;
  selfFreeze?: SelfFreezeSummary;
  history: FreezeRecord[];
}
