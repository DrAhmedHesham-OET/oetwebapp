'use client';

import Link from 'next/link';
import { useCallback, useState } from 'react';
import { useRouter } from 'next/navigation';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Check, X } from 'lucide-react';
import { Button, Modal } from '@/components/ui';
import {
  acknowledgeAccessConfirmations,
  fetchPendingAccessConfirmations,
  type AccessConfirmationItem,
} from '@/lib/api/access-activations';
import { queryKeys } from '@/lib/query/keys';

/** Newly activated access is "Access Granted"; every modification is "Your Access Has Been Updated". */
function isGrant(items: AccessConfirmationItem[]): boolean {
  return items.every((item) => item.label === 'new');
}

function headingFor(items: AccessConfirmationItem[]): string {
  return isGrant(items) ? 'Your access is now active!' : 'Your access has been updated';
}

function leadFor(items: AccessConfirmationItem[]): string {
  if (!isGrant(items)) {
    if (items.every((item) => item.label === 'restored')) {
      return 'Your access has been restored and is ready to use.';
    }
    if (items.every((item) => item.label === 'extended')) {
      return 'Your access end date has been updated.';
    }
    return 'Here is what has changed on your account.';
  }
  // A credits-only package is never described as course content.
  if (items.every((item) => item.category === 'assessment')) {
    return 'Your new practice and assessments have been added to your account and are ready to use.';
  }
  return items.length > 1
    ? 'Your new learning packages have been added to your account and are ready to use.'
    : 'Your new learning package has been added to your account and is ready to use.';
}

/**
 * The one-time "Your access is now active" confirmation, shown on the first dashboard visit after a grant. Whether it
 * has been seen is stored on the SERVER (per activation), so it never replays on a refresh or on another device, and
 * a new separate activation produces a new confirmation. Dismissing it only closes the popup: the same message stays
 * in the notification bell.
 */
export function AccessGrantedModal({ userId, enabled }: { userId: string; enabled: boolean }) {
  const router = useRouter();
  const queryClient = useQueryClient();
  // Ids closed in this tab, so a slow refetch cannot flash the popup back open.
  const [handled, setHandled] = useState<ReadonlySet<string>>(() => new Set());

  const query = useQuery({
    queryKey: queryKeys.dashboard.accessConfirmations(userId),
    queryFn: fetchPendingAccessConfirmations,
    enabled,
    staleTime: 10_000,
    refetchOnWindowFocus: true,
    // A grant made while the learner is on the dashboard appears within half a minute even if the live channel is down.
    refetchInterval: 30_000,
  });

  const items = (query.data?.items ?? []).filter((item) => !handled.has(item.id));

  const acknowledge = useCallback(
    async (ids: string[]) => {
      if (ids.length === 0) return;
      setHandled((previous) => new Set([...previous, ...ids]));
      try {
        await acknowledgeAccessConfirmations(ids);
      } catch {
        // The popup is already closed; if the call failed the server keeps it open for the next visit.
      } finally {
        void queryClient.invalidateQueries({ queryKey: queryKeys.dashboard.accessConfirmations(userId) });
      }
    },
    [queryClient, userId],
  );

  const closeAll = useCallback(() => {
    void acknowledge(items.map((item) => item.id));
  }, [acknowledge, items]);

  const single = items.length === 1 ? items[0] : null;

  const openSingle = useCallback(async () => {
    if (!single) return;
    await acknowledge([single.id]);
    router.push(single.actionPath);
  }, [acknowledge, router, single]);

  if (items.length === 0) return null;

  return (
    <Modal open onClose={closeAll} ariaLabel="Access granted" size="sm" bodyClassName="p-0 sm:p-0">
      <div className="relative px-5 pb-5 pt-6 text-center sm:px-7" data-testid="access-granted-modal">
        <button
          type="button"
          onClick={closeAll}
          aria-label="Close"
          className="touch-target absolute right-3 top-3 rounded-xl p-2 text-muted transition-colors hover:bg-background-light hover:text-navy focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
        >
          <X className="h-5 w-5" aria-hidden="true" />
        </button>

        <span className="mx-auto flex h-14 w-14 items-center justify-center rounded-full bg-success/10 text-success-strong">
          <Check className="h-7 w-7" aria-hidden="true" />
        </span>
        <p className="mt-3 text-3xs font-bold uppercase tracking-[0.18em] text-success-strong">
          {isGrant(items) ? 'Access granted' : 'Access updated'}
        </p>
        <h2 className="mt-1 text-xl font-bold text-navy">{headingFor(items)}</h2>
        <p className="mt-2 text-sm text-muted">{leadFor(items)}</p>

        <ul className="mt-4 space-y-2 text-left">
          {items.map((item) => (
            <li
              key={item.id}
              className="flex items-center gap-3 rounded-2xl border border-primary/20 bg-lavender/40 px-3 py-3"
            >
              <span
                aria-hidden="true"
                className="flex h-9 w-9 shrink-0 items-center justify-center rounded-xl bg-lavender text-sm font-bold text-primary"
              >
                {item.productName.trim().charAt(0).toUpperCase() || 'A'}
              </span>
              <div className="min-w-0 flex-1">
                <p className="break-words text-sm font-bold text-navy">{item.productName}</p>
                {item.changes.length > 0 ? (
                  <ul className="mt-1 list-disc space-y-0.5 pl-4 text-xs text-muted">
                    {item.changes.map((change) => (
                      <li key={change} className="break-words">{change}</li>
                    ))}
                  </ul>
                ) : (
                  <p className="text-xs text-muted">
                    Status: {item.label === 'new' ? 'Active' : item.label === 'restored' ? 'Restored' : 'Updated'} &middot; Available in your dashboard
                  </p>
                )}
              </div>
              {single ? null : (
                <Link
                  href={item.actionPath}
                  onClick={() => void acknowledge([item.id])}
                  className="touch-expand shrink-0 rounded-lg px-2 py-1.5 text-xs font-semibold text-primary hover:bg-primary/10"
                >
                  {item.actionLabel} <span aria-hidden="true">&rsaquo;</span>
                </Link>
              )}
            </li>
          ))}
        </ul>

        <div className="mt-5 flex flex-wrap items-center justify-center gap-2">
          {single ? (
            <Button type="button" onClick={() => void openSingle()}>
              {single.actionLabel} &rarr;
            </Button>
          ) : null}
          <Button type="button" variant="outline" onClick={closeAll}>
            View later
          </Button>
        </div>
        <p className="mt-3 text-xs text-muted">This update is also saved in your Notifications.</p>
      </div>
    </Modal>
  );
}
