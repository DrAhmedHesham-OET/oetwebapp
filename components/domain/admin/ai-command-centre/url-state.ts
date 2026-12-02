'use client';

import { useCallback } from 'react';
import { usePathname, useRouter, useSearchParams } from 'next/navigation';

/** Reads and writes a few values of the Command Centre page's query string (the open asset and version) while keeping every other value, including the
 *  hub's own `view` tab. A refresh, the Back button or a pasted link then opens the same item. Needs the hub's <Suspense> above it. */
export function useAccUrlState() {
  const router = useRouter();
  const pathname = usePathname();
  const searchParams = useSearchParams();
  const current = searchParams?.toString() ?? '';

  const get = useCallback((key: string): string | null => new URLSearchParams(current).get(key), [current]);

  const set = useCallback(
    (values: Record<string, string | null | undefined>) => {
      const next = new URLSearchParams(current);
      for (const [key, value] of Object.entries(values)) {
        if (value) next.set(key, value);
        else next.delete(key);
      }
      const query = next.toString();
      if (query === current) return;
      router.replace(`${pathname ?? ''}${query ? `?${query}` : ''}`, { scroll: false });
    },
    [current, pathname, router],
  );

  /** The address of another tab of this page that opens one version there (for example the Review centre). */
  const tabHref = useCallback(
    (view: string, values: Record<string, string | null | undefined> = {}) => {
      const next = new URLSearchParams({ view });
      for (const [key, value] of Object.entries(values)) if (value) next.set(key, value);
      return `${pathname ?? ''}?${next.toString()}`;
    },
    [pathname],
  );

  return { get, set, tabHref };
}
