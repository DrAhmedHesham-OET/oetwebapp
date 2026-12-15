'use client';

import React from 'react';
import Link from 'next/link';
import { AlertTriangle, ArrowRight, Target } from 'lucide-react';
import { Card } from '@/components/ui/card';
import { cn } from '@/lib/utils';

export interface WeaknessNarrativeTag {
  tag: string;
  subtest: string;
  description: string;
  drillId?: string | null;
  drillRouteHref?: string | null;
}

export interface WeaknessNarrativeFallback {
  subtest: string;
  criterion: string;
  description: string;
}

export interface WeaknessNarrativeProps {
  headline?: string | null;
  body?: string | null;
  tags?: WeaknessNarrativeTag[];
  fallback?: WeaknessNarrativeFallback | null;
  className?: string;
}

/**
 * WeaknessNarrative — V1 payload renderer for the aggregated weakness story.
 *
 * Behaviour:
 *  - When `headline` / `body` / `tags` are populated by the Phase 1.5
 *    aggregator, render the rich narrative card with clickable drill chips.
 *  - When the V1 payload has not yet been populated (pre-Phase 1.5 reports),
 *    fall back to the legacy single-criterion card driven by `fallback`.
 *
 * The component intentionally mirrors the visual idiom of the existing
 * "Area for Improvement" block on the mock report page (danger-tinted card,
 * AlertTriangle icon, uppercase muted micro-label) so the insert reads as a
 * natural evolution of the legacy section, not a separate widget.
 */
export function WeaknessNarrative({
  headline,
  body,
  tags,
  fallback,
  className,
}: WeaknessNarrativeProps) {
  const hasNarrative = Boolean(
    (headline && headline.trim().length > 0) || (body && body.trim().length > 0),
  );
  const hasTags = Array.isArray(tags) && tags.length > 0;

  // Fallback path — V1 narrative not yet aggregated.
  if (!hasNarrative && !hasTags) {
    if (!fallback) {
      return (
        <Card padding="lg" className={cn('border-danger/30 bg-danger/10', className)}>
          <div className="flex items-start gap-4">
            <div className="flex h-12 w-12 shrink-0 items-center justify-center rounded-2xl bg-danger/10">
              <AlertTriangle className="h-6 w-6 text-danger-strong" aria-hidden="true" />
            </div>
            <div className="min-w-0">
              <h3 className="mb-2 text-lg font-bold text-danger-strong">Area for Improvement</h3>
              <p className="text-sm leading-relaxed text-danger-strong">
                Review your sub-test breakdown to identify priority focus areas.
              </p>
            </div>
          </div>
        </Card>
      );
    }

    return (
      <Card padding="lg" className={cn('border-danger/30 bg-danger/10', className)}>
        <div className="flex items-start gap-4">
          <div className="flex h-12 w-12 shrink-0 items-center justify-center rounded-2xl bg-danger/10">
            <AlertTriangle className="h-6 w-6 text-danger-strong" aria-hidden="true" />
          </div>
          <div className="min-w-0">
            <div className="mb-1 flex flex-wrap items-center gap-x-2 gap-y-0.5">
              <span className="eyebrow text-danger-strong">
                {fallback.subtest}
              </span>
              <span className="text-danger-strong/40" aria-hidden="true">•</span>
              <span className="eyebrow text-danger-strong">
                Weakest Criterion
              </span>
            </div>
            <h3 className="mb-2 text-lg font-bold text-danger-strong">{fallback.criterion}</h3>
            <p className="text-sm leading-relaxed text-danger-strong">{fallback.description}</p>
          </div>
        </div>
      </Card>
    );
  }

  return (
    <Card padding="lg" className={cn('border-danger/30 bg-danger/5', className)}>
      <div className="flex items-start gap-4">
        <div className="flex h-12 w-12 shrink-0 items-center justify-center rounded-2xl bg-danger/10">
          <Target className="h-6 w-6 text-danger-strong" aria-hidden="true" />
        </div>
        <div className="min-w-0 flex-1">
          <div className="mb-1 flex items-center gap-2">
            <span className="eyebrow text-danger-strong">
              Personalised weakness analysis
            </span>
          </div>
          {headline ? (
            <h3 className="mb-2 text-lg font-bold leading-tight text-navy">{headline}</h3>
          ) : null}
          {body ? (
            <p className="text-sm leading-relaxed text-navy/80">{body}</p>
          ) : null}

          {hasTags ? (
            <div className="mt-5">
              <div className="mb-2 flex items-center gap-2 eyebrow text-muted">
                <Target className="h-3.5 w-3.5" aria-hidden="true" />
                Targeted drills
              </div>
              <ul className="grid grid-cols-1 gap-2 sm:grid-cols-2">
                {tags!.map((t, idx) => {
                  const href = t.drillRouteHref ?? null;
                  const chipBase =
                    'group flex h-full items-start gap-2 rounded-xl border border-border bg-surface p-3 text-start transition-colors';
                  const chipInteractive =
                    'hover:border-primary/40 hover:bg-primary/5 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/40';
                  const inner = (
                    <>
                      <span className="mt-0.5 inline-flex h-6 w-6 shrink-0 items-center justify-center rounded-md bg-primary/10 text-primary">
                        <ArrowRight className="h-3.5 w-3.5 rtl:rotate-180" aria-hidden="true" />
                      </span>
                      <span className="min-w-0 flex-1">
                        <span className="flex flex-wrap items-center gap-x-2 gap-y-0.5">
                          <span className="text-sm font-bold text-navy">{t.tag}</span>
                          {t.subtest ? (
                            <span className="tile-label text-muted">
                              {t.subtest}
                            </span>
                          ) : null}
                        </span>
                        <span className="mt-1 block text-xs leading-5 text-muted">
                          {t.description}
                        </span>
                      </span>
                    </>
                  );
                  const key = `${t.tag || 'tag'}-${t.subtest || 'subtest'}-${idx}`;
                  return (
                    <li key={key}>
                      {href ? (
                        <Link href={href} className={`${chipBase} ${chipInteractive}`}>
                          {inner}
                        </Link>
                      ) : (
                        <div className={chipBase}>{inner}</div>
                      )}
                    </li>
                  );
                })}
              </ul>
            </div>
          ) : null}
        </div>
      </div>
    </Card>
  );
}

export default WeaknessNarrative;
