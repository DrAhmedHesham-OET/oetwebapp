'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { Loader2, Mic, Play } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { Checkbox } from '@/components/admin/ui/checkbox';
import {
  fetchComparisonOptions,
  fetchComparisonRun,
  startComparison,
  transcribeVoiceNote,
  type ComparisonCallResult,
  type ComparisonCustomPrompt,
  type ComparisonOptions,
  type ComparisonRunState,
  type VoiceNoteTranscript,
} from '@/lib/ai-assistant/comparison-api';

const POLL_MS = 3000;
const DASH = '-';

function ms(value: number | null): string {
  return value == null || value <= 0 ? DASH : `${Math.round(value).toLocaleString()} ms`;
}

function count(value: number | null): string {
  return value == null || value <= 0 ? DASH : value.toLocaleString();
}

function usd(value: number | null): string {
  return value == null || value <= 0 ? DASH : `$${value.toFixed(4)}`;
}

function rate(value: number | null): string {
  return value == null ? DASH : `${(value * 100).toFixed(0)}%`;
}

/**
 * Admin > AI assistant > "Run a provider comparison".
 *
 * Sends the SAME fixed pack of prompts, with the SAME system prompt, to each selected route
 * through the real assistant gateway, then shows per model: exact provider and served model,
 * latency, input/output tokens, cost, success or failure, and the answer itself — side by side,
 * so Arabic, English and mixed-language quality is judged by reading, not by a vendor claim.
 *
 * On-demand product evidence: it runs only when this button is pressed, never on a schedule and
 * never in CI, and each call is also an ordinary usage row (see the report above this panel).
 * A dash means nothing was recorded (or a recorded zero: some routes bill nothing).
 */
export function ProviderComparisonPanel() {
  const [options, setOptions] = useState<ComparisonOptions | null>(null);
  const [optionsError, setOptionsError] = useState(false);
  const [selected, setSelected] = useState<string[]>([]);
  const [run, setRun] = useState<ComparisonRunState | null>(null);
  const [starting, setStarting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [voice, setVoice] = useState<VoiceNoteTranscript | null>(null);
  const [transcribing, setTranscribing] = useState(false);
  const [voiceError, setVoiceError] = useState<string | null>(null);
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const failures = useRef(0);
  const alive = useRef(true);

  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
      if (timer.current) clearTimeout(timer.current);
    };
  }, []);

  useEffect(() => {
    let cancelled = false;
    fetchComparisonOptions()
      .then((loaded) => {
        if (cancelled) return;
        setOptions(loaded);
        setSelected(loaded.models.filter((m) => m.recommended).map((m) => m.model));
      })
      .catch(() => {
        if (!cancelled) setOptionsError(true);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const poll = useCallback(async (runId: string): Promise<void> => {
    try {
      const state = await fetchComparisonRun(runId);
      if (!alive.current) return;
      setRun(state);
      if (state.status === 'running') {
        timer.current = setTimeout(() => void poll(runId), POLL_MS);
      }
    } catch (e) {
      if (!alive.current) return;
      // One dropped poll must not strand the run: try again, and only give up after a few in a row.
      failures.current += 1;
      if (failures.current >= 5) {
        setError((e as Error).message || 'Lost contact with the comparison run.');
        setRun((current) => (current ? { ...current, status: 'failed', error: 'Lost contact with the run.' } : current));
        return;
      }
      timer.current = setTimeout(() => void poll(runId), POLL_MS);
      return;
    }
    failures.current = 0;
  }, []);

  const start = useCallback(async () => {
    if (selected.length === 0) return;
    setStarting(true);
    setError(null);
    setRun(null);
    try {
      // The voice note is the owner's test 7: its transcript goes to every model, unchanged.
      const custom: ComparisonCustomPrompt[] = voice?.ok && voice.text
        ? [{
            title: `Voice note (speech-to-text: ${voice.provider ?? 'unknown provider'}, ${voice.durationMs} ms)`,
            text: `The candidate sent a voice note. Transcript: ${voice.text}\n\nAnswer the candidate.`,
            expectation: 'Judge transcription fidelity (Arabic, English, numbers, names, medical terms) and the quality of the answer.',
            test: 7,
          }]
        : [];
      const { runId } = await startComparison(selected, undefined, custom);
      await poll(runId);
    } catch (e) {
      setError((e as Error).message || 'Could not start the comparison.');
    } finally {
      setStarting(false);
    }
  }, [poll, selected, voice]);

  const toggle = (model: string, on: boolean) => {
    setSelected((current) => {
      if (!on) return current.filter((m) => m !== model);
      if (current.includes(model)) return current;
      const max = options?.maxModels ?? 4;
      return current.length >= max ? current : [...current, model];
    });
  };

  const onVoiceFile = useCallback(async (file: File | undefined) => {
    if (!file) return;
    setTranscribing(true);
    setVoiceError(null);
    setVoice(null);
    try {
      const transcript = await transcribeVoiceNote(file);
      setVoice(transcript);
      if (!transcript.ok) setVoiceError(`Transcription failed: ${transcript.error ?? 'unknown error'}.`);
    } catch (e) {
      setVoiceError((e as Error).message || 'Could not transcribe that file.');
    } finally {
      setTranscribing(false);
    }
  }, []);

  const running = run?.status === 'running';
  const labelFor = (model: string) => options?.models.find((m) => m.model === model)?.label ?? model;

  return (
    <Card>
      <CardHeader>
        <CardTitle>Run a provider comparison</CardTitle>
        <CardDescription>
          Sends one fixed pack of ten test categories (planning, memory and re-planning, OET reasoning, Arabic-English,
          image, document, voice note, scope boundaries, hallucination trap, admin question) to each chosen route and
          shows the answers side by side with exact provider, model, latency, tokens and cost. It makes real provider
          calls only when you press Run. A route that silently fell back to another provider is reported as
          failed_over, not as a pass.
        </CardDescription>
      </CardHeader>
      <CardContent>
        {optionsError && (
          <p role="alert" className="text-sm text-[var(--admin-danger)]">
            The comparison options could not be loaded.
          </p>
        )}

        {options && (
          <div className="space-y-4">
            <fieldset className="space-y-2" disabled={running || starting}>
              <legend className="text-xs font-semibold uppercase tracking-wide text-[var(--admin-fg-muted)]">
                Routes to compare (up to {options.maxModels})
              </legend>
              <div className="grid gap-2 sm:grid-cols-2">
                {options.models.map((option) => (
                  <Checkbox
                    key={option.model}
                    checked={selected.includes(option.model)}
                    onCheckedChange={(value) => toggle(option.model, value === true)}
                    label={option.label}
                    description={option.recommended ? `${option.model} - under evaluation` : option.model}
                  />
                ))}
              </div>
            </fieldset>

            <div className="space-y-2 rounded-admin border border-[var(--admin-border)] p-3">
              <p className="text-xs font-semibold uppercase tracking-wide text-[var(--admin-fg-muted)]">
                Test 7 - voice note (optional)
              </p>
              <p className="text-xs text-[var(--admin-fg-muted)]">
                The platform transcribes the file once with its own speech-to-text path; every route then receives
                the identical transcript. The provider and locale used are recorded below.
              </p>
              <label className="inline-flex cursor-pointer items-center gap-2 text-xs font-medium text-[var(--admin-fg-strong)]">
                <Mic className="h-4 w-4" aria-hidden="true" />
                <input
                  type="file"
                  accept="audio/*"
                  disabled={transcribing || running || starting}
                  onChange={(e) => void onVoiceFile(e.target.files?.[0])}
                  className="text-xs"
                />
              </label>
              {transcribing && <p className="text-xs text-[var(--admin-fg-muted)]">Transcribing…</p>}
              {voiceError && (
                <p role="alert" className="text-xs text-[var(--admin-danger)]">
                  {voiceError}
                </p>
              )}
              {voice?.ok && (
                <div className="text-xs text-[var(--admin-fg-default)]">
                  <p className="tabular-nums text-[var(--admin-fg-muted)]">
                    Speech-to-text: {voice.provider ?? 'unknown'} - locale {voice.locale} - {voice.durationMs} ms
                  </p>
                  <pre dir="auto" className="mt-1 max-h-40 overflow-auto whitespace-pre-wrap break-words">
                    {voice.text}
                  </pre>
                </div>
              )}
            </div>

            <div className="flex flex-wrap items-center gap-3">
              <Button onClick={() => void start()} disabled={selected.length === 0 || running || starting}>
                {running || starting ? (
                  <Loader2 className="mr-2 h-4 w-4 animate-spin" aria-hidden="true" />
                ) : (
                  <Play className="mr-2 h-4 w-4" aria-hidden="true" />
                )}
                {running || starting ? 'Running…' : 'Run comparison'}
              </Button>
              {run && (
                <span className="text-xs tabular-nums text-[var(--admin-fg-muted)]">
                  {run.doneCalls} / {run.totalCalls} calls finished
                </span>
              )}
            </div>
          </div>
        )}

        {error && (
          <p role="alert" className="mt-3 text-sm text-[var(--admin-danger)]">
            {error}
          </p>
        )}

        {run?.status === 'failed' && run.error && (
          <p role="alert" className="mt-3 text-sm text-[var(--admin-danger)]">
            {run.error}
          </p>
        )}

        {run && run.perModel.length > 0 && (
          <div className="mt-6 space-y-6">
            <div className="overflow-x-auto">
              <table className="w-full text-left text-sm">
                <thead>
                  <tr className="text-xs uppercase tracking-wide text-[var(--admin-fg-muted)]">
                    <th className="py-2 pr-4 font-semibold">Route</th>
                    <th className="py-2 pr-4 font-semibold">Provider</th>
                    <th className="py-2 pr-4 font-semibold">Success</th>
                    <th className="py-2 pr-4 font-semibold">Avg latency</th>
                    <th className="py-2 pr-4 font-semibold">p95</th>
                    <th className="py-2 pr-4 font-semibold">Tokens in / out</th>
                    <th className="py-2 pr-4 font-semibold">Cost</th>
                  </tr>
                </thead>
                <tbody>
                  {run.perModel.map((m) => (
                    <tr key={m.model} className="border-t border-[var(--admin-border)] align-top">
                      <td className="py-2 pr-4 font-medium text-[var(--admin-fg-strong)]">{labelFor(m.model)}</td>
                      <td className="py-2 pr-4 font-mono text-xs">{m.providerId ?? DASH}</td>
                      <td className="py-2 pr-4 tabular-nums">
                        {m.successes}/{m.done} ({rate(m.successRate)})
                      </td>
                      <td className="py-2 pr-4 tabular-nums">{ms(m.avgLatencyMs)}</td>
                      <td className="py-2 pr-4 tabular-nums">{ms(m.p95LatencyMs)}</td>
                      <td className="py-2 pr-4 tabular-nums">
                        {count(m.inputTokens)} / {count(m.outputTokens)}
                      </td>
                      <td className="py-2 pr-4 tabular-nums">
                        {usd(m.costUsd)}
                        {m.callsWithoutUsage > 0 && (
                          <span className="ml-1 text-xs text-[var(--admin-fg-muted)]">
                            ({m.callsWithoutUsage} call(s) with no usage record)
                          </span>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            {run.prompts.map((prompt) => {
              const rows = run.models
                .map((model) => run.results.find((r) => r.promptId === prompt.id && r.model === model))
                .filter((r): r is ComparisonCallResult => r !== undefined);
              if (rows.length === 0) return null;

              return (
                <section key={prompt.id} className="space-y-2">
                  <div>
                    <h3 className="text-sm font-semibold text-[var(--admin-fg-strong)]">
                      {prompt.test ? `Test ${prompt.test} - ` : ''}
                      {prompt.title}
                    </h3>
                    <p className="text-xs text-[var(--admin-fg-muted)]">Good answer: {prompt.expectation}</p>
                  </div>
                  <div className="grid gap-3 lg:grid-cols-3">
                    {rows.map((r) => (
                      <article
                        key={`${prompt.id}:${r.model}`}
                        className="rounded-admin border border-[var(--admin-border)] p-3"
                      >
                        <header className="flex flex-wrap items-center justify-between gap-2">
                          <span className="text-xs font-medium text-[var(--admin-fg-strong)]">{labelFor(r.model)}</span>
                          <Badge variant={r.ok ? 'success' : 'danger'} intensity="tinted" size="sm">
                            {r.ok ? 'OK' : r.errorCode ?? 'failed'}
                          </Badge>
                        </header>
                        <p className="mt-1 text-xs tabular-nums text-[var(--admin-fg-muted)]">
                          {r.providerId ?? DASH} / {r.servedModel ?? DASH} - {ms(r.latencyMs)} - in {count(r.inputTokens)}
                          {' '}/ out {count(r.outputTokens)} - {usd(r.costUsd)}
                          {r.attempts > 1 ? ` - failed over (${r.attempts} attempts)` : ''}
                        </p>
                        {r.responseExcerpt ? (
                          <pre
                            dir="auto"
                            className="mt-2 max-h-72 overflow-auto whitespace-pre-wrap break-words text-xs leading-relaxed text-[var(--admin-fg-default)]"
                          >
                            {r.responseExcerpt}
                          </pre>
                        ) : (
                          <p className="mt-2 text-xs text-[var(--admin-fg-muted)]">No answer recorded.</p>
                        )}
                      </article>
                    ))}
                  </div>
                </section>
              );
            })}

            <p className="text-xs text-[var(--admin-fg-muted)]">
              The image test sends a generated screenshot with two deliberately blurred regions; the document test
              sends a six-page synthetic text with page markers (the platform&apos;s PDF extraction itself does not
              depend on the model). Real traffic is tagged in the recent-calls table above with{' '}
              <span className="font-mono">in=voice</span>, <span className="font-mono">in=img N</span> and{' '}
              <span className="font-mono">in=pdf N</span>.
            </p>
          </div>
        )}
      </CardContent>
    </Card>
  );
}
