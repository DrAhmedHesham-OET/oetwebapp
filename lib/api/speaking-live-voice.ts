import { apiClient } from '@/lib/api';

export type LiveVoiceProvider = 'openai' | 'gemini';

export interface LiveVoicePreflight {
  provider: LiveVoiceProvider;
  providerDisplayName: string;
  model: string;
  disclosure: string;
  retentionDays: number;
  sessionId: string;
  rolePlayCardId: string;
  /** Providers to try in order (server-decided: configured primary first, unhealthy ones filtered out). Absent on an older server: one attempt with `provider`. */
  candidates?: LiveVoiceProvider[];
  /**
   * True when the server honoured a QA pin (`?provider=` from a flagged QA account): one candidate, no failover, no
   * recovery. Only this decides: the browser never trusts its own request, and for any other account the server ignores it.
   */
  pinned?: boolean;
}

export interface LiveVoiceOpenAiOfferResponse {
  provider: 'openai';
  model: string;
  providerSessionId: string;
  answerSdp: string;
  /** ISO time after which the server closes this role-play (deadline plus grace). Absent on an older server. */
  hardStopAt?: string;
}

export interface LiveVoiceGeminiTokenResponse {
  provider: 'gemini';
  model: string;
  providerSessionId: string;
  webSocketUrl: string;
  expiresAt: string;
  /** ISO time after which the server closes this role-play (deadline plus grace). Absent on an older server. */
  hardStopAt?: string;
}

export interface LiveVoiceTurnResponse {
  sessionId: string;
  sequenceNumber: number;
  duplicate: boolean;
  advisoryStatus: string | null;
}

export interface LiveVoiceTranscriptSegmentInput {
  speaker: 'candidate' | 'patient';
  startMs: number;
  endMs: number;
  text: string;
  confidence?: number | null;
  sourceRecordingId?: string;
}

export interface LiveVoiceAudioCaptureResponse {
  recordingId: string;
  mimeType: string;
  durationSeconds: number;
}

export interface LiveVoiceTranscriptResponse {
  transcriptId: string;
  provider: string;
  wordCount: number;
  meanConfidence: number;
  generatedAt: string;
}

function sessionPath(sessionId: string): string {
  return `/v1/speaking/realtime/sessions/${encodeURIComponent(sessionId)}`;
}

export function getLiveVoicePreflight(
  sessionId: string,
  provider?: LiveVoiceProvider,
): Promise<LiveVoicePreflight> {
  const query = provider ? `?provider=${encodeURIComponent(provider)}` : '';
  return apiClient.get<LiveVoicePreflight>(`${sessionPath(sessionId)}/preflight${query}`);
}

// Creating a provider session is never retried by the API client: a repeat POST after a
// post-creation failure could open a second billed session, and the hook's failover to the
// other provider is the retry. The timeout is the server's provider timeout plus transport.
const CREATE_SESSION_OPTIONS = { maxRetries: 0, timeoutMs: 22_000 };

export function createOpenAiLiveOffer(
  sessionId: string,
  sdp: string,
): Promise<LiveVoiceOpenAiOfferResponse> {
  return apiClient.request<LiveVoiceOpenAiOfferResponse>(
    `${sessionPath(sessionId)}/openai/offer`,
    { method: 'POST', body: JSON.stringify({ sdp }) },
    CREATE_SESSION_OPTIONS,
  );
}

export function createGeminiLiveToken(
  sessionId: string,
): Promise<LiveVoiceGeminiTokenResponse> {
  return apiClient.request<LiveVoiceGeminiTokenResponse>(
    `${sessionPath(sessionId)}/gemini/token`,
    { method: 'POST', body: JSON.stringify({}) },
    CREATE_SESSION_OPTIONS,
  );
}

export function persistLiveVoiceTurn(
  sessionId: string,
  input: {
    provider: LiveVoiceProvider;
    providerSessionId: string;
    candidateText: string | null;
    patientText: string | null;
    clientTurnId: string;
    turnIndex: number;
    startedAt?: string;
    endedAt?: string;
  },
): Promise<LiveVoiceTurnResponse> {
  return apiClient.post<LiveVoiceTurnResponse>(`${sessionPath(sessionId)}/turns`, input);
}

export function persistLiveVoiceTranscript(
  sessionId: string,
  input: {
    provider: LiveVoiceProvider;
    providerSessionId: string;
    segments: LiveVoiceTranscriptSegmentInput[];
  },
): Promise<LiveVoiceTranscriptResponse> {
  return apiClient.post<LiveVoiceTranscriptResponse>(`${sessionPath(sessionId)}/transcript`, input);
}

/**
 * Provider-reported token usage of a finished conversation, for cost REPORTING only. Best-effort: the caller
 * ignores a failure, and nothing else (grading, credits, the transcript) depends on it.
 */
export interface LiveVoiceUsageInput {
  providerSessionId: string;
  inputTokens: number;
  outputTokens: number;
  cachedInputTokens: number;
  inputAudioTokens: number;
  outputAudioTokens: number;
  basis: 'final' | 'sum' | 'mixed';
  responses: number;
  /** GPT-Live's own billed audio seconds (session.closed usage.seconds); absent when the provider sent none. */
  billedSeconds?: number;
  /** The model, voice and event name GPT-Live echoed in session.created / session.updated (provider evidence). */
  providerModel?: string;
  providerVoice?: string;
  providerEvent?: string;
  /** Comma-separated names (never content) of the events the provider's channel carried, so a missing echo can be traced. */
  providerEventTypes?: string;
}

export function persistLiveVoiceUsage(
  sessionId: string,
  input: LiveVoiceUsageInput,
): Promise<{ accepted: boolean }> {
  return apiClient.post<{ accepted: boolean }>(`${sessionPath(sessionId)}/usage`, input);
}

export function captureLiveVoiceAudioTurn(
  sessionId: string,
  input: { providerSessionId: string; audio: Blob; durationMs: number },
): Promise<LiveVoiceAudioCaptureResponse> {
  const form = new FormData();
  form.append('audio', input.audio, 'candidate-audio');
  form.append('providerSessionId', input.providerSessionId);
  form.append('durationMs', String(input.durationMs));
  return apiClient.postForm<LiveVoiceAudioCaptureResponse>(
    `${sessionPath(sessionId)}/audio-turns`,
    form,
  );
}
