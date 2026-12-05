'use client';

import { useEffect, useRef, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { aiccWritingApi, type WrDetection, type WrDetectionSource } from '@/lib/api/aicc-writing';
import { errorText } from './shared';

const DEBOUNCE_MS = 800;

/** Suggests the letter type and profession from the task, the case notes and the letter. It waits for the person to stop typing, ignores an answer that
 *  arrives after the text changed again, and costs nothing (the server runs no model for it). */
export function useDetection(taskText: string, caseNotes: string, letterText: string) {
  const [detection, setDetection] = useState<WrDetection | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const sequence = useRef(0);

  useEffect(() => {
    const task = taskText.trim();
    const notes = caseNotes.trim();
    const letter = letterText.trim();
    const id = ++sequence.current;
    if (!task && !notes && !letter) {
      setDetection(null);
      setError(null);
      setLoading(false);
      return;
    }

    const timer = setTimeout(() => {
      setLoading(true);
      aiccWritingApi
        .detect({ taskText: task, caseNotes: notes, letterText: letter })
        .then((d) => {
          if (id !== sequence.current) return;
          setDetection(d);
          setError(null);
        })
        .catch((e: unknown) => {
          if (id === sequence.current) setError(errorText(e));
        })
        .finally(() => {
          if (id === sequence.current) setLoading(false);
        });
    }, DEBOUNCE_MS);
    return () => clearTimeout(timer);
  }, [taskText, caseNotes, letterText]);

  return { detection, loading, error };
}

type Level = 'high' | 'medium' | 'low' | 'none';

const LEVEL_VARIANT: Record<Level, 'success' | 'warning' | 'danger' | 'muted'> = { high: 'success', medium: 'warning', low: 'danger', none: 'muted' };

export function percent(value: number): string {
  return `${Math.round(Math.max(0, Math.min(1, value)) * 100)}%`;
}

/** A score on the same 0 to 1 scale as the confidence, or a plain number when the server sends a larger one. */
function alternativeScore(score: number): string {
  return score <= 1 ? percent(score) : String(Math.round(score));
}

/** How a guess was found: the free text check, or a model check that confirmed it when the text check was unsure. */
export function sourceText(source: WrDetectionSource | undefined): string {
  return source === 'model' ? 'confirmed by a model check' : 'found by the text check';
}

export function ConfidenceBadge({ level, confidence }: { level: Level; confidence: number }) {
  return (
    <Badge variant={LEVEL_VARIANT[level]} size="sm">
      {level === 'low' ? `low confidence: please check (${percent(confidence)})` : `${level === 'none' ? 'no' : level} confidence (${percent(confidence)})`}
    </Badge>
  );
}

interface SuggestionProps {
  detection: WrDetection | null;
  loading: boolean;
  error: string | null;
  /** The current value of the letter type select ('auto' or a code). */
  letterType: string;
  /** The current value of the profession select ('auto' or a name). */
  profession: string;
  onUseLetterType: (code: string) => void;
  onUseProfession: (name: string) => void;
}

/** The suggestion under the letter type and profession selects. It is only a suggestion: the person can pick anything else. */
export function DetectionSuggestion({ detection, loading, error, letterType, profession, onUseLetterType, onUseProfession }: SuggestionProps) {
  if (error) return <p className="text-xs text-admin-fg-muted">Could not suggest a letter type just now ({error}). You can still choose one.</p>;
  if (!detection) {
    return <p className="text-xs text-admin-fg-muted">{loading ? 'Looking at the text...' : 'Add a letter, case notes or a task and the platform will suggest the letter type and profession.'}</p>;
  }

  const type = detection.letterType;
  const prof = detection.profession;
  return (
    <div className="space-y-2 rounded-admin-lg border border-admin-border p-3 text-sm" aria-live="polite">
      <div className="flex flex-wrap items-center gap-2">
        <span>
          Suggested letter type: <strong>{type.label}</strong>
        </span>
        <ConfidenceBadge level={type.level} confidence={type.confidence} />
        <span className="text-xs text-admin-fg-muted">({sourceText(type.source)})</span>
        <Button size="sm" variant="outline" disabled={letterType === type.code} onClick={() => onUseLetterType(type.code)}>
          Use this suggestion
        </Button>
        {loading ? <span className="text-xs text-admin-fg-muted">Updating...</span> : null}
      </div>
      {type.reasons.length > 0 || type.alternatives.length > 0 ? (
        <details className="text-xs">
          <summary className="cursor-pointer text-admin-fg-muted">Why this suggestion</summary>
          {type.reasons.length > 0 ? (
            <ul className="mt-1 list-disc space-y-0.5 pl-5">
              {type.reasons.map((reason, i) => (
                <li key={`${reason}-${i}`}>{reason}</li>
              ))}
            </ul>
          ) : null}
          {type.alternatives.length > 0 ? (
            <p className="mt-1 text-admin-fg-muted">
              Other possibilities: {type.alternatives.map((a) => `${a.label} (${alternativeScore(a.score)})`).join(', ')}.
            </p>
          ) : null}
        </details>
      ) : null}

      {prof.value ? (
        <div className="flex flex-wrap items-center gap-2">
          <span>
            Suggested profession: <strong>{prof.value}</strong>
          </span>
          <ConfidenceBadge level={prof.level} confidence={prof.confidence} />
          <span className="text-xs text-admin-fg-muted">({sourceText(prof.source)})</span>
          <Button size="sm" variant="outline" disabled={profession === prof.value} onClick={() => onUseProfession(prof.value as string)}>
            Use this suggestion
          </Button>
        </div>
      ) : (
        <p className="text-xs text-admin-fg-muted">No profession could be suggested from the text. Choose one, or leave Auto-detect: the platform then asks a model to read the letter first (a small paid check you confirm) and refuses the assessment if the profession is still unclear.</p>
      )}
      {prof.value && (prof.level === 'low' || prof.level === 'none') ? (
        <p className="text-xs text-admin-fg-muted">The text check is unsure. On Auto-detect the platform asks a model to confirm the profession before assessing (a small paid check you confirm), or you can choose the profession yourself.</p>
      ) : null}
      {prof.value && prof.reasons.length > 0 ? (
        <details className="text-xs">
          <summary className="cursor-pointer text-admin-fg-muted">Why this profession</summary>
          <ul className="mt-1 list-disc space-y-0.5 pl-5">
            {prof.reasons.map((reason, i) => (
              <li key={`${reason}-${i}`}>{reason}</li>
            ))}
          </ul>
        </details>
      ) : null}
    </div>
  );
}
