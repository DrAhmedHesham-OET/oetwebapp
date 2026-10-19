import { cn } from '@/lib/utils';

/* Skeleton Loader */
interface SkeletonProps {
  className?: string;
  variant?: 'text' | 'rectangle' | 'circle';
  width?: string | number;
  height?: string | number;
  lines?: number;
  /** Set when a parent already exposes the loading status, so it is announced once. */
  'aria-hidden'?: boolean | 'true' | 'false';
}

export function Skeleton({ className, variant = 'rectangle', width, height, lines, 'aria-hidden': ariaHidden }: SkeletonProps) {
  const pulseClassName = 'motion-safe:animate-pulse motion-reduce:animate-none';

  if (lines && lines > 1) {
    return (
      <div className={cn('flex flex-col gap-2', className)} role="status" aria-busy="true" aria-label="Loading" aria-hidden={ariaHidden}>
        {Array.from({ length: lines }).map((_, i) => (
          <div
            key={i}
            className={cn('rounded-xl bg-border/80 dark:bg-border/50', pulseClassName, i === lines - 1 && 'w-3/4')}
            style={{ height: height ?? 16 }}
          />
        ))}
      </div>
    );
  }

  const variantStyles = {
    text: 'h-4 rounded',
    rectangle: 'rounded',
    circle: 'rounded-full',
  } as const;

  return (
    <div
      className={cn('bg-border/80 dark:bg-border/50', pulseClassName, variantStyles[variant], className)}
      style={{ width, height }}
      role="status"
      aria-busy="true"
      aria-label="Loading"
      aria-hidden={ariaHidden}
    />
  );
}

/* Card Skeleton */
export function CardSkeleton({ className }: { className?: string }) {
  return (
    <div
      className={cn('rounded-surface border border-border bg-surface p-5 shadow-sm', className)}
      role="status"
      aria-busy="true"
      aria-label="Loading card"
    >
      <Skeleton variant="text" className="mb-3 h-5 w-1/3" aria-hidden="true" />
      <Skeleton lines={3} className="mb-4" aria-hidden="true" />
      <div className="flex gap-2" aria-hidden="true">
        <Skeleton className="h-10 w-24 rounded-2xl" />
        <Skeleton className="h-10 w-24 rounded-2xl" />
      </div>
    </div>
  );
}

/* Page Skeleton */
export function PageSkeleton({ className }: { className?: string }) {
  return (
    <div
      className={cn('flex flex-col gap-8', className)}
      role="status"
      aria-busy="true"
      aria-label="Loading page"
    >
      {/* Same mobile sizes as LearnerPageHero (px-3 py-3, 32px icon, chips in a row) so the swap does not shift. */}
      <div className="rounded-2xl border border-border bg-surface px-3 py-3 shadow-sm sm:rounded-surface sm:px-6 sm:py-6" aria-hidden="true">
        <div className="flex items-start gap-2.5 sm:gap-4">
          <Skeleton variant="circle" className="h-8 w-8 sm:h-12 sm:w-12" />
          <div className="min-w-0 flex-1 space-y-2 sm:space-y-3">
            <Skeleton className="h-3 w-32 rounded-full" />
            <Skeleton className="h-6 w-80 max-w-full sm:h-8" />
            <Skeleton lines={2} className="max-w-2xl" />
          </div>
        </div>
        <div className="mt-2.5 flex flex-wrap gap-1.5 sm:mt-4 sm:gap-2.5">
          <Skeleton className="h-11 min-w-0 flex-1 basis-[108px] rounded-xl sm:h-14 sm:basis-[140px] sm:rounded-2xl" />
          <Skeleton className="h-11 min-w-0 flex-1 basis-[108px] rounded-xl sm:h-14 sm:basis-[140px] sm:rounded-2xl" />
          <Skeleton className="h-11 min-w-0 flex-1 basis-[108px] rounded-xl sm:h-14 sm:basis-[140px] sm:rounded-2xl" />
        </div>
      </div>
      <div className="grid grid-cols-1 gap-4 md:grid-cols-2 lg:grid-cols-3" aria-hidden="true">
        <CardSkeleton />
        <CardSkeleton />
        <CardSkeleton />
      </div>
    </div>
  );
}
