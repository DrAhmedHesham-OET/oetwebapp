'use client';

import { cn } from '@/lib/utils';
import Link from 'next/link';
import { usePathname } from 'next/navigation';
import { useMemo } from 'react';
import { motion, useReducedMotionConfig } from 'motion/react';
import { getSurfaceMotion, motionTokens, prefersReducedMotion } from '@/lib/motion';
import { triggerImpactHaptic } from '@/lib/mobile/haptics';
import { useEnabledModules } from '@/hooks/use-enabled-modules';
import { isActive, mobileNavItems, type NavItem } from './sidebar';
import { isExamOrLiveRoute } from './learner-dashboard-route-policy';

/** Mobile bottom navigation (hidden at lg+). Split out of sidebar.tsx. */
export function BottomNav({ className, items = mobileNavItems }: { className?: string; items?: NavItem[] }) {
  const pathname = usePathname();
  const reducedMotion = prefersReducedMotion(useReducedMotionConfig());
  const bottomNavMotion = getSurfaceMotion('overlay', reducedMotion);
  // Only fetch the module list when this nav actually carries module-gated items (learner bottom
  // nav). The admin/tutor bottom nav has none, so this stays a no-op fetch there.
  const hasModuleItems = items.some((item) => Boolean(item.moduleKey));
  const { isModuleEnabled, modules: enabledModules } = useEnabledModules(hasModuleItems);
  const enabledModulesKey = enabledModules.join('|');
  const visibleItems = useMemo(
    () => items.filter((item) => isModuleEnabled(item.moduleKey)),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [items, enabledModulesKey],
  );
  // Keep the column count in step with the visible items so hiding a module leaves no empty cells.
  // Literal class strings so Tailwind's scanner keeps them.
  const gridColsClass =
    { 3: 'grid-cols-3', 4: 'grid-cols-4', 5: 'grid-cols-5', 6: 'grid-cols-6', 7: 'grid-cols-7' }[
      Math.min(7, Math.max(3, visibleItems.length))
    ] ?? 'grid-cols-7';

  // Owner P0 13 Dec 2026: no bottom navigation over a timed attempt. It is the
  // bar that covered the last line of the question on a phone, and the exam
  // shell has its own controls. Desktop is unaffected: this nav is lg:hidden.
  if (isExamOrLiveRoute(pathname)) return null;

  return (
    <motion.nav
      className={cn(
        // Floating pill, centred and capped so it never stretches across a tablet; the surface is
        // near-opaque so page text cannot show through the labels; side offsets honour landscape insets.
        'lg:hidden fixed z-40 mx-auto max-w-md bottom-bar-surface rounded-surface border border-border/60 px-1 py-1 shadow-lg keyboard-safe-floating-bottom',
        'start-[max(0.5rem,var(--safe-area-inset-left))] end-[max(0.5rem,var(--safe-area-inset-right))]',
        className,
      )}
      aria-label="Mobile navigation"
      layout={!reducedMotion}
      {...bottomNavMotion}
    >
      <ul className={cn('grid gap-1', gridColsClass)}>
        {visibleItems.map((item, index) => {
          const active = isActive(pathname, item);
          return (
            <li key={`${index}:${item.href}`}>
              <Link
                href={item.href}
                prefetch={false}
                onClick={() => {
                  void triggerImpactHaptic('LIGHT');
                }}
                className={cn(
                  // px-0.5 + tracking-tight: with seven items on a 375 px phone each cell is ~47 px wide, so the short labels (Home, Listen, Read ...) must not be cut off.
                  'pressable relative flex min-h-12 flex-col items-center justify-center gap-0.5 overflow-hidden rounded-card px-0.5 py-0.5 text-2xs font-semibold leading-none tracking-tight',
                  'focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary',
                  active ? 'text-white shadow-md' : 'text-muted hover-primary',
                )}
                aria-current={active ? 'page' : undefined}
              >
                {/* Always render the active pill: under reduced motion it used to be
                    skipped entirely, leaving the white active label on the glass
                    panel with no violet fill (near-invisible). Reduced motion only
                    drops the shared-layout glide. */}
                {active && (
                  <motion.span
                    aria-hidden="true"
                    className="absolute inset-0 rounded-card bg-primary dark:bg-primary-700"
                    layoutId={reducedMotion ? undefined : 'bottom-nav-active-pill'}
                    transition={reducedMotion ? { duration: motionTokens.duration.instant } : motionTokens.spring.layout}
                  />
                )}
                <div className={cn('relative z-10 rounded-full p-1 transition-colors [&_svg]:h-[18px] [&_svg]:w-[18px]', active ? 'bg-white/15' : 'bg-transparent')}>
                  {item.icon}
                  {/* A ~47px cell has no room for the side menu's "Coming Soon" pill, so an
                      unreleased area gets a dot on its icon and the status in its name. */}
                  {item.statusLabel ? (
                    <span aria-hidden="true" className="absolute -right-0.5 -top-0.5 h-2 w-2 rounded-full bg-primary ring-2 ring-surface" />
                  ) : null}
                </div>
                <span className="relative z-10 block max-w-full truncate" title={item.statusLabel ? `${item.label} (${item.statusLabel})` : item.label}>
                  {item.mobileLabel ?? item.label}
                  {item.statusLabel ? <span className="sr-only"> ({item.statusLabel})</span> : null}
                </span>
              </Link>
            </li>
          );
        })}
      </ul>
    </motion.nav>
  );
}
