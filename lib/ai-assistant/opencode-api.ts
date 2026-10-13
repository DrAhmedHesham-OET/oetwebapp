/**
 * Admin-only OpenCode Go live check (on demand, never CI). Mirrors the endpoints in
 * `AiAssistantEndpoints`:
 *   POST /v1/admin/ai-assistant/opencode/live-check   -> { run }   (starts, or returns the run in progress)
 *   GET  /v1/admin/ai-assistant/opencode/live-check   -> { run }   (latest run, null when none yet)
 *
 * Every figure is measured against the live gateway with the stored key. A result rebuilt from the
 * saved rows (no run in memory) carries `0` for the latencies below because per-call timings are not
 * stored; `0` means "not recorded" there, never a measured time, and the screen leaves it out.
 */

import { apiClient } from '@/lib/api';

export interface OpenCodeEffortResult {
  effort: string;
  accepted: boolean;
  completionTokens: number | null;
  reasoningTokens: number | null;
  latencyMs: number;
  error: string | null;
}

export interface OpenCodeModelResult {
  model: string;
  label: string;
  free: boolean;
  /** chat = usable now; messages / responses = served on another protocol; none = no answer. */
  protocol: string;
  /** ok = offered in the picker; partial = answers but not through Sami; other_protocol; failed. */
  status: string;
  chatOk: boolean;
  chatLatencyMs: number;
  returnedReasoning: boolean;
  streamingOk: boolean;
  toolsAccepted: boolean;
  toolCalled: boolean;
  visionOk: boolean;
  efforts: OpenCodeEffortResult[];
  endToEndOk: boolean;
  endToEndLatencyMs: number;
  endToEndError: string | null;
  note: string | null;
}

export interface OpenCodeCheckRun {
  id: string;
  status: 'running' | 'completed' | 'failed';
  error: string | null;
  startedAt: string;
  completedAt: string | null;
  total: number;
  done: number;
  source: string | null;
  results: OpenCodeModelResult[];
}

/** `models` limits the check to those ids (nothing else is re-measured); omit it for the full check. */
export async function startOpenCodeLiveCheck(models?: string[]): Promise<OpenCodeCheckRun | null> {
  const body = await apiClient.post<{ run: OpenCodeCheckRun | null }>(
    '/v1/admin/ai-assistant/opencode/live-check',
    models && models.length > 0 ? { models } : {},
  );
  return body.run ?? null;
}

export async function fetchOpenCodeLiveCheck(): Promise<OpenCodeCheckRun | null> {
  const body = await apiClient.get<{ run: OpenCodeCheckRun | null }>('/v1/admin/ai-assistant/opencode/live-check');
  return body.run ?? null;
}
