'use client';

import { getSharedLayoutId, motionTokens } from '@/lib/motion';
import { triggerImpactHaptic } from '@/lib/mobile/haptics';
import { cn } from '@/lib/utils';
import { motion, useReducedMotionConfig } from 'motion/react';
import { type KeyboardEvent, type ReactNode, useId, useRef } from 'react';

export interface Tab {
  id: string;
  label: string;
  icon?: ReactNode;
  count?: number;
}

interface TabsProps {
  tabs: Tab[];
  activeTab: string;
  onChange: (id: string) => void;
  className?: string;
  scrollable?: boolean;
  /** Names the tab list for screen readers when no visible heading does. */
  ariaLabel?: string;
}

export function Tabs({ tabs, activeTab, onChange, className, scrollable = true, ariaLabel }: TabsProps) {
  const reducedMotion = useReducedMotionConfig() ?? false;
  const tabRefs = useRef<Array<HTMLButtonElement | null>>([]);
  // Per-instance id: a shared layoutId made the active pill fly between
  // unrelated tab bars when two were mounted on the same page.
  const pillScope = useId();

  const selectTab = (index: number) => {
    onChange(tabs[index].id);
    requestAnimationFrame(() => tabRefs.current[index]?.focus());
  };

  const handleKeyDown = (event: KeyboardEvent<HTMLButtonElement>, index: number) => {
    // Under right-to-left text the next tab is on the left.
    const rtl = getComputedStyle(event.currentTarget).direction === 'rtl';
    const nextKey = rtl ? 'ArrowLeft' : 'ArrowRight';
    const previousKey = rtl ? 'ArrowRight' : 'ArrowLeft';

    if (event.key === nextKey) {
      event.preventDefault();
      selectTab((index + 1) % tabs.length);
    }

    if (event.key === previousKey) {
      event.preventDefault();
      selectTab((index - 1 + tabs.length) % tabs.length);
    }

    if (event.key === 'Home') {
      event.preventDefault();
      selectTab(0);
    }

    if (event.key === 'End') {
      event.preventDefault();
      selectTab(tabs.length - 1);
    }
  };

  return (
    <div
      className={cn(
        'inline-flex w-full items-center gap-2 rounded-2xl border border-border bg-background-light p-2',
        // The end-edge fade tells the learner the row scrolls (the scrollbar is hidden); it only fades the end padding.
        scrollable ? 'flex-nowrap overflow-x-auto scrollbar-hide [-webkit-overflow-scrolling:touch] [mask-image:linear-gradient(to_right,#000_calc(100%_-_1.75rem),transparent)] rtl:[mask-image:linear-gradient(to_left,#000_calc(100%_-_1.75rem),transparent)]' : 'flex-wrap',
        className,
      )}
      role="tablist"
      aria-label={ariaLabel}
    >
      {tabs.map((tab, index) => (
        <button
          key={tab.id}
          ref={(node) => {
            tabRefs.current[index] = node;
          }}
          id={`tab-${tab.id}`}
          role="tab"
          aria-selected={activeTab === tab.id}
          aria-controls={`tabpanel-${tab.id}`}
          tabIndex={activeTab === tab.id ? 0 : -1}
          onClick={() => {
            if (tab.id !== activeTab) void triggerImpactHaptic('LIGHT');
            onChange(tab.id);
          }}
          onKeyDown={(event) => handleKeyDown(event, index)}
          className={cn(
            'relative flex min-h-11 items-center gap-2 whitespace-nowrap rounded-2xl px-4 py-3 text-sm font-bold transition-[color,background-color,box-shadow] duration-200 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary',
            activeTab === tab.id ? 'text-primary shadow-sm' : 'text-muted hover-primary',
          )}
        >
          {activeTab === tab.id && (
            <motion.span
              layoutId={getSharedLayoutId('tabs-active-pill', pillScope)}
              className="absolute inset-0 rounded-2xl bg-surface shadow-sm"
              transition={reducedMotion ? { duration: motionTokens.duration.instant } : motionTokens.spring.layout}
            />
          )}
          <span className="relative z-10 flex items-center gap-2">
            {tab.icon}
            {tab.label}
            {tab.count !== undefined && (
              <span
                className={cn(
                  'rounded-full px-1.5 py-0.5 text-xs font-bold',
                  activeTab === tab.id ? 'bg-primary/10 text-primary' : 'bg-surface text-muted',
                )}
              >
                {tab.count}
              </span>
            )}
          </span>
        </button>
      ))}
    </div>
  );
}

export function TabPanel({
  id,
  activeTab,
  children,
  className,
}: {
  id: string;
  activeTab: string;
  children: ReactNode;
  className?: string;
}) {
  const reducedMotion = useReducedMotionConfig() ?? false;

  if (id !== activeTab) return null;

  return (
    <motion.div
      role="tabpanel"
      id={`tabpanel-${id}`}
      aria-labelledby={`tab-${id}`}
      className={className}
      initial={reducedMotion ? { opacity: 0 } : { opacity: 0, y: 6 }}
      animate={{ opacity: 1, y: 0 }}
      transition={
        reducedMotion
          ? { duration: motionTokens.duration.instant }
          : {
              duration: motionTokens.duration.fast,
              ease: motionTokens.ease.entrance,
            }
      }
    >
      {children}
    </motion.div>
  );
}
