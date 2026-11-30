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
  studiedWordsMerged: number;
  savedPlacesMoved: number;
  freeTextFixes: number;
  variantCandidates: number;
}

export interface RecallAuditVerification {
  passed: boolean;
  remainingDuplicateGroups: number;
  americanSpellingsRemaining: number;
  gradingRuleChecked: number;
  gradingRuleFailed: number;
  frequencyInvariantBroken: number;
  progressLeftOnMergedRows: number;
  recommendedVariantsRemaining: number;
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

/** Active words and total occurrences of one recall set (`all` = the whole bank), before and after. */
export interface RecallAuditSetCount {
  code: string;
  wordsBefore: number;
  wordsAfter: number;
  occurrencesBefore: number;
  occurrencesAfter: number;
  compoundWords: number;
  hyphenatedWords: number;
}

/** Two entries that are one word in another form; `keep…` is the form that would survive a merge. */
export interface RecallAuditCandidate {
  keepId: string;
  keepTerm: string;
  keepFrequency: number;
  keepCategory: string;
  otherId: string;
  otherTerm: string;
  otherFrequency: number;
  otherCategory: string;
  sharedSets: string[];
  /** Same recall set and category: the learner sees both side by side. */
  recommended: boolean;
  selected: boolean;
}

export interface RecallAuditPair {
  firstId: string;
  secondId: string;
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
  sets: RecallAuditSetCount[];
  candidates: RecallAuditCandidate[];
}

export async function adminRunRecallCanonicalAudit(apply: boolean, mergePairs: RecallAuditPair[] = []): Promise<RecallAuditReport> {
  return apiRequest<RecallAuditReport>(`/v1/admin/recalls/canonical-audit/${apply ? 'apply' : 'preview'}`, {
    method: 'POST',
    body: JSON.stringify({ mergePairs }),
  });
}
