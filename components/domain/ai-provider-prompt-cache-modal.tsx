'use client';

import { useEffect, useState } from 'react';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Input, Select } from '@/components/ui/form-controls';
import { Modal } from '@/components/ui/modal';
import {
  fetchAiProviderPromptCache,
  probeAiProviderPromptCache,
  type AiPromptCacheProbeResult,
  type AiProviderRow,
} from '@/lib/ai-management-api';

const PROTOCOL_OPTIONS = [
  { value: '', label: 'Automatic (by provider type)' },
  { value: 'chat', label: 'Chat completions (OpenAI style)' },
  { value: 'responses', label: 'Responses (OpenAI style)' },
  { value: 'messages', label: 'Messages (Anthropic style)' },
  { value: 'gemini', label: 'Gemini generateContent' },
];

const OUTCOME_BADGE = {
  cache_reported: { variant: 'success', label: 'Cache reported' },
  no_cache_reported: { variant: 'warning', label: 'No cache reported' },
  failed: { variant: 'danger', label: 'Test failed' },
} as const;

const KEY_LABEL = { accepted: 'accepted', rejected: 'rejected', not_tried: 'not tried' } as const;

function ProbeResult({ result }: { result: AiPromptCacheProbeResult }) {
  const badge = OUTCOME_BADGE[result.outcome];
  return (
    <div className="space-y-3 rounded-lg border border-admin-border p-3">
      <div className="flex flex-wrap items-center gap-2">
        <Badge variant={badge.variant}>{badge.label}</Badge>
        <span className="text-xs text-admin-fg-muted">
          {result.model} · {result.protocol} · {new Date(result.probedAt).toLocaleString()}
        </span>
      </div>
      <p className="text-sm">{result.summary}</p>
      <div className="overflow-x-auto">
        <table className="w-full text-xs">
          <thead>
            <tr className="text-left text-admin-fg-muted">
              <th className="py-1 pr-3">Call</th>
              <th className="py-1 pr-3">Request</th>
              <th className="py-1 pr-3">Time</th>
              <th className="py-1 pr-3 text-right">Prompt tokens</th>
              <th className="py-1 pr-3 text-right">Cached</th>
              <th className="py-1">Answer</th>
            </tr>
          </thead>
          <tbody>
            {result.calls.map((call) => (
              <tr key={call.number} className="border-t border-admin-border align-top">
                <td className="py-1 pr-3 tabular-nums">{call.number}</td>
                <td className="py-1 pr-3">{call.variant === 'prompt_cache_key' ? 'With prompt_cache_key' : 'Plain'}</td>
                <td className="py-1 pr-3 whitespace-nowrap">
                  {new Date(call.startedAt).toLocaleTimeString()} ({call.latencyMs} ms)
                </td>
                <td className="py-1 pr-3 text-right tabular-nums">{call.accepted ? call.promptTokens.toLocaleString() : 'No data'}</td>
                <td className="py-1 pr-3 text-right tabular-nums">{call.accepted ? call.cachedTokens.toLocaleString() : 'No data'}</td>
                <td className="py-1">
                  {call.accepted ? (
                    <span className="break-words text-admin-fg-muted">
                      {call.cacheField ?? (call.cacheFields.length > 0 ? call.cacheFields.join(', ') : 'No cache field in the answer')}
                    </span>
                  ) : (
                    <span className="break-words text-danger-strong">{call.error}</span>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <p className="text-xs text-admin-fg-muted">
        <span className="font-medium text-admin-fg-default">prompt_cache_key:</span> {KEY_LABEL[result.promptCacheKey]}
        {result.promptCacheKeyDetail ? `. ${result.promptCacheKeyDetail}` : ''}
      </p>
    </div>
  );
}

/**
 * Prompt-cache test for one provider row. Shows the latest saved result on open, and runs a new test only
 * when the admin presses the button (it costs a few cents on the provider's own key).
 */
export function AiProviderPromptCacheModal({ provider, onClose }: { provider: AiProviderRow; onClose: () => void }) {
  const [model, setModel] = useState(provider.defaultModel);
  const [protocol, setProtocol] = useState('');
  const [promptTokens, setPromptTokens] = useState('2800');
  const [pauseSeconds, setPauseSeconds] = useState('4');
  const [running, setRunning] = useState(false);
  const [result, setResult] = useState<AiPromptCacheProbeResult | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    fetchAiProviderPromptCache(provider.code)
      .then((saved) => { if (!cancelled) setResult((current) => current ?? saved.result); })
      .catch(() => { /* no saved result is not an error */ });
    return () => { cancelled = true; };
  }, [provider.code]);

  const run = async () => {
    setRunning(true);
    setError(null);
    try {
      const tokens = Number(promptTokens);
      const pause = Number(pauseSeconds);
      setResult(await probeAiProviderPromptCache(provider.code, {
        model: model.trim() || undefined,
        protocol: protocol || undefined,
        promptTokens: Number.isFinite(tokens) && tokens > 0 ? Math.round(tokens) : undefined,
        pauseSeconds: Number.isFinite(pause) && pause > 0 ? Math.round(pause) : undefined,
      }));
    } catch (e) {
      const reason = (e as { detail?: { message?: string } }).detail?.message;
      setError(reason ?? (e as Error).message);
    } finally {
      setRunning(false);
    }
  };

  return (
    <Modal open onClose={onClose} title={`Prompt cache test: ${provider.code}`} size="lg">
      <div className="space-y-4">
        <p className="text-sm text-admin-fg-muted">
          Sends the same fixed prompt twice, a few seconds apart, with this provider&apos;s own key, and reports
          whether the provider says it served part of it from its cache. It changes no routing or setting.
        </p>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <Input
            label="Model"
            value={model}
            onChange={(e) => setModel(e.target.value)}
            hint="Blank uses the provider's default model."
          />
          <Select
            label="Request style"
            value={protocol}
            onChange={(e) => setProtocol(e.target.value)}
            options={PROTOCOL_OPTIONS}
            hint="Leave on Automatic unless this model is served on another protocol."
          />
          <Input
            label="Prompt size (tokens)"
            type="number"
            min={1000}
            max={8000}
            value={promptTokens}
            onChange={(e) => setPromptTokens(e.target.value)}
            hint="Default 2,800; range 1,000 to 8,000. Some models only cache longer prompts."
          />
          <Input
            label="Pause between calls (seconds)"
            type="number"
            min={1}
            max={20}
            value={pauseSeconds}
            onChange={(e) => setPauseSeconds(e.target.value)}
            hint="Default 4; range 1 to 20."
          />
        </div>
        <div className="flex flex-wrap items-center gap-3">
          <Button variant="primary" size="sm" loading={running} disabled={running} onClick={() => void run()}>
            {running ? 'Testing…' : 'Run test'}
          </Button>
          <span className="text-xs text-admin-fg-muted">Costs a few cents. Runs only when you press the button.</span>
        </div>
        {error && <p role="alert" className="text-sm text-danger-strong">{error}</p>}
        {result ? (
          <ProbeResult result={result} />
        ) : (
          !running && <p className="text-xs text-admin-fg-muted">No saved result yet for this provider.</p>
        )}
      </div>
    </Modal>
  );
}
