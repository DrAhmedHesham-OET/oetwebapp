'use client';

import type { ReactNode } from 'react';

/**
 * A numbered top-level category heading for the AI Pipelines page (owner directive 2026-10-15). The page is
 * divided into exactly two main categories — API Costs (USD) and Subscription Usage (%) — and every existing
 * section sits inside one of them, so an estimate can never be read as a subscription charge or vice versa.
 */
export function CategoryHeading({
  index,
  title,
  description,
  tone = 'api',
  children,
}: {
  index: number;
  title: string;
  description: string;
  /** api = USD costs (violet); subscription = usage %, never a charge (info/teal-ish). */
  tone?: 'api' | 'subscription';
  children?: ReactNode;
}) {
  const accent = tone === 'api' ? 'var(--admin-primary)' : 'var(--admin-info)';
  return (
    <section aria-label={title} className="rounded-card border border-admin-border bg-admin-bg-surface p-4 shadow-admin-sm">
      <div className="flex items-start gap-3">
        <span
          aria-hidden="true"
          className={`mt-0.5 flex h-7 w-7 shrink-0 items-center justify-center rounded-full text-xs font-bold ${tone === 'api' ? 'text-admin-primary-fg' : 'text-admin-info-fg'}`}
          style={{ backgroundColor: accent }}
        >
          {index}
        </span>
        <div className="min-w-0 space-y-1">
          <h2 className="text-base font-semibold text-admin-fg-strong">{title}</h2>
          <p className="text-sm text-admin-fg-default">{description}</p>
          {children}
        </div>
      </div>
    </section>
  );
}
