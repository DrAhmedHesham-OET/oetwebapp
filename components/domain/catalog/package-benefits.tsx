import { CheckCircle2, Sparkles } from 'lucide-react';
import { benefitLevel, cleanBenefit, splitLead, type PackageHighlight } from '@/lib/catalog-benefits';
import { cn } from '@/lib/utils';
import { AccessText } from './access-text';

const LEVEL_CLASS = {
  primary: 'font-bold text-navy',
  secondary: 'font-semibold text-navy',
  support: 'font-normal text-muted',
} as const;

/** The reusable benefit list: green tick plus the approved emphasis level for each line. */
export function PackageBenefitList({ features, className }: { features: readonly string[]; className?: string }) {
  return (
    <ul className={cn('space-y-1.5 text-sm', className)}>
      {features.map((feature, index) => {
        const [title, ...rest] = cleanBenefit(feature).split('\n');
        const sub = rest.join(' ').trim();
        const level = benefitLevel(title);
        const split = splitLead(title);
        return (
          <li key={`${index}-${feature}`} className="flex items-start gap-2">
            <CheckCircle2 className="mt-0.5 h-4 w-4 flex-none text-success-strong" aria-hidden="true" />
            <span className={cn('min-w-0 break-words', LEVEL_CLASS[level], level === 'support' && 'text-xs leading-5')}>
              {split ? (
                <>
                  <strong className="font-bold text-navy">{split.lead}</strong> - <AccessText text={split.rest} />
                </>
              ) : (
                <AccessText text={title} />
              )}
              {sub ? <span className="mt-0.5 block text-xs font-normal leading-relaxed text-muted">{sub}</span> : null}
            </span>
          </li>
        );
      })}
    </ul>
  );
}

export function packageHighlightCardClass(highlight: PackageHighlight): string {
  if (!highlight) return '';
  if (highlight.tone === 'unlimited') return 'border-t-[3px] border-t-[#D4AF37] ring-2 ring-primary/40';
  return highlight.tone === 'subtle' ? 'ring-1 ring-primary/30' : 'ring-2 ring-primary/40';
}

export function PackageHighlightBanner({ highlight }: { highlight: PackageHighlight }) {
  if (!highlight) return null;
  return (
    <div
      className={cn(
        'flex items-center justify-center gap-1.5 px-3 py-1.5 eyebrow',
        highlight.tone === 'subtle' ? 'bg-primary/10 text-primary' : 'bg-primary text-white dark:bg-primary-700',
      )}
    >
      <Sparkles className="h-3.5 w-3.5" aria-hidden="true" /> {highlight.label}
    </div>
  );
}
