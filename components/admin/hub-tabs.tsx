'use client';

import { useCallback, useId, type KeyboardEvent, type ReactNode } from 'react';
import { usePathname, useRouter, useSearchParams } from 'next/navigation';

import { cn } from '@/lib/utils';
import { EmbeddedProvider } from '@/components/admin/embedded';
import { useAuth } from '@/contexts/auth-context';
import { hasPermission } from '@/lib/admin-permissions';

export interface HubTab {
  id: string;
  label: string;
  /**
   * Any-of permissions the tab needs. Set it when merged pages had different gates, so the hub
   * shows each viewer only the tabs the old pages would have let them open. The hub's own route
   * permission in `adminRoutePermissionMap` must be the union of these.
   */
  permissions?: string[];
  /** Rendered only while this tab is open, so a hub never loads all of its pages at once. */
  render: () => ReactNode;
}

/**
 * One page, several existing pages as tabs. The open tab lives in the URL (`?view=`), so
 * a tab can be bookmarked and an old URL can redirect straight to it. Pages rendered
 * here are wrapped in `EmbeddedProvider`, which strips their duplicate titles and padding.
 * Needs a <Suspense> above it (useSearchParams).
 */
export function HubTabs({ tabs: allTabs, param = 'view' }: { tabs: HubTab[]; param?: string }) {
  const { user } = useAuth();
  const tabs = allTabs.filter((tab) => !tab.permissions?.length || hasPermission(user?.adminPermissions, ...tab.permissions));
  const router = useRouter();
  const pathname = usePathname();
  const searchParams = useSearchParams();
  const baseId = useId();

  const requested = searchParams?.get(param);
  const active = tabs.find((tab) => tab.id === requested) ?? tabs[0];

  const select = useCallback(
    (id: string) => {
      const next = new URLSearchParams();
      next.set(param, id);
      router.replace(`${pathname}?${next.toString()}`, { scroll: false });
    },
    [param, pathname, router],
  );

  const onKeyDown = (event: KeyboardEvent<HTMLButtonElement>, index: number) => {
    if (event.key !== 'ArrowRight' && event.key !== 'ArrowLeft') return;
    event.preventDefault();
    const step = event.key === 'ArrowRight' ? 1 : tabs.length - 1;
    const target = tabs[(index + step) % tabs.length];
    select(target.id);
    document.getElementById(`${baseId}-tab-${target.id}`)?.focus();
  };

  if (!active) return null;

  return (
    <div className="space-y-5">
      <div role="tablist" aria-label="Views" className="-mx-1 flex gap-0.5 overflow-x-auto border-b border-border px-1">
        {tabs.map((tab, index) => {
          const selected = tab.id === active.id;
          return (
            <button
              key={tab.id}
              id={`${baseId}-tab-${tab.id}`}
              type="button"
              role="tab"
              aria-selected={selected}
              aria-controls={`${baseId}-panel`}
              tabIndex={selected ? 0 : -1}
              onClick={() => select(tab.id)}
              onKeyDown={(event) => onKeyDown(event, index)}
              className={cn(
                'relative inline-flex min-h-11 shrink-0 items-center px-3.5 text-sm font-medium transition-colors',
                'focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-inset',
                selected
                  ? 'text-primary after:absolute after:inset-x-2 after:bottom-0 after:h-0.5 after:rounded-full after:bg-primary'
                  : 'text-muted hover:text-navy',
              )}
            >
              {tab.label}
            </button>
          );
        })}
      </div>
      <div id={`${baseId}-panel`} role="tabpanel" aria-labelledby={`${baseId}-tab-${active.id}`}>
        <EmbeddedProvider>{active.render()}</EmbeddedProvider>
      </div>
    </div>
  );
}
