import type { PerformanceResult } from '@/lib/api/performance';

/** Fewer comparable results than this and a line says nothing: the trend is simply not drawn. */
export const MIN_TREND_RESULTS = 3;

/**
 * A small trend of the last valid results (oldest to newest) on the 0-500 scale, with the learner's own target as a dashed
 * line. It only exists when at least {@link MIN_TREND_RESULTS} comparable results exist; otherwise nothing is drawn.
 */
export function MiniTrend({
  recentNewestFirst,
  target,
  label,
}: {
  recentNewestFirst: PerformanceResult[];
  target: number | null;
  label: string;
}) {
  if (recentNewestFirst.length < MIN_TREND_RESULTS) return null;

  const results = [...recentNewestFirst].reverse();
  const width = 160;
  const height = 44;
  const pad = 6;
  const values = results.map((result) => result.score);
  const lo = Math.max(0, Math.min(...values, target ?? Infinity) - 25);
  const hi = Math.min(500, Math.max(...values, target ?? -Infinity) + 25);
  const span = Math.max(1, hi - lo);
  const x = (index: number) => pad + (index * (width - pad * 2)) / Math.max(1, results.length - 1);
  const y = (value: number) => height - pad - ((value - lo) * (height - pad * 2)) / span;
  const points = results.map((result, index) => `${x(index).toFixed(1)},${y(result.score).toFixed(1)}`).join(' ');

  return (
    <svg
      role="img"
      aria-label={`${label}: last ${results.length} results ${values.join(', ')} out of 500`}
      viewBox={`0 0 ${width} ${height}`}
      className="h-11 w-40 shrink-0 text-primary"
    >
      {target != null ? (
        <line
          x1={pad}
          x2={width - pad}
          y1={y(target)}
          y2={y(target)}
          stroke="currentColor"
          strokeOpacity="0.35"
          strokeDasharray="3 3"
        />
      ) : null}
      <polyline points={points} fill="none" stroke="currentColor" strokeWidth="2" strokeLinejoin="round" strokeLinecap="round" />
      {results.map((result, index) => (
        <circle key={result.id} cx={x(index)} cy={y(result.score)} r="2.5" fill="currentColor" />
      ))}
    </svg>
  );
}
