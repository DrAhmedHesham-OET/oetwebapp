import { apiRequest } from './client';

/**
 * Admin Recalls spelling + duplicate audit (owner brief 9 Nov 2026).
 * Preview runs the real cleanup server-side inside a transaction and rolls it back; apply commits it.
 */
export interface RecallAuditSummary {
  recallWordsScanned: number;
  recallWordsLive: number;
  spellingFixes: number;
  duplicateGroups: number;
  rowsMergedAway: number;
  frequencyTotalBefore: number;
  frequencyTotalAfter: number;
  frequencyInvariantFixes: number;
  learnerCardsMerged: number;
  favouritesMerged: number;
  reviewMistakesMerged: number;
  freeTextFixes: number;
  reviewCandidates: number;
}

export interface RecallAuditVerification {
  passed: boolean;
  remainingDuplicateGroups: number;
  americanSpellingsRemaining: number;
  gradingRuleChecked: number;
  gradingRuleFailed: number;
  frequencyInvariantBroken: number;
  progressLeftOnMergedRows: number;
  approvedForms: { form: string; liveWords: number }[];
  failures: string[];
}

export interface RecallAuditMergeMember {
  termId: string;
  term: string;
  professionId: string | null;
  status: string;
  frequencyBefore: number;
  occurrencesBefore: string;
  learnerCards: number;
  favourites: number;
  reviewMistakes: number;
  isSurvivor: boolean;
}

export interface RecallAuditMerge {
  key: string;
  canonicalTerm: string;
  survivorId: string;
  members: RecallAuditMergeMember[];
  occurrencesAfter: string;
  frequencyAfter: number;
}

export interface RecallAuditChange {
  termId: string;
  field: string;
  before: string | null;
  after: string | null;
  reason: string;
}

export interface RecallAuditReviewItem {
  kind: string;
  label: string;
  termIds: string[];
  note: string;
}

export interface RecallAuditReport {
  generatedAt: string;
  applied: boolean;
  summary: RecallAuditSummary;
  verification: RecallAuditVerification;
  merges: RecallAuditMerge[];
  changes: RecallAuditChange[];
  totalChanges: number;
  totalMerges: number;
  review: RecallAuditReviewItem[];
}

export async function adminRunRecallCanonicalAudit(apply: boolean): Promise<RecallAuditReport> {
  return apiRequest<RecallAuditReport>(`/v1/admin/recalls/canonical-audit/${apply ? 'apply' : 'preview'}`, {
    method: 'POST',
  });
}
