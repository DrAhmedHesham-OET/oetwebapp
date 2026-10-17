import * as React from 'react';

import { cn } from '@/lib/utils';

/**
 * Small, dependency-free admin visuals: a segmented bar and a ring. They carry their
 * values as text (legend / centre label), so colour is never the only signal.
 */

export type VizTone = 'default' | 'primary' | 'success' | 'warning' | 'danger' | 'info';

const toneColor: Record<VizTone, string> = {
  default: 'var(--admin-fg-muted)',
  primary: 'var(--admin-primary)',
  success: 'var(--admin-success)',
  warning: 'var(--admin-warning)',
  danger: 'var(--admin-danger)',
  info: 'var(--admin-info)',
};

export type Segment = { label: string; value: number; tone: VizTone };

export function SegmentBar({
  segments,
  emptyLabel = 'Nothing yet',
  className,
}: {
  segments: Segment[];
  emptyLabel?: string;
  className?: string;
}) {
  const total = segments.reduce((sum, segment) => sum + Math.max(0, segment.value), 0);
  const summary = segments.map((segment) => `${segment.label} ${segment.value.toLocaleString()}`).join(', ');

  return (
    <div className={cn('space-y-3', className)}>
      <div
        role="img"
        aria-label={total === 0 ? emptyLabel : summary}
        className="flex h-3 w-full overflow-hidden rounded-full bg-admin-bg-subtle"
      >
        {segments
          .filter((segment) => segment.value > 0)
          .map((segment) => (
            <span
              key={segment.label}
              // Tiny shares stay visible: never narrower than 4% of the bar.
              style={{ width: `${Math.max(4, (segment.value / total) * 100)}%`, backgroundColor: toneColor[segment.tone] }}
            />
          ))}
      </div>
      {total === 0 ? (
        <p className="text-xs text-admin-fg-muted">{emptyLabel}</p>
      ) : (
        <ul className="grid grid-cols-2 gap-x-3 gap-y-1.5">
          {segments.map((segment) => (
            <li key={segment.label} className="flex items-center justify-between gap-2 text-xs">
              <span className="flex min-w-0 items-center gap-1.5 text-admin-fg-muted">
                <span
                  aria-hidden="true"
                  className="h-2 w-2 shrink-0 rounded-full"
                  style={{ backgroundColor: toneColor[segment.tone] }}
                />
                <span className="truncate">{segment.label}</span>
              </span>
              <span className="font-semibold tabular-nums text-admin-fg-strong">{segment.value.toLocaleString()}</span>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

export function RingStat({
  percent,
  tone = 'primary',
  label,
  size = 88,
  className,
}: {
  percent: number;
  tone?: VizTone;
  label: string;
  size?: number;
  className?: string;
}) {
  const clamped = Math.min(100, Math.max(0, Number.isFinite(percent) ? percent : 0));
  const radius = 36;
  const circumference = 2 * Math.PI * radius;

  return (
    <div className={cn('relative inline-flex items-center justify-center', className)} style={{ width: size, height: size }}>
      <svg viewBox="0 0 88 88" width={size} height={size} role="img" aria-label={`${label} ${Math.round(clamped)} percent`}>
        <circle cx="44" cy="44" r={radius} fill="none" strokeWidth="8" stroke="var(--admin-bg-subtle)" />
        <circle
          cx="44"
          cy="44"
          r={radius}
          fill="none"
          strokeWidth="8"
          strokeLinecap="round"
          stroke={toneColor[tone]}
          strokeDasharray={`${(clamped / 100) * circumference} ${circumference}`}
          transform="rotate(-90 44 44)"
        />
      </svg>
      <span className="absolute text-base font-bold tabular-nums text-admin-fg-strong">{Math.round(clamped)}%</span>
    </div>
  );
}
