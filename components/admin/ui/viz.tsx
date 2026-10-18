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

/** A tiny area chart for a short series (e.g. seven daily counts). Values are also in the accessible label. */
export function Sparkline({
  values,
  label,
  tone = 'primary',
  className,
}: {
  values: number[];
  label: string;
  tone?: VizTone;
  className?: string;
}) {
  const width = 100;
  const height = 32;
  const pad = 2;
  const series = values.length > 0 ? values : [0];
  const peak = Math.max(1, ...series);
  const step = series.length > 1 ? (width - pad * 2) / (series.length - 1) : 0;
  const points = series.map((value, index) => {
    const x = pad + index * step;
    const y = height - pad - (value / peak) * (height - pad * 2);
    return [x, y] as const;
  });
  const line = points.map(([x, y]) => `${x.toFixed(1)},${y.toFixed(1)}`).join(' ');
  const area = `${pad},${height - pad} ${line} ${(pad + (series.length - 1) * step).toFixed(1)},${height - pad}`;
  const [lastX, lastY] = points[points.length - 1];

  return (
    <svg
      viewBox={`0 0 ${width} ${height}`}
      preserveAspectRatio="none"
      role="img"
      aria-label={`${label}: ${series.join(', ')}`}
      className={cn('h-9 w-full', className)}
    >
      <polygon points={area} fill={toneColor[tone]} opacity="0.12" />
      <polyline
        points={line}
        fill="none"
        stroke={toneColor[tone]}
        strokeWidth="1.6"
        strokeLinejoin="round"
        strokeLinecap="round"
        vectorEffect="non-scaling-stroke"
      />
      <circle cx={lastX} cy={lastY} r="1.8" fill={toneColor[tone]} />
    </svg>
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
