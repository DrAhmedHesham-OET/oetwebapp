import { apiClient } from './api';

export type TechnicalHoldKind = 'listening' | 'reading';

export interface TechnicalHoldState {
  kind: TechnicalHoldKind;
  attemptId: string;
  holdId: string | null;
  active: boolean;
  startedAt: string | null;
  endsAt: string | null;
  deadlineAt: string | null;
  plannedExtensionSeconds: number;
  pausedSeconds: number;
  committedPausedSeconds: number;
  maxTotalSeconds: number;
}

/**
 * Ask the server to pause the attempt clock after a loading failure has been
 * confirmed on the client (all resumable retries exhausted). The pause is
 * bounded by admin tunables and audited; it is not a general-purpose skip.
 */
export function startTechnicalHold(
  kind: TechnicalHoldKind,
  attemptId: string,
  reason: string,
  evidence?: string,
): Promise<TechnicalHoldState> {
  return apiClient.post<TechnicalHoldState>(
    `/v1/assessment-reliability/${kind}/attempts/${encodeURIComponent(attemptId)}/hold/start`,
    { reason, evidence: evidence?.slice(0, 400) ?? null },
  );
}

/** End the hold; the server keeps only the seconds actually lost. */
export function endTechnicalHold(
  kind: TechnicalHoldKind,
  attemptId: string,
  holdId?: string | null,
): Promise<TechnicalHoldState> {
  return apiClient.post<TechnicalHoldState>(
    `/v1/assessment-reliability/${kind}/attempts/${encodeURIComponent(attemptId)}/hold/end`,
    { holdId: holdId ?? null },
  );
}
