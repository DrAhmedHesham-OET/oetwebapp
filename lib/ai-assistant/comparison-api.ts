/**
 * Admin-only Sami provider/model comparison (on demand, never CI).
 * Mirrors `AiAssistantProviderComparisonEndpoints`:
 *   GET  /v1/admin/ai-assistant/provider-comparison/options
 *   POST /v1/admin/ai-assistant/provider-comparison            -> { runId }
 *   GET  /v1/admin/ai-assistant/provider-comparison/{runId}
 *
 * A figure that was not recorded is `null`, never `0`.
 */

import { apiClient } from '@/lib/api';

export interface ComparisonModelOption {
  model: string;
  providerCode: string | null;
  label: string;
  /** One of the three routes under evaluation (GLM-5.3-Flash, ChatGPT, Gemini). */
  recommended: boolean;
}

export interface ComparisonPromptInfo {
  id: string;
  title: string;
  /** What a good answer looks like — for the human judging the side-by-side. */
  expectation: string;
  /** The owner's test number (1-10); 0 for an ad-hoc prompt. */
  test?: number;
  /** Set on a follow-up turn: the prompt that opened its conversation. */
  chainId?: string | null;
}

/** An admin-supplied prompt sent to every model exactly like the fixed pack. */
export interface ComparisonCustomPrompt {
  title?: string;
  text: string;
  expectation?: string;
  test?: number;
}

export interface VoiceNoteTranscript {
  ok: boolean;
  text: string;
  /** The speech-to-text provider the platform used (the "STT path" record). */
  provider: string | null;
  /** Language the provider detected (the request itself carries no fixed language). */
  language?: string | null;
  durationMs: number;
  locale: string;
  /** True when the platform text-to-speech produced the recording from a script. */
  synthetic?: boolean;
  /** Word error rate against the reference transcript (0 = perfect); null when no reference. */
  wer?: number | null;
  referenceWords?: number | null;
  error: string | null;
}

export interface ComparisonOptions {
  models: ComparisonModelOption[];
  prompts: ComparisonPromptInfo[];
  maxModels: number;
}

export interface ComparisonCallResult {
  promptId: string;
  model: string;
  providerId: string | null;
  servedModel: string | null;
  ok: boolean;
  errorCode: string | null;
  latencyMs: number;
  inputTokens: number | null;
  outputTokens: number | null;
  costUsd: number | null;
  /** Provider attempts recorded (more than 1 means the call failed over). */
  attempts: number;
  responseChars: number;
  responseExcerpt: string | null;
  usageRecordId: string | null;
}

export interface ComparisonModelSummary {
  model: string;
  providerId: string | null;
  done: number;
  successes: number;
  failures: number;
  successRate: number | null;
  avgLatencyMs: number | null;
  p95LatencyMs: number | null;
  inputTokens: number;
  outputTokens: number;
  costUsd: number;
  /** Calls with no usage row: their cost/tokens are unknown, not zero. */
  callsWithoutUsage: number;
}

export interface ComparisonRunState {
  runId: string;
  status: 'running' | 'completed' | 'failed';
  error: string | null;
  startedAt: string;
  completedAt: string | null;
  totalCalls: number;
  doneCalls: number;
  models: string[];
  prompts: ComparisonPromptInfo[];
  perModel: ComparisonModelSummary[];
  results: ComparisonCallResult[];
}

const BASE = '/v1/admin/ai-assistant/provider-comparison';

export async function fetchComparisonOptions(): Promise<ComparisonOptions> {
  return apiClient.get<ComparisonOptions>(`${BASE}/options`);
}

export async function startComparison(
  models: string[],
  promptIds?: string[],
  customPrompts?: ComparisonCustomPrompt[],
): Promise<{ runId: string }> {
  return apiClient.post<{ runId: string }>(BASE, {
    models,
    promptIds: promptIds ?? null,
    customPrompts: customPrompts && customPrompts.length > 0 ? customPrompts : null,
  });
}

/**
 * Transcribes one voice note through the platform's own STT path (automatic language detection),
 * once, for all models. Give a recording, or a script for the platform text-to-speech to speak.
 */
export async function transcribeVoiceNote(input: {
  file?: File;
  script?: string;
  ttsLocale?: string;
  reference?: string;
}): Promise<VoiceNoteTranscript> {
  const form = new FormData();
  if (input.file) form.append('audio', input.file);
  if (input.script) form.append('script', input.script);
  if (input.ttsLocale) form.append('ttsLocale', input.ttsLocale);
  if (input.reference) form.append('reference', input.reference);
  return apiClient.postForm<VoiceNoteTranscript>(`${BASE}/transcribe`, form, undefined, {
    maxRetries: 0,
    timeoutMs: 180_000,
  });
}

export async function fetchComparisonRun(runId: string): Promise<ComparisonRunState> {
  return apiClient.get<ComparisonRunState>(`${BASE}/${encodeURIComponent(runId)}`);
}
