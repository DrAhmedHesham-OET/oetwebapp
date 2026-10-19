'use client';

import { useMemo } from 'react';
import Link from 'next/link';
import { usePathname } from 'next/navigation';
import { BookOpen, FilePenLine, FileQuestion, Headphones, Repeat2, Mic } from 'lucide-react';
import { cn } from '@/lib/utils';
import { useEnabledModules } from '@/hooks/use-enabled-modules';

// `tone` tints the idle icon with the sub-test's identity colour (DESIGN.md §2);
// the active module always takes the primary nav state.
const learnerSkillModules = [
  { href: '/reading', label: 'Reading', shortLabel: 'Reading', icon: BookOpen, description: 'Parts A, B, and C', tone: 'bg-skill-reading/10 text-skill-reading' },
  { href: '/listening', label: 'Listening', shortLabel: 'Listening', icon: Headphones, description: 'Audio, notes, and review', tone: 'bg-skill-listening/10 text-skill-listening' },
  { href: '/writing', label: 'Writing', shortLabel: 'Writing', icon: FilePenLine, description: 'Letters and case notes', tone: 'bg-skill-writing/10 text-skill-writing' },
  { href: '/speaking', label: 'Speaking', shortLabel: 'Speaking', icon: Mic, description: 'Roleplay and fluency', tone: 'bg-skill-speaking/10 text-skill-speaking' },
  { href: '/mocks', label: 'Mocks', shortLabel: 'Mocks', icon: FileQuestion, description: 'Timed transfer practice', moduleKey: 'Mocks', tone: 'bg-surface text-muted ring-1 ring-border/70' },
  { href: '/recalls', label: 'Recalls', shortLabel: 'Recalls', icon: Repeat2, description: 'Vocabulary and review', moduleKey: 'Recalls', tone: 'bg-surface text-muted ring-1 ring-border/70' },
] as const;

function isActive(pathname: string | null, href: string) {
  if (!pathname) return false;
  return pathname === href || pathname.startsWith(`${href}/`);
}

export function LearnerSkillSwitcher({
  className,
  compact = false,
  title = 'Switch practice focus',
}: {
  className?: string;
  compact?: boolean;
  title?: string;
}) {
  const pathname = usePathname();
  const { isModuleEnabled, modules: enabledModules } = useEnabledModules(true);
  const enabledModulesKey = enabledModules.join('|');
  const modules = useMemo(
    () => learnerSkillModules.filter((module) => isModuleEnabled('moduleKey' in module ? module.moduleKey : undefined)),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [enabledModulesKey],
  );

  return (
    <nav
      className={cn('rounded-2xl border border-border bg-surface p-3 shadow-sm', className)}
      aria-label="Skill modules"
    >
      <div className="mb-3 flex items-center justify-between gap-3">
        <p className="eyebrow text-muted">{title}</p>
      </div>
      <div
        className={cn(
          // Compact (the skill hubs): one swipeable row of chips on phones instead of a 2-column grid with an
          // orphan chip taking three rows; the right-edge fade says "swipe". The 4px padding keeps focus rings
          // from being clipped by the scroller.
          compact
            ? '-mx-1 -my-1 flex snap-x gap-2 overflow-x-auto px-1 py-1 [-webkit-overflow-scrolling:touch] [mask-image:linear-gradient(to_right,#000_calc(100%_-_1.75rem),transparent)] scrollbar-hide sm:mx-0 sm:my-0 sm:grid sm:grid-cols-3 sm:overflow-visible sm:p-0 sm:[mask-image:none] lg:grid-cols-6'
            : 'grid grid-cols-1 gap-2 sm:grid-cols-2 lg:grid-cols-3',
        )}
      >
        {modules.map((module) => {
          const active = isActive(pathname, module.href);
          const Icon = module.icon;
          return (
            <Link
              key={module.href}
              href={module.href}
              prefetch={false}
              aria-current={active ? 'page' : undefined}
              className={cn(
                'pressable group flex min-h-11 items-center gap-2 rounded-2xl border px-3 py-2 text-start transition-[background-color,border-color,box-shadow,color] duration-200 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2',
                compact && 'shrink-0 snap-start sm:shrink',
                active
                  ? 'border-primary/30 bg-primary/10 text-primary-dark shadow-sm'
                  : 'border-border/70 bg-background-light text-navy hover:border-primary/50 hover-primary',
              )}
            >
              <span className={cn('flex h-8 w-8 shrink-0 items-center justify-center rounded-xl transition-colors', active ? 'bg-primary text-white dark:bg-violet-700' : module.tone)}>
                <Icon className="h-4 w-4" aria-hidden="true" />
              </span>
              <span className="min-w-0">
                <span className="block truncate text-sm font-bold">{compact ? module.shortLabel : module.label}</span>
                {!compact ? <span className="mt-0.5 block truncate text-xs text-muted">{module.description}</span> : null}
              </span>
            </Link>
          );
        })}
      </div>
    </nav>
  );
}
