import { ReactNode } from 'react';
import { cn } from '@/lib/utils';
import { TrendingUp, TrendingDown, Minus } from 'lucide-react';
import { Card } from './card';

export interface StatTrend {
  value: string | number;
  label?: string;
  direction?: 'up' | 'down' | 'neutral';
}

export interface StatCardProps {
  label: string;
  value: ReactNode;
  icon?: ReactNode;
  trend?: StatTrend;
  hint?: string;
  sparklineData?: number[];
  tone?: 'default' | 'success' | 'warning' | 'danger' | 'info';
  className?: string;
}

function StatSparkline({ data, colorClass = 'text-primary' }: { data: number[]; colorClass?: string }) {
  if (!data || data.length < 2) return null;
  const min = Math.min(...data);
  const max = Math.max(...data);
  const range = max - min || 1;
  const width = 100;
  const height = 32;

  const points = data
    .map((val, i) => {
      const x = (i / (data.length - 1)) * width;
      const y = height - ((val - min) / range) * height;
      return `${x},${y}`;
    })
    .join(' ');

  return (
    <svg 
      viewBox={`-2 -2 ${width + 4} ${height + 4}`} 
      preserveAspectRatio="none" 
      className={cn('overflow-visible h-8 w-20', colorClass)}
    >
      <polyline
        fill="none"
        stroke="currentColor"
        strokeWidth="2.5"
        strokeLinecap="round"
        strokeLinejoin="round"
        points={points}
      />
    </svg>
  );
}

export function StatCard({
  label,
  value,
  icon,
  trend,
  sparklineData,
  tone = 'default',
  hint,
  className,
}: StatCardProps) {
  // Define tone colors aligned to the modern high-contrast design system
  const toneMap = {
    default: {
      border: 'border border-border dark:border-border/60',
      bg: 'bg-surface',
      text: 'text-navy dark:text-white',
      label: 'text-muted dark:text-muted',
      iconFill: 'bg-primary/10 dark:bg-primary/20',
      iconText: 'text-primary dark:text-primary',
      trendUp: 'text-success-strong',
      trendDown: 'text-danger-strong',
      trendNeutral: 'text-muted dark:text-muted',
      sparkline: 'text-primary/40 dark:text-primary/60',
    },
    success: {
      border: 'border border-success/30 dark:border-success/30',
      bg: 'bg-success/5 dark:bg-success/10',
      text: 'text-success-strong',
      label: 'text-success-strong',
      iconFill: 'bg-success/20 dark:bg-success/20',
      iconText: 'text-success-strong',
      trendUp: 'text-success-strong',
      trendDown: 'text-danger-strong',
      trendNeutral: 'text-success-strong',
      sparkline: 'text-success-strong/40 dark:text-success-strong/50',
    },
    warning: {
      border: 'border border-warning/30 dark:border-warning/30',
      bg: 'bg-warning/5 dark:bg-warning/10',
      text: 'text-warning-strong',
      label: 'text-warning-strong',
      iconFill: 'bg-warning/20 dark:bg-warning/20',
      iconText: 'text-warning-strong',
      trendUp: 'text-danger-strong',
      trendDown: 'text-success-strong',
      trendNeutral: 'text-warning-strong',
      sparkline: 'text-warning-strong/50',
    },
    danger: {
      border: 'border border-danger/30 dark:border-danger/30',
      bg: 'bg-danger/5 dark:bg-danger/10',
      text: 'text-danger-strong',
      label: 'text-danger-strong',
      iconFill: 'bg-danger/20 dark:bg-danger/20',
      iconText: 'text-danger-strong',
      trendUp: 'text-danger-strong',
      trendDown: 'text-success-strong',
      trendNeutral: 'text-danger-strong',
      sparkline: 'text-danger-strong/40 dark:text-danger-strong/50',
    },
    info: {
      border: 'border border-info/30 dark:border-info/30',
      bg: 'bg-info/5 dark:bg-info/10',
      text: 'text-info dark:text-info',
      label: 'text-info',
      iconFill: 'bg-info/20 dark:bg-info/20',
      iconText: 'text-info dark:text-info',
      trendUp: 'text-success-strong',
      trendDown: 'text-danger-strong',
      trendNeutral: 'text-info',
      sparkline: 'text-info/40 dark:text-info/50',
    },
  };

  const activeTone = toneMap[tone];

  return (
    <Card 
      className={cn(
        'relative overflow-hidden flex flex-col p-3 shadow-sm rounded-2xl',
        activeTone.border,
        activeTone.bg,
        className
      )}
    >
      {/* Top Header: Label & Icon */}
      <div className="flex items-start justify-between gap-2">
        <p className={cn('eyebrow min-w-0 break-words', activeTone.label)}>
          {label}
        </p>
        {icon && (
          <div className={cn('flex h-5 w-5 shrink-0 items-center justify-center rounded-md', activeTone.iconFill, activeTone.iconText)}>
            {/* Clone icon to enforce smaller size */}
            <div className="[&>svg]:h-3.5 [&>svg]:w-3.5">{icon}</div>
          </div>
        )}
      </div>

      {/* Main Content: Value & Sparkline */}
      <div className="mt-2 flex items-end justify-between flex-1 gap-2">
        <div className="min-w-0">
          <div className={cn('break-words text-xl font-bold tracking-tight tabular-nums', activeTone.text)}>
            {value}
          </div>
          
          {/* Trend Data */}
          {trend && (
            <div className="mt-0.5 flex items-center gap-1 text-xs font-medium">
              {trend.direction === 'up' ? (
                <TrendingUp className={cn('h-3 w-3 shrink-0', activeTone.trendUp)} />
              ) : trend.direction === 'down' ? (
                <TrendingDown className={cn('h-3 w-3 shrink-0', activeTone.trendDown)} />
              ) : (
                <Minus className={cn('h-3 w-3 shrink-0', activeTone.trendNeutral)} />
              )}
              <span className={cn('truncate',
                trend.direction === 'up' ? activeTone.trendUp : 
                trend.direction === 'down' ? activeTone.trendDown : 
                activeTone.trendNeutral
              )}>
                {trend.value}
              </span>
              {trend.label && (
                <span className={cn('ml-0.5 text-2xs uppercase truncate', activeTone.label)}>
                  {trend.label}
                </span>
              )}
            </div>
          )}
        </div>

        {/* Sparkline (Right-aligned) */}
        {sparklineData && sparklineData.length > 1 && (
          <div className="shrink-0 -mb-1 pb-1 flex flex-col justify-end w-12">
            <StatSparkline data={sparklineData} colorClass={activeTone.sparkline} />
          </div>
        )}
      </div>

      {/* Hint Text */}
      {hint && (
        <div className={cn('mt-1.5 text-2xs font-medium leading-tight line-clamp-2', activeTone.label)}>
          {hint}
        </div>
      )}
    </Card>
  );
}
