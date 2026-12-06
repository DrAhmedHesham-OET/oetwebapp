/**
 * Admin control of the OET exam FORMAT (Computer-Based / Paper-Based), owner change request 5 Dec 2026. The format is the learner's
 * saved exam mode and is separate from the exam TYPE (OET, IELTS, PTE). Mirrors `ExamFormatChangeService` (backend). The server applies
 * the profession rule (Paper-Based only for Medicine and Nursing) and is the source of truth; this module only carries the contract.
 */
import { apiClient } from '@/lib/api';

export type AdminExamFormatValue = 'computer' | 'paper';

export interface AdminExamFormatPackage {
  subscriptionId: string;
  planCode: string;
  planName: string;
  status: string;
  startedAt: string;
  expiresAt: string | null;
}

export interface AdminExamFormatPreview {
  from: AdminExamFormatValue | null;
  fromLabel: string;
  to: AdminExamFormatValue;
  toLabel: string;
  allowed: boolean;
  blockedCode: string | null;
  blockedMessage: string | null;
  effects: string[];
}

export interface AdminExamFormat {
  userId: string;
  professionId: string | null;
  professionLabel: string;
  currentFormat: AdminExamFormatValue | null;
  currentFormatLabel: string;
  allowedFormats: AdminExamFormatValue[];
  packages: AdminExamFormatPackage[];
  lastChange: { operator: string; changedAt: string; details: string | null } | null;
  preview: AdminExamFormatPreview | null;
}

export interface AdminExamFormatChangeResult {
  from: AdminExamFormatValue | null;
  to: AdminExamFormatValue;
  operator: string;
  changedAt: string;
  listeningReadingTopUpFailed: boolean;
  state: AdminExamFormat;
}

export const EXAM_FORMAT_LABEL: Record<AdminExamFormatValue, string> = {
  computer: 'Computer-Based',
  paper: 'Paper-Based',
};

/** The learner's profession, current format and live packages; with `target` also what changing to it would do. */
export function fetchAdminExamFormat(userId: string, target?: AdminExamFormatValue): Promise<AdminExamFormat> {
  const query = target ? `?target=${target}` : '';
  return apiClient.get<AdminExamFormat>(`/v1/admin/users/${encodeURIComponent(userId)}/access/exam-format${query}`);
}

/** Change Exam Format on the learner's existing access, in place. `expectedCurrentFormat` is what the admin saw ('none' when unset). */
export function changeAdminExamFormat(
  userId: string,
  body: { targetFormat: AdminExamFormatValue; expectedCurrentFormat: AdminExamFormatValue | 'none'; reason?: string },
): Promise<AdminExamFormatChangeResult> {
  return apiClient.post<AdminExamFormatChangeResult>(
    `/v1/admin/users/${encodeURIComponent(userId)}/access/exam-format`,
    body,
  );
}
