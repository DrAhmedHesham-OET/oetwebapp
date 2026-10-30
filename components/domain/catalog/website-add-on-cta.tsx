'use client';

import Link from 'next/link';
import { ArrowRight, ClipboardCheck, Mic2 } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { cn } from '@/lib/utils';

export type WebsiteAddOnKind = 'writing' | 'speaking';

const COPY: Record<WebsiteAddOnKind, { message: string; button: string; href: string }> = {
  writing: {
    message: 'Need more Writing practice? Get additional Writing Assessments on our website.',
    button: 'Explore Writing Packages',
    href: '/ai-packages?tab=separate&skill=writing',
  },
  speaking: {
    message: 'Want more Speaking practice? Try additional Live Virtual Patient Speaking Cards on our website.',
    button: 'Explore Speaking Packages',
    href: '/ai-packages?tab=separate&skill=speaking',
  },
};

/**
 * Writing-facing products (personal Writing letter packages and add-ons, the Writing Crash family, Crash bundles with
 * letters, Double Special, Mega Special) get the Writing call to action; Speaking-facing products (private Speaking
 * sessions, the Speaking Crash, Double Special, Mega Special) get the Speaking one. Keyed on the billing plan/add-on
 * code, so a renamed card keeps the right link.
 */
export function websiteAddOnKindsForCode(code: string | null | undefined): WebsiteAddOnKind[] {
  const value = (code ?? '').trim().toLowerCase().replace(/^plan_/, '');
  if (!value) return [];
  if (value === 'double-special' || value === 'mega-special' || value === 'full-nursing-premium') return ['writing', 'speaking'];
  if (value === 'speaking-crash' || value.startsWith('speaking-1session') || value.startsWith('speaking-2sessions')) {
    return ['speaking'];
  }
  if (
    (value.startsWith('addon-') && value.endsWith('-letters')) ||
    value.startsWith('writing-crash') ||
    value === 'crash-3letters' ||
    value === 'crash-5letters' ||
    value === 'crash-letters' ||
    value === 'crash-complete'
  ) {
    return ['writing'];
  }
  return [];
}

export interface WebsiteAddOnCtaProps {
  kind: WebsiteAddOnKind;
  /** Overrides the default link (the catalogue response carries one per bundle). */
  href?: string;
  className?: string;
}

/** One compact, lavender call to action under a Writing-facing or Speaking-facing product. */
export function WebsiteAddOnCta({ kind, href, className }: WebsiteAddOnCtaProps) {
  const copy = COPY[kind];
  const Icon = kind === 'writing' ? ClipboardCheck : Mic2;
  return (
    <div
      data-testid={`website-add-on-cta-${kind}`}
      className={cn('flex flex-col gap-3 rounded-xl border border-primary/15 bg-lavender/40 px-3 py-3', className)}
    >
      <p className="flex items-start gap-2 text-sm text-navy">
        <Icon className="mt-0.5 h-4 w-4 shrink-0 text-primary" aria-hidden="true" />
        <span className="min-w-0">{copy.message}</span>
      </p>
      <Button asChild variant="outline" size="sm" fullWidth>
        <Link href={href || copy.href}>
          {copy.button} <ArrowRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
        </Link>
      </Button>
    </div>
  );
}

/** Every call to action a product code earns (zero, one, or both for Double/Mega Special). */
export function WebsiteAddOnCtas({ code, className }: { code: string | null | undefined; className?: string }) {
  const kinds = websiteAddOnKindsForCode(code);
  if (kinds.length === 0) return null;
  return (
    <div className={cn('space-y-2', className)}>
      {kinds.map((kind) => (
        <WebsiteAddOnCta key={kind} kind={kind} />
      ))}
    </div>
  );
}
