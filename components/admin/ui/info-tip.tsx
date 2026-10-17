'use client';

import * as React from 'react';
import * as Popover from '@radix-ui/react-popover';
import { Info } from 'lucide-react';

import { cn } from '@/lib/utils';

/**
 * A small "i" that opens help text on hover-less devices too (tap, Enter or Space).
 * Page intros live here instead of as paragraphs under every title.
 */
export function InfoTip({
  children,
  label = 'About this page',
  className,
}: {
  children: React.ReactNode;
  label?: string;
  className?: string;
}) {
  return (
    <Popover.Root>
      <Popover.Trigger asChild>
        <button
          type="button"
          aria-label={label}
          className={cn(
            'inline-flex h-9 w-9 shrink-0 items-center justify-center rounded-full text-admin-fg-muted transition-colors',
            'hover:bg-admin-bg-subtle hover:text-admin-fg-default',
            'focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--admin-primary)]',
            className,
          )}
        >
          <Info className="h-4 w-4" aria-hidden="true" />
        </button>
      </Popover.Trigger>
      <Popover.Portal>
        <Popover.Content
          side="bottom"
          align="start"
          sideOffset={6}
          collisionPadding={12}
          style={{ zIndex: 70 }}
          className="max-w-xs rounded-admin-lg border border-admin-border bg-admin-bg-surface p-3 text-sm leading-snug text-admin-fg-default shadow-admin-lg focus-visible:outline-none"
        >
          {children}
        </Popover.Content>
      </Popover.Portal>
    </Popover.Root>
  );
}
