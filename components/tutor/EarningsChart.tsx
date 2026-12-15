'use client';

import { Bar, BarChart, CartesianGrid, Legend, ResponsiveContainer, Tooltip, XAxis, YAxis } from '@/components/charts/dynamic-recharts';

import type { TutorEarningsLine } from '@/lib/api';
import { Card } from '@/components/ui/card';

export interface EarningsChartProps {
  lines: TutorEarningsLine[];
}

interface MonthBucket {
  month: string; // YYYY-MM
  label: string; // 'Jan 26'
  gross: number;
  net: number;
}

function monthKey(iso: string): string {
  const d = new Date(iso);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`;
}

function monthLabel(key: string): string {
  const [year, month] = key.split('-').map(Number);
  const d = new Date(year, (month ?? 1) - 1, 1);
  return new Intl.DateTimeFormat('en-AU', { month: 'short', year: '2-digit' }).format(d);
}

function bucketRecent(lines: TutorEarningsLine[], monthCount = 6): MonthBucket[] {
  const now = new Date();
  const buckets: MonthBucket[] = [];
  for (let i = monthCount - 1; i >= 0; i--) {
    const d = new Date(now.getFullYear(), now.getMonth() - i, 1);
    const key = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`;
    buckets.push({ month: key, label: monthLabel(key), gross: 0, net: 0 });
  }

  for (const line of lines) {
    const key = monthKey(line.scheduledStartAt);
    const bucket = buckets.find((b) => b.month === key);
    if (bucket) {
      bucket.gross += line.grossUsd;
      bucket.net += line.netUsd;
    }
  }
  return buckets;
}

export function EarningsChart({ lines }: EarningsChartProps) {
  const data = bucketRecent(lines, 6);
  const hasAny = data.some((d) => d.gross > 0 || d.net > 0);

  if (!hasAny) {
    return (
      <div className="flex h-64 items-center justify-center rounded-2xl border border-dashed border-border bg-surface text-sm text-muted">
        No earnings recorded for the last 6 months.
      </div>
    );
  }

  const summary = data
    .map((d) => `${d.label}: gross $${d.gross.toFixed(2)}, net $${d.net.toFixed(2)}`)
    .join('; ');

  // Colours come from the CSS tokens so the chart follows the light and dark themes.
  return (
    <Card padding="none" className="p-4">
      <div role="img" aria-label={`Monthly earnings, last 6 months. ${summary}.`} style={{ width: '100%', height: 280 }}>
        <ResponsiveContainer>
          <BarChart data={data} margin={{ top: 8, right: 12, bottom: 8, left: 8 }}>
            <CartesianGrid strokeDasharray="3 3" stroke="var(--color-border)" />
            <XAxis dataKey="label" tick={{ fontSize: 12, fill: 'var(--color-muted)' }} stroke="var(--color-border)" />
            <YAxis tick={{ fontSize: 12, fill: 'var(--color-muted)' }} stroke="var(--color-border)" tickFormatter={(v) => `$${v}`} />
            <Tooltip
              formatter={(value) => `$${Number(value).toFixed(2)}`}
              contentStyle={{ borderRadius: 12, borderColor: 'var(--color-border)', backgroundColor: 'var(--color-surface)', color: 'var(--color-navy)' }}
              cursor={{ fill: 'var(--color-background-light)' }}
            />
            <Legend wrapperStyle={{ fontSize: 12, color: 'var(--color-muted)' }} />
            <Bar dataKey="gross" fill="var(--color-info)" name="Gross (USD)" radius={[4, 4, 0, 0]} />
            <Bar dataKey="net" fill="var(--color-primary)" name="Net (USD)" radius={[4, 4, 0, 0]} />
          </BarChart>
        </ResponsiveContainer>
      </div>
    </Card>
  );
}
