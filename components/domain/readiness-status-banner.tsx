import Link from 'next/link';
import { ArrowRight, ShieldCheck } from 'lucide-react';
import type { PerformanceStatus } from '@/lib/api/performance';
import { PerformanceStatusBadge } from '@/components/domain/performance/performance-status';

interface ReadinessStatusBannerProps {
  headline: string | null;
  status: PerformanceStatus | null;
  loading?: boolean;
}

/**
 * Shown after a mock: where the learner stands now, as an evidence status against their own targets. It replaced the old
 * "readiness went up to 73 (+3)" banner, because that number was never validated and must not be shown to a learner.
 */
export function ReadinessStatusBanner({ headline, status, loading = false }: ReadinessStatusBannerProps) {
  if (!loading && (!headline || !status)) return null;
  return (
    <div className="flex items-center justify-between gap-3 rounded-2xl border border-border bg-background-light p-4 shadow-sm">
      <div className="flex min-w-0 items-center gap-3">
        <ShieldCheck className="h-5 w-5 shrink-0 text-primary" aria-hidden="true" />
        <div className="min-w-0">
          <p className="text-sm font-bold text-navy">{loading ? 'Updating after this mock…' : headline}</p>
          {status ? <PerformanceStatusBadge status={status} className="mt-1" /> : null}
        </div>
      </div>
      <Link
        href="/readiness"
        className="hover-primary -me-2 inline-flex min-h-11 shrink-0 items-center gap-1.5 rounded-control px-2 text-xs font-bold text-primary transition-colors"
      >
        See why <ArrowRight className="h-3.5 w-3.5 rtl:rotate-180" aria-hidden="true" />
      </Link>
    </div>
  );
}
