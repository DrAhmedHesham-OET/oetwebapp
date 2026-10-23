/**
 * Admin client for the Listening integrity evidence (owner remediation spec, 21 Oct 2026).
 * Backend: backend/src/OetLearner.Api/Endpoints/ListeningIntegrityAdminEndpoints.cs
 */
import { apiBlobRequest, apiRequest } from './client';

export interface ListeningScriptSectionSummary {
  code: string;
  characters: number;
  lines: number;
}

export interface ListeningPaperIntegrity {
  paperId: string;
  title: string;
  status: string;
  candidateVisible: boolean;
  scriptFile: string | null;
  scriptCharacters: number;
  scriptTextState: string;
  scriptStatus: 'verified' | 'whole_only' | 'no_text' | 'unreadable' | string;
  scriptSections: ListeningScriptSectionSummary[];
  scriptIssues: string[];
  questionSource: 'relational' | 'json' | string;
  questionCount: number;
  shortAnswerCount: number;
  choiceCount: number;
  authoredAlternatives: number;
  placeholderPartAStems: number;
  partANotesAligned: boolean;
  choiceShapeErrors: number;
  printedKeyMismatchQuestions: number[];
  audioSections: string[];
  verdict: 'ok' | 'blocked' | string;
  blockers: string[];
}

export interface ListeningIntegrityTotals {
  papers: number;
  publishedPapers: number;
  scriptVerified: number;
  scriptWholeOnly: number;
  scriptNoText: number;
  scriptUnreadable: number;
  questions: number;
  shortAnswerQuestions: number;
  authoredAlternatives: number;
  printedKeyMismatches: number;
  placeholderPartAStems: number;
  choiceShapeErrors: number;
  papersOk: number;
  papersBlocked: number;
}

export interface ListeningIntegrityReport {
  generatedAt: string;
  scriptParserVersion: number;
  totals: ListeningIntegrityTotals;
  papers: ListeningPaperIntegrity[];
}

export interface ListeningSelfCheckFailure {
  paperId: string;
  questionNumber: number;
  check: string;
  input: string;
  expected: string;
  actual: string;
}

export interface ListeningGradingSelfCheckReport {
  generatedAt: string;
  profile: string;
  papers: number;
  questions: number;
  checks: number;
  passed: number;
  failed: number;
  categories: Array<{ check: string; total: number; passed: number }>;
  failures: ListeningSelfCheckFailure[];
}

export interface ListeningRemarkCandidate {
  attemptId: string;
  paperId: string;
  paperTitle: string;
  questionNumbers: number[];
}

export interface ListeningRemarkPreview {
  affectedAnswers: number;
  affectedAttempts: number;
  skippedAdminHold: number;
  attempts: ListeningRemarkCandidate[];
}

export interface ListeningRemarkResult {
  attemptId: string;
  outcome: string;
  rawBefore: number | null;
  rawAfter: number | null;
  scaledBefore: number | null;
  scaledAfter: number | null;
  flippedQuestionNumbers: number[];
}

export interface ListeningRemarkRunReport {
  candidates: number;
  remarked: number;
  unchanged: number;
  skipped: number;
  failed: number;
  results: ListeningRemarkResult[];
  errors: string[];
}

export interface ListeningScriptRepairItem {
  paperId: string;
  title: string;
  assetId: string;
  outcome: string;
  stateBefore: string;
  charactersBefore: number;
  stateAfter: string | null;
  charactersAfter: number | null;
  provider: string | null;
  ocrStatus: string | null;
  parseStatus: string;
}

export interface ListeningScriptRepairReport {
  papersChecked: number;
  alreadyUsable: number;
  attempted: number;
  replaced: number;
  skipped: number;
  items: ListeningScriptRepairItem[];
}

export interface ListeningScriptTailSection {
  code: string;
  transcriptWords: number;
  transcriptEnd: string;
  recogniserSeconds: number | null;
  recogniserFinalPiece: string | null;
  recogniserWordsAfterTranscriptEnd: number | null;
  recogniserWordsAfter: string | null;
  verdict: 'recording_ends_with_script' | 'recording_continues_after_script' | 'script_end_not_found_in_reading' | 'no_independent_reading_kept' | string;
}

export interface ListeningScriptTailReport {
  atlas: number;
  paper: string | null;
  sections: ListeningScriptTailSection[];
  note: string;
}

export interface ListeningScriptMaterialItem {
  atlas: number;
  exam: string;
  part: string;
  title: string;
  action: string;
  fileId: string | null;
  note: string | null;
}

export interface ListeningScriptMaterialsReport {
  applied: boolean;
  folderPath: string;
  folderId: string | null;
  folderStatus: string | null;
  folderAudience: string | null;
  professionsReached: string[];
  items: ListeningScriptMaterialItem[];
  problems: string[];
}

const base = '/v1/admin/listening/integrity';

// These run real work on the server (grading every authored answer, re-marking attempts, re-reading PDFs with OCR).
// The default 30 s timeout with two automatic retries would abort a healthy run and replay it, so each call waits
// longer and is never retried (a replayed re-read would bill the OCR twice).
const LONG_RUNNING = { timeoutMs: 240_000, maxRetries: 0 } as const;

export const getListeningIntegrityReport = (): Promise<ListeningIntegrityReport> =>
  apiRequest<ListeningIntegrityReport>(`${base}/report`, undefined, LONG_RUNNING);

export const runListeningGradingSelfCheck = (): Promise<ListeningGradingSelfCheckReport> =>
  apiRequest<ListeningGradingSelfCheckReport>(`${base}/grading-self-check`, { method: 'POST' }, LONG_RUNNING);

export const getListeningRemarkPreview = (): Promise<ListeningRemarkPreview> =>
  apiRequest<ListeningRemarkPreview>(`${base}/remark-preview`, undefined, LONG_RUNNING);

export const runListeningRemark = (limit?: number): Promise<ListeningRemarkRunReport> =>
  apiRequest<ListeningRemarkRunReport>(
    `${base}/remark`,
    {
      method: 'POST',
      body: JSON.stringify({ confirm: true, limit: limit ?? null }),
    },
    LONG_RUNNING,
  );

/** ZIP of the stored, verified transcripts of Atlas 11-15 (E2 Listening Test I-V) as PDFs. No AI is called. */
export const downloadListeningTranscriptsZip = (from = 11, to = 15): Promise<Blob> =>
  apiBlobRequest(`${base}/script-export?from=${from}&to=${to}`, undefined, { timeoutMs: LONG_RUNNING.timeoutMs });

/** Does the recording continue after the last words of a stored script? Reads kept readings only; nothing is sent anywhere. */
export const getListeningScriptTail = (atlas = 15): Promise<ListeningScriptTailReport> =>
  apiRequest<ListeningScriptTailReport>(`${base}/script-tail?atlas=${atlas}`, undefined, LONG_RUNNING);

/** Jahshan script downloads under Materials: what an update would change (nothing is written). */
export const previewListeningScriptMaterials = (): Promise<ListeningScriptMaterialsReport> =>
  apiRequest<ListeningScriptMaterialsReport>(`${base}/materials-sync`, undefined, LONG_RUNNING);

/** Update the Jahshan script downloads under Materials now (the maintenance worker does the same on its own). */
export const runListeningScriptMaterialsSync = (): Promise<ListeningScriptMaterialsReport> =>
  apiRequest<ListeningScriptMaterialsReport>(`${base}/materials-sync`, { method: 'POST' }, LONG_RUNNING);

export const runListeningScriptRepair = (force = false, limit = 3): Promise<ListeningScriptRepairReport> =>
  apiRequest<ListeningScriptRepairReport>(
    `${base}/script-repair`,
    {
      method: 'POST',
      body: JSON.stringify({ force, limit }),
    },
    LONG_RUNNING,
  );
