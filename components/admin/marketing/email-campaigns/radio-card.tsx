'use client';

import type { ReactNode } from 'react';

import { cn } from '@/lib/utils';

/** One labelled choice in a radio group: the whole card is the click target, the title is the accessible name. */
export function RadioCard({
  name,
  value,
  checked,
  onSelect,
  title,
  help,
  disabled,
  className,
}: {
  name: string;
  value: string;
  checked: boolean;
  onSelect: (value: string) => void;
  title: ReactNode;
  help?: ReactNode;
  disabled?: boolean;
  className?: string;
}) {
  return (
    <label
      className={cn(
        'flex items-start gap-2.5 rounded-admin border p-3 text-sm',
        checked ? 'border-[var(--admin-primary)] bg-[var(--admin-primary-tint)]' : 'border-admin-border bg-admin-bg-surface',
        disabled ? 'cursor-not-allowed opacity-60' : 'cursor-pointer',
        className,
      )}
    >
      <input
        type="radio"
        name={name}
        value={value}
        checked={checked}
        disabled={disabled}
        onChange={() => onSelect(value)}
        className="mt-0.5 h-4 w-4 shrink-0 accent-[var(--admin-primary)]"
      />
      <span className="min-w-0">
        <span className="block font-medium text-admin-fg-strong">{title}</span>
        {help ? <span className="mt-0.5 block text-xs text-admin-fg-muted">{help}</span> : null}
      </span>
    </label>
  );
}
