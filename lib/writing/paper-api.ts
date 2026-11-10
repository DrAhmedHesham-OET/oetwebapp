/**
 * Paper-Based Writing Assessment — typed API client.
 * Routes and shapes: docs/WRITING-PAPER-BASED.md section 4. All calls go through the shared `apiClient`
 * (auth, CSRF, retries, timeouts, normalised errors).
 */
import { apiClient, fetchAuthorizedBlob } from '../api';
import type {
  OcrMonitor,
  WritingPaperAccessRule,
  WritingPaperAdminAttemptDetail,
  WritingPaperAdminAttemptList,
  WritingPaperAttempt,
  WritingPaperAvailability,
  WritingPaperBookletAudit,
  WritingPaperConfirmation,
  WritingPaperHandoff,
  WritingPaperHandoffState,
  WritingPaperOverview,
  WritingPaperPage,
  WritingPaperRuleUpsert,
  WritingPaperSelfCheck,
  WritingPaperSettings,
  WritingPaperSettingsUpdate,
  WritingPaperTranscript,
  WritingPaperTranscriptionErrorInput,
  WritingPaperWindow,
} from './paper-types';

const BASE = '/v1/writing/paper';
const ADMIN = '/v1/admin/writing/paper';

const id = (value: string) => encodeURIComponent(value);

// ─── Learner ─────────────────────────────────────────────────────────────────

export const getWritingPaperAvailability = () =>
  apiClient.get<WritingPaperAvailability>(`${BASE}/availability`);

export const startWritingPaperAttempt = (scenarioId: string) =>
  apiClient.post<WritingPaperAttempt>(`${BASE}/attempts`, { scenarioId });

export const listActiveWritingPaperAttempts = () =>
  apiClient.get<{ items: WritingPaperAttempt[] }>(`${BASE}/attempts?active=true`);

export const getWritingPaperAttempt = (attemptId: string) =>
  apiClient.get<WritingPaperAttempt>(`${BASE}/attempts/${id(attemptId)}`);

export const finishWritingPaperWriting = (attemptId: string) =>
  apiClient.post<WritingPaperAttempt>(`${BASE}/attempts/${id(attemptId)}/finish-writing`);

export interface UploadWritingPaperPageOptions {
  source?: 'web' | 'phone';
  /** The client-side quality verdict; the server re-checks and has the final say. */
  clientQuality?: 'ok' | 'warn';
  width?: number;
  height?: number;
  /** Replace an already uploaded page (the old page is soft-removed, never overwritten). */
  replacePageId?: string;
}

/** One file per call. Never retried automatically (a replay re-uploads the whole body). */
export const uploadWritingPaperPage = (
  attemptId: string,
  file: Blob,
  fileName: string,
  options: UploadWritingPaperPageOptions = {},
) => {
  const form = new FormData();
  form.append('file', file, fileName);
  if (options.source) form.append('source', options.source);
  if (options.clientQuality) form.append('clientQuality', options.clientQuality);
  if (options.width) form.append('width', String(options.width));
  if (options.height) form.append('height', String(options.height));
  if (options.replacePageId) form.append('replacePageId', options.replacePageId);
  return apiClient.postForm<WritingPaperPage>(
    `${BASE}/attempts/${id(attemptId)}/pages`,
    form,
    undefined,
    { maxRetries: 0, timeoutMs: 120_000 },
  );
};

export const deleteWritingPaperPage = (attemptId: string, pageId: string) =>
  apiClient.delete<void>(`${BASE}/attempts/${id(attemptId)}/pages/${id(pageId)}`);

export const reorderWritingPaperPages = (attemptId: string, pageIds: string[]) =>
  apiClient.put<WritingPaperAttempt>(`${BASE}/attempts/${id(attemptId)}/pages/order`, { pageIds });

export const submitWritingPaperAttempt = (attemptId: string) =>
  apiClient.post<WritingPaperAttempt>(`${BASE}/attempts/${id(attemptId)}/submit`);

export const abandonWritingPaperAttempt = (attemptId: string) =>
  apiClient.post<void>(`${BASE}/attempts/${id(attemptId)}/abandon`);

export const getWritingPaperTranscript = (attemptId: string) =>
  apiClient.get<WritingPaperTranscript>(`${BASE}/attempts/${id(attemptId)}/transcript`);

/** "Check your transcript" (state check_transcript). */
export const getWritingPaperConfirmation = (attemptId: string) =>
  apiClient.get<WritingPaperConfirmation>(`${BASE}/attempts/${id(attemptId)}/confirmation`);

/** The candidate confirms the transcript, correcting only misread words; then it is checked and assessed. */
export const confirmWritingPaperTranscript = (attemptId: string, text: string) =>
  apiClient.post<WritingPaperAttempt>(`${BASE}/attempts/${id(attemptId)}/confirm-transcript`, { text });

/** The candidate retakes a photo instead of checking the transcript (same attempt, no second charge). */
export const retakeWritingPaperPages = (attemptId: string) =>
  apiClient.post<WritingPaperAttempt>(`${BASE}/attempts/${id(attemptId)}/retake`);

/** After the result: correct misread words; a photo-checked correction is assessed again free of charge. */
export const correctWritingPaperTranscript = (attemptId: string, text: string, note?: string) =>
  apiClient.post<WritingPaperTranscript>(`${BASE}/attempts/${id(attemptId)}/correct-transcript`, { text, note });

export const reportWritingPaperTranscriptionError = (
  attemptId: string,
  input: WritingPaperTranscriptionErrorInput,
) => apiClient.post<void>(`${BASE}/attempts/${id(attemptId)}/report-transcription-error`, input);

export const createWritingPaperHandoff = (attemptId: string) =>
  apiClient.post<WritingPaperHandoff>(`${BASE}/attempts/${id(attemptId)}/handoff`);

export const getWritingPaperAttemptBySubmission = (submissionId: string) =>
  apiClient.get<WritingPaperAttempt>(`${BASE}/by-submission/${id(submissionId)}`);

/** The authorised path of a page image, for `fetchAuthorizedObjectUrl` / `fetchAuthorizedBlob`. */
export const writingPaperPageContentPath = (attemptId: string, pageId: string) =>
  `${BASE}/attempts/${id(attemptId)}/pages/${id(pageId)}/content`;

export const fetchWritingPaperPageBlob = (attemptId: string, pageId: string) =>
  fetchAuthorizedBlob(writingPaperPageContentPath(attemptId, pageId));

// ─── Phone handoff (anonymous, token only) ───────────────────────────────────

export const getWritingPaperHandoffState = (token: string) =>
  apiClient.get<WritingPaperHandoffState>(`${BASE}/handoff/state?token=${id(token)}`);

export const uploadWritingPaperHandoffPage = (
  token: string,
  file: Blob,
  fileName: string,
  options: Pick<UploadWritingPaperPageOptions, 'clientQuality' | 'width' | 'height'> = {},
) => {
  const form = new FormData();
  form.append('token', token);
  form.append('file', file, fileName);
  if (options.clientQuality) form.append('clientQuality', options.clientQuality);
  if (options.width) form.append('width', String(options.width));
  if (options.height) form.append('height', String(options.height));
  return apiClient.postForm<WritingPaperPage>(`${BASE}/handoff/pages`, form, undefined, {
    maxRetries: 0,
    timeoutMs: 120_000,
  });
};

export const deleteWritingPaperHandoffPage = (token: string, pageId: string) =>
  apiClient.delete<void>(`${BASE}/handoff/pages/${id(pageId)}?token=${id(token)}`);

export const writingPaperHandoffPageContentPath = (token: string, pageId: string) =>
  `${BASE}/handoff/pages/${id(pageId)}/content?token=${id(token)}`;

// ─── Admin ───────────────────────────────────────────────────────────────────

export const getWritingPaperAdminSettings = () =>
  apiClient.get<WritingPaperSettings>(`${ADMIN}/settings`);

export const updateWritingPaperAdminSettings = (update: WritingPaperSettingsUpdate) =>
  apiClient.put<WritingPaperSettings>(`${ADMIN}/settings`, update);

export const listWritingPaperAdminRules = () =>
  apiClient.get<{ items: WritingPaperAccessRule[] }>(`${ADMIN}/rules`);

export const upsertWritingPaperAdminRule = (rule: WritingPaperRuleUpsert) =>
  apiClient.put<WritingPaperAccessRule>(`${ADMIN}/rules`, rule);

export const deleteWritingPaperAdminRule = (ruleId: string) =>
  apiClient.delete<void>(`${ADMIN}/rules/${id(ruleId)}`);

export const getWritingPaperAdminOverview = (window: WritingPaperWindow) =>
  apiClient.get<WritingPaperOverview>(`${ADMIN}/overview?window=${window}`);

export const getWritingPaperOcrMonitor = (window: WritingPaperWindow) =>
  apiClient.get<OcrMonitor>(`${ADMIN}/ocr-monitor?window=${window}`);

export const listWritingPaperAdminAttempts = (
  query: { status?: string; search?: string; page?: number; pageSize?: number } = {},
) => {
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(query)) {
    if (value !== undefined && value !== null && value !== '') params.set(key, String(value));
  }
  const suffix = params.toString();
  return apiClient.get<WritingPaperAdminAttemptList>(`${ADMIN}/attempts${suffix ? `?${suffix}` : ''}`);
};

export const getWritingPaperAdminAttempt = (attemptId: string) =>
  apiClient.get<WritingPaperAdminAttemptDetail>(`${ADMIN}/attempts/${id(attemptId)}`);

export const writingPaperAdminPageContentPath = (attemptId: string, pageId: string) =>
  `${ADMIN}/attempts/${id(attemptId)}/pages/${id(pageId)}/content`;

export const approveWritingPaperAttempt = (attemptId: string, reason?: string) =>
  apiClient.post<WritingPaperAdminAttemptDetail>(`${ADMIN}/attempts/${id(attemptId)}/approve`, { reason });

export const correctWritingPaperAttempt = (attemptId: string, transcriptText: string, reason: string) =>
  apiClient.post<WritingPaperAdminAttemptDetail>(`${ADMIN}/attempts/${id(attemptId)}/correct`, {
    transcriptText,
    reason,
  });

export const correctAndRegradeWritingPaperAttempt = (attemptId: string, transcriptText: string, reason: string) =>
  apiClient.post<WritingPaperAdminAttemptDetail>(`${ADMIN}/attempts/${id(attemptId)}/correct-and-regrade`, {
    transcriptText,
    reason,
  });

export const rereadAndRegradeWritingPaperAttempt = (attemptId: string, reason: string) =>
  apiClient.post<WritingPaperAdminAttemptDetail>(`${ADMIN}/attempts/${id(attemptId)}/reread-and-regrade`, { reason });

export const requestWritingPaperReupload = (attemptId: string, reason?: string) =>
  apiClient.post<WritingPaperAdminAttemptDetail>(`${ADMIN}/attempts/${id(attemptId)}/request-reupload`, { reason });

export const holdWritingPaperAttempt = (attemptId: string, reason?: string) =>
  apiClient.post<WritingPaperAdminAttemptDetail>(`${ADMIN}/attempts/${id(attemptId)}/hold`, { reason });

export const releaseWritingPaperAttempt = (attemptId: string, reason?: string) =>
  apiClient.post<WritingPaperAdminAttemptDetail>(`${ADMIN}/attempts/${id(attemptId)}/release`, { reason });

/** keepPagesAlreadyRead=true leaves pages that already have a stored handwriting read alone; false (default) reads every page again. */
export const requeueWritingPaperAttempt = (attemptId: string, reason?: string, keepPagesAlreadyRead = false) =>
  apiClient.post<WritingPaperAdminAttemptDetail>(`${ADMIN}/attempts/${id(attemptId)}/requeue`, {
    reason,
    keepPagesAlreadyRead,
  });

/** P0-07: graded paper letters whose assessed text or feedback holds printed booklet wording. */
export const getWritingPaperBookletAudit = () =>
  apiClient.get<WritingPaperBookletAudit>(`${ADMIN}/booklet-audit`);

export const runWritingPaperSelfCheck = () =>
  apiClient.post<WritingPaperSelfCheck>(`${ADMIN}/self-check`);
