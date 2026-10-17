'use client';

import Link from 'next/link';
import { usePathname } from 'next/navigation';
import { ChevronDown, LayoutGrid } from 'lucide-react';

import { ADMIN_SECTIONS, resolveAdminPage, type AdminPage } from '@/lib/admin/registry';
import { cn } from '@/lib/utils';
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from '@/components/admin/ui/dropdown-menu';
import { useAdminVisiblePages } from './admin-nav-context';

const tabClass = (active: boolean) =>
  cn(
    'relative inline-flex min-h-11 shrink-0 items-center gap-1.5 px-3 text-sm font-medium transition-colors',
    'focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-inset',
    active
      ? 'text-primary after:absolute after:inset-x-2 after:bottom-0 after:h-0.5 after:rounded-full after:bg-primary'
      : 'text-muted hover:text-navy',
  );

function covers(path: string, entry: AdminPage) {
  return path === entry.href || path.startsWith(`${entry.href}/`);
}

/**
 * The one tab strip every admin page shows under the 6-item menu. It reads the route
 * registry, so a page appears here, on the section overview and in search from one entry.
 */
export function SectionTabs() {
  const pathname = usePathname() ?? '';
  const visible = useAdminVisiblePages();
  const current = resolveAdminPage(pathname);
  if (!current || current.section === 'home') return null;

  const section = ADMIN_SECTIONS.find((candidate) => candidate.id === current.section);
  if (!section) return null;
  const inSection = visible.filter((page) => page.section === section.id);
  const overview = inSection.find((page) => page.kind === 'overview');
  const tabs = inSection.filter((page) => page.kind === 'tab');
  const more = inSection.filter((page) => page.kind === 'more');
  if (tabs.length === 0 && more.length === 0) return null;

  // The longest matching strip entry owns the highlight, so a detail page lights its parent tab.
  const path = pathname.split('?')[0] ?? pathname;
  const owner = [...(overview ? [overview] : []), ...tabs, ...more]
    .filter((page) => covers(path, page))
    .sort((a, b) => b.href.length - a.href.length)[0];
  const moreActive = owner?.kind === 'more';

  return (
    <div className="sticky top-0 z-30 -mx-3 -mt-3 mb-1 border-b border-border bg-background-light px-3 sm:-mx-4 sm:-mt-4 sm:px-4">
      <nav
        aria-label={`${section.label} pages`}
        className="mx-auto flex w-full max-w-[1440px] items-center gap-0.5 overflow-x-auto px-4 sm:px-6 lg:px-8"
      >
        {overview ? (
          <Link
            href={overview.href}
            aria-label={`${section.label} overview`}
            title={`${section.label} overview`}
            aria-current={owner?.href === overview.href ? 'page' : undefined}
            className={tabClass(owner?.href === overview.href)}
          >
            <LayoutGrid className="h-4 w-4" aria-hidden="true" />
          </Link>
        ) : null}
        {tabs.map((page) => {
          const active = owner?.href === page.href;
          return (
            <Link
              key={page.href}
              href={page.href}
              aria-current={active ? 'page' : undefined}
              title={page.label}
              className={tabClass(active)}
            >
              {page.tab ?? page.label}
            </Link>
          );
        })}
        {more.length > 0 ? (
          <DropdownMenu>
            <DropdownMenuTrigger className={tabClass(moreActive)} aria-label={`More ${section.label} pages`}>
              More
              <ChevronDown className="h-3.5 w-3.5" aria-hidden="true" />
            </DropdownMenuTrigger>
            <DropdownMenuContent align="end" className="max-h-80 overflow-y-auto">
              {more.map((page) => (
                <DropdownMenuItem key={page.href} asChild>
                  <Link href={page.href}>{page.label}</Link>
                </DropdownMenuItem>
              ))}
            </DropdownMenuContent>
          </DropdownMenu>
        ) : null}
      </nav>
    </div>
  );
}
