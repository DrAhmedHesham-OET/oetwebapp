'use client';

import { useRef, useState } from 'react';
import { BookOpen, GitCompareArrows, Lightbulb, Loader2 } from 'lucide-react';

import { Button } from '@/components/ui/button';
import {
  requestWritingCoachCompare,
  requestWritingCoachGuided,
  requestWritingCoachHints,
} from '@/lib/writing/api';
import type {
  WritingCoachCompareDto,
  WritingCoachGuidedDto,
  WritingCoachHintDto,
  WritingLetterType,
  WritingProfession,
} from '@/lib/writing/types';

interface WritingCoachActionsProps {
  sessionId: string;
  scenarioId: string;
  letterType: WritingLetterType;
  profession: WritingProfession;
  getDraft: () => { letterContent: string; wordCount: number };
  disabled?: boolean;
}

type CoachMode = 'hints' | 'guided' | 'compare';

/**
 * P06 client wiring (F-060/061/063): the coached-practice entry onto the three
 * Writing coach APIs. Hints and guided steps teach without rewriting; compare
 * snapshots the draft the first time it is used and reviews the learner's
 * revisions against that snapshot. Results render here, not inside the letter.
 */
export function WritingCoachActions({
  sessionId,
  scenarioId,
  letterType,
  profession,
  getDraft,
  disabled = false,
}: WritingCoachActionsProps) {
  const [mode, setMode] = useState<CoachMode | null>(null);
  const [loading, setLoading] = useState<CoachMode | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [hints, setHints] = useState<WritingCoachHintDto[] | null>(null);
  const [guided, setGuided] = useState<WritingCoachGuidedDto | null>(null);
  const [compare, setCompare] = useState<WritingCoachCompareDto | null>(null);
  const snapshotRef = useRef<string | null>(null);

  const buildPayload = () => {
    const { letterContent, wordCount } = getDraft();
    return {
      sessionId,
      scenarioId,
      letterContent,
      wordCount,
      letterType,
      profession,
    };
  };

  const run = async (next: Exclude<CoachMode, null>) => {
    if (loading) return;
    const { letterContent } = getDraft();
    if (letterContent.trim().length === 0) {
      setError('Write something first. The coach works on your own draft.');
      return;
    }
    setError(null);
    setLoading(next);
    setMode(next);
    try {
      if (next === 'hints') {
        setGuided(null);
        setCompare(null);
        const result = await requestWritingCoachHints(buildPayload());
        setHints(result.hints);
      } else if (next === 'guided') {
        setHints(null);
        setCompare(null);
        setGuided(await requestWritingCoachGuided(buildPayload()));
      } else {
        setHints(null);
        setGuided(null);
        // Compare reviews the learner's revisions: VersionA is the draft as it
        // stood the first time Compare was used in this session; VersionB is
        // the current text.
        if (snapshotRef.current === null) {
          snapshotRef.current = letterContent;
        }
        const result = await requestWritingCoachCompare({
          ...buildPayload(),
          versionA: snapshotRef.current,
          versionB: letterContent,
        });
        setCompare(result);
      }
    } catch {
      setError('The coach is unavailable right now. Try again in a moment.');
    } finally {
      setLoading(null);
    }
  };

  const buttonClass = 'flex items-center gap-1.5 text-xs';

  return (
    <div className="rounded-xl border border-border bg-surface p-3">
      <div className="flex flex-wrap items-center gap-2">
        <span className="text-xs font-medium uppercase tracking-wide text-muted">Coach</span>
        <Button variant="outline" size="sm" className={buttonClass} disabled={disabled || loading !== null} onClick={() => run('hints')}>
          {loading === 'hints' ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <Lightbulb className="h-3.5 w-3.5" />}
          Hints
        </Button>
        <Button variant="outline" size="sm" className={buttonClass} disabled={disabled || loading !== null} onClick={() => run('guided')}>
          {loading === 'guided' ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <BookOpen className="h-3.5 w-3.5" />}
          Guided steps
        </Button>
        <Button
          variant="outline"
          size="sm"
          className={buttonClass}
          disabled={disabled || loading !== null}
          onClick={() => run('compare')}
          title="Reviews how your draft changed since you first opened Compare"
        >
          {loading === 'compare' ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <GitCompareArrows className="h-3.5 w-3.5" />}
          Compare my revisions
        </Button>
      </div>

      {error !== null && <p className="mt-2 text-xs text-danger-strong">{error}</p>}

      {mode === 'hints' && hints !== null && (
        <ul className="mt-3 space-y-1.5">
          {hints.length === 0 && <li className="text-xs text-muted">No hints for this draft yet. Keep writing.</li>}
          {hints.map((hint) => (
            <li key={hint.id} className="text-xs leading-5 text-muted">
              <span className="mr-1.5 rounded bg-background-light px-1 py-0.5 text-[10px] uppercase tracking-wide text-navy">{hint.category}</span>
              {hint.text}
            </li>
          ))}
        </ul>
      )}

      {mode === 'guided' && guided !== null && (
        <div className="mt-3">
          {!guided.available && (
            <p className="text-xs text-muted">Guided steps are not available for this task type right now.</p>
          )}
          {guided.available && (
            <ol className="list-inside list-decimal space-y-1.5">
              {guided.steps.map((step) => (
                <li key={step.order} className="text-xs leading-5 text-muted">
                  {step.instruction}
                </li>
              ))}
            </ol>
          )}
        </div>
      )}

      {mode === 'compare' && compare !== null && (
        <div className="mt-3">
          {!compare.available && (
            <p className="text-xs text-muted">
              Revise your draft a little more, then run Compare again. There is not enough change to review yet.
            </p>
          )}
          {compare.available && (
            <div className="space-y-1.5">
              <p className="text-xs font-medium">
                Comparing your current draft against the snapshot taken when you first opened Compare:{' '}
                the {compare.strongerVersion === 'B' ? 'current draft' : 'earlier snapshot'} reads stronger.
              </p>
              <ul className="list-inside list-disc space-y-1">
                {compare.reasons.map((reason, i) => (
                  <li key={i} className="text-xs leading-5 text-muted">
                    {reason}
                  </li>
                ))}
              </ul>
            </div>
          )}
        </div>
      )}
    </div>
  );
}
