'use client';

import Link from 'next/link';
import { ArrowRight } from 'lucide-react';

import { ADMIN_SECTIONS, type AdminSectionId } from '@/lib/admin/registry';
import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { Card } from '@/components/admin/ui/card';
import { PageHeader } from '@/components/admin/ui/page-header';
import { useAdminVisiblePages } from './admin-nav-context';

/** Section launchpad: one tile per page the viewer may open, no prose. */
export function SectionHome({ section }: { section: AdminSectionId }) {
  const visible = useAdminVisiblePages();
  const definition = ADMIN_SECTIONS.find((candidate) => candidate.id === section);
  if (!definition) return null;

  const pages = visible.filter((page) => page.section === section);
  const main = pages.filter((page) => page.kind === 'tab');
  const extra = pages.filter((page) => page.kind === 'more');
  const rest = pages.filter((page) => page.kind === 'page');

  return (
    <AdminPageShell mainAriaLabel={`${definition.label} overview`}>
      <PageHeader title={definition.label} />

      {main.length > 0 ? (
        <ul className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-4" aria-label={`${definition.label} main pages`}>
          {main.map((page) => (
            <li key={page.href}>
              <Card asChild interactive className="h-full">
                <Link href={page.href} className="group flex h-full min-h-28 flex-col justify-between p-4">
                  <span className="inline-flex h-10 w-10 items-center justify-center rounded-full bg-[var(--admin-primary-tint)] text-[var(--admin-primary)]">
                    {definition.icon}
                  </span>
                  <span className="mt-4 flex items-center justify-between gap-2">
                    <span className="text-sm font-semibold text-admin-fg-strong">{page.tab ?? page.label}</span>
                    <ArrowRight
                      className="h-4 w-4 shrink-0 text-admin-fg-muted transition-transform group-hover:translate-x-0.5 motion-reduce:transition-none"
                      aria-hidden="true"
                    />
                  </span>
                </Link>
              </Card>
            </li>
          ))}
        </ul>
      ) : null}

      {extra.length > 0 ? (
        <ul className="grid grid-cols-1 gap-2 sm:grid-cols-2 lg:grid-cols-3" aria-label={`More ${definition.label} pages`}>
          {extra.map((page) => (
            <li key={page.href}>
              <Card asChild interactive>
                <Link href={page.href} className="flex min-h-11 items-center justify-between gap-2 px-4 py-2.5 text-sm font-medium text-admin-fg-strong">
                  {page.label}
                  <ArrowRight className="h-4 w-4 shrink-0 text-admin-fg-muted" aria-hidden="true" />
                </Link>
              </Card>
            </li>
          ))}
        </ul>
      ) : null}

      {rest.length > 0 ? (
        <details className="group rounded-admin-lg border border-admin-border bg-admin-bg-surface px-4 py-3">
          <summary className="cursor-pointer text-sm font-medium text-admin-fg-muted">All pages · {rest.length}</summary>
          <ul className="mt-3 flex flex-wrap gap-2">
            {rest.map((page) => (
              <li key={page.href}>
                <Link
                  href={page.href}
                  className="inline-flex min-h-9 items-center rounded-full border border-admin-border px-3 text-xs font-medium text-admin-fg-default hover:border-[var(--admin-primary)] hover:text-[var(--admin-primary)]"
                >
                  {page.label}
                </Link>
              </li>
            ))}
          </ul>
        </details>
      ) : null}
    </AdminPageShell>
  );
}
