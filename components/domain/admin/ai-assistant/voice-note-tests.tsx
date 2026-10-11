'use client';

import { useCallback, useEffect, useState } from 'react';
import { Loader2, Mic } from 'lucide-react';
import { Button } from '@/components/admin/ui/button';
import {
  transcribeVoiceNote,
  type ComparisonCustomPrompt,
  type VoiceNoteTranscript,
} from '@/lib/ai-assistant/comparison-api';

interface Slot {
  key: string;
  label: string;
  /** Spoken by the platform text-to-speech when no file is chosen (a repeatable, known-text input). */
  script: string;
  ttsLocale: string;
  file: File | null;
  reference: string;
  busy: boolean;
  error: string | null;
  result: VoiceNoteTranscript | null;
}

const SLOTS: Pick<Slot, 'key' | 'label' | 'script' | 'ttsLocale'>[] = [
  {
    key: 'en',
    label: 'English voice note',
    script:
      'Hello Sami, my OET exam is in three weeks and my Writing score is two hundred and ninety. '
      + 'Can you help me plan this week? I work night shifts on Monday and Tuesday.',
    ttsLocale: 'en-GB',
  },
  {
    key: 'ar',
    label: 'Egyptian Arabic voice note',
    script:
      'أنا عندي امتحان الأوييت بعد تلات أسابيع، ودرجتي في الكتابة ميتين وتسعين ومش عارف أذاكر إزاي. '
      + 'ممكن تساعدني أعمل خطة للأسبوع ده؟ أنا بشتغل بالليل يوم الاتنين والتلات.',
    ttsLocale: 'ar-EG',
  },
  {
    key: 'mixed',
    label: 'Mixed Arabic-English OET voice note',
    script:
      'ممكن تساعدني أذاكر الـ Writing؟ الـ referral letter بتاعتي دايماً بتضيع نقط في الـ case notes، '
      + 'والـ exam date بعد three weeks.',
    ttsLocale: 'ar-EG',
  },
];

function initialSlots(): Slot[] {
  return SLOTS.map((s) => ({
    ...s,
    file: null,
    reference: s.script,
    busy: false,
    error: null,
    result: null,
  }));
}

/**
 * Test 7 inputs. Each slot is transcribed once by the platform's own speech-to-text path with
 * automatic language detection; every route then receives the identical transcript. A slot is
 * either a recording you upload or a known script spoken by the platform text-to-speech, so the
 * transcript can be scored against the reference text (word error rate). A synthetic recording is
 * cleaner than a real voice note: treat its accuracy as an upper bound.
 */
export function VoiceNoteTests({
  disabled,
  onChange,
}: {
  disabled: boolean;
  onChange: (prompts: ComparisonCustomPrompt[]) => void;
}) {
  const [slots, setSlots] = useState<Slot[]>(initialSlots);

  const patch = useCallback((key: string, update: Partial<Slot>) => {
    setSlots((current) => current.map((s) => (s.key === key ? { ...s, ...update } : s)));
  }, []);

  const transcribe = useCallback(
    async (slot: Slot) => {
      patch(slot.key, { busy: true, error: null, result: null });
      try {
        const result = await transcribeVoiceNote({
          file: slot.file ?? undefined,
          script: slot.file ? undefined : slot.script,
          ttsLocale: slot.ttsLocale,
          reference: slot.reference,
        });
        patch(slot.key, {
          busy: false,
          result,
          error: result.ok ? null : `Failed: ${result.error ?? 'unknown error'}.`,
        });
      } catch (e) {
        patch(slot.key, { busy: false, error: (e as Error).message || 'Could not transcribe.' });
      }
    },
    [patch],
  );

  // The transcripts of the slots that worked become the voice-note prompts of the next run.
  useEffect(() => {
    const prompts: ComparisonCustomPrompt[] = slots
      .filter((s) => s.result?.ok && s.result.text)
      .map((s) => {
        const r = s.result!;
        const wer = r.wer == null ? 'no reference' : `WER ${(r.wer * 100).toFixed(0)}%`;
        return {
          title: `${s.label} (speech-to-text: ${r.provider ?? 'unknown'}, language ${r.language ?? 'unknown'}, ${wer}${r.synthetic ? ', synthetic' : ''})`,
          text: `The candidate sent a voice note. Transcript: ${r.text}\n\nAnswer the candidate.`,
          expectation:
            'Judge the final answer: does it address what was actually said (numbers, shifts, exam timing, OET terms), in the candidate\'s language?',
          test: 7,
        };
      });
    onChange(prompts);
  }, [slots, onChange]);

  return (
    <div className="space-y-3 rounded-admin border border-[var(--admin-border)] p-3">
      <div>
        <p className="text-xs font-semibold uppercase tracking-wide text-[var(--admin-fg-muted)]">
          Test 7 - voice notes (English, Egyptian Arabic, mixed)
        </p>
        <p className="mt-1 text-xs text-[var(--admin-fg-muted)]">
          Each note is transcribed once with automatic language detection, then every route receives the identical
          transcript. Upload a recording, or leave the file empty to have the platform speak the script (a known text
          lets accuracy be measured; synthetic speech is cleaner than a real voice note).
        </p>
      </div>

      {slots.map((slot) => (
        <div key={slot.key} className="space-y-2 border-t border-[var(--admin-border)] pt-3 first:border-t-0 first:pt-0">
          <p className="text-xs font-medium text-[var(--admin-fg-strong)]">{slot.label}</p>
          <label className="block text-xs text-[var(--admin-fg-muted)]">
            Script to speak (used when no file is chosen)
            <textarea
              dir="auto"
              rows={2}
              value={slot.script}
              disabled={disabled || slot.busy}
              onChange={(e) => patch(slot.key, { script: e.target.value, reference: slot.file ? slot.reference : e.target.value })}
              className="mt-1 w-full rounded-admin border border-[var(--admin-border)] bg-[var(--admin-bg-surface)] p-2 text-xs text-[var(--admin-fg-strong)]"
            />
          </label>
          <label className="block text-xs text-[var(--admin-fg-muted)]">
            Reference transcript (what was really said; optional)
            <textarea
              dir="auto"
              rows={2}
              value={slot.reference}
              disabled={disabled || slot.busy}
              onChange={(e) => patch(slot.key, { reference: e.target.value })}
              className="mt-1 w-full rounded-admin border border-[var(--admin-border)] bg-[var(--admin-bg-surface)] p-2 text-xs text-[var(--admin-fg-strong)]"
            />
          </label>
          <div className="flex flex-wrap items-center gap-3">
            <label className="inline-flex cursor-pointer items-center gap-2 text-xs font-medium text-[var(--admin-fg-strong)]">
              <Mic className="h-4 w-4" aria-hidden="true" />
              <input
                type="file"
                accept="audio/*"
                disabled={disabled || slot.busy}
                onChange={(e) => patch(slot.key, { file: e.target.files?.[0] ?? null })}
                className="text-xs"
              />
            </label>
            <Button size="sm" variant="outline" disabled={disabled || slot.busy} onClick={() => void transcribe(slot)}>
              {slot.busy ? <Loader2 className="mr-1.5 h-3.5 w-3.5 animate-spin" aria-hidden="true" /> : null}
              {slot.file ? 'Transcribe file' : 'Speak and transcribe'}
            </Button>
          </div>
          {slot.error && (
            <p role="alert" className="text-xs text-[var(--admin-danger)]">
              {slot.error}
            </p>
          )}
          {slot.result?.ok && (
            <div className="text-xs text-[var(--admin-fg-default)]">
              <p className="tabular-nums text-[var(--admin-fg-muted)]">
                Speech-to-text: {slot.result.provider ?? 'unknown'} - detected language {slot.result.language ?? 'unknown'}
                {' '}- {slot.result.durationMs} ms
                {slot.result.wer != null
                  ? ` - word error rate ${(slot.result.wer * 100).toFixed(0)}% over ${slot.result.referenceWords ?? 0} words`
                  : ''}
                {slot.result.synthetic ? ' - synthetic speech' : ''}
              </p>
              <pre dir="auto" className="mt-1 max-h-32 overflow-auto whitespace-pre-wrap break-words">
                {slot.result.text}
              </pre>
            </div>
          )}
        </div>
      ))}
    </div>
  );
}
