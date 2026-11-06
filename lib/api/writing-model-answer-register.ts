import { apiClient } from '@/lib/api';

/**
 * The per-task Model Answer register (owner P0 handover, 6 Nov 2026): what each published answer's editorial sign-off says, whether
 * it still covers the live text and source, and the hash of what candidates are served. Reading it calls no AI provider.
 */
export interface WritingModelAnswerRegisterRow {
  scenarioId: string;
  code: string | null;
  title: string;
  profession: string;
  letterType: string;
  answerStatus: string;
  isCandidateVisible: boolean;
  servedToCandidates: boolean;
  validatorVersion: string | null;
  bodyWordCount: number | null;
  answerSha256: string | null;
  servedSha256: string | null;
  sourcePdfSha256: string | null;
  hasAnswerSheetPdf: boolean;
  state: string;
  readerRelationship: string;
  openFlags: number;
  decision: string | null;
  recipientRelationship: string | null;
  recipientEvidence: string | null;
  functionalType: string | null;
  functionEvidence: string | null;
  sourceEvidence: string | null;
  sourceComparison: string | null;
  defectsJson: string | null;
  fixSummary: string | null;
  reviewerA: string | null;
  reviewerB: string | null;
  semanticReview: string | null;
  exceptionRef: string | null;
  recordedAt: string | null;
  ownerSignedByUserId: string | null;
  ownerSignedAt: string | null;
}

export interface WritingModelAnswerRegister {
  generatedAt: string;
  validatorVersion: string;
  houseStyleVersion: string;
  editorialVersion: string;
  total: number;
  byState: Record<string, number>;
  rows: WritingModelAnswerRegisterRow[];
}

export function getWritingModelAnswerRegister(): Promise<WritingModelAnswerRegister> {
  return apiClient.get<WritingModelAnswerRegister>('/v1/admin/writing/model-answers/register');
}

/** The owner's or a qualified clinician's own sign-off of the listed answers. Only an independently reviewed, current answer is signed. */
export function signWritingModelAnswers(scenarioIds: string[], note: string): Promise<{ signed: number }> {
  return apiClient.post<{ signed: number }>('/v1/admin/writing/model-answers/owner-sign-off', { scenarioIds, note });
}
