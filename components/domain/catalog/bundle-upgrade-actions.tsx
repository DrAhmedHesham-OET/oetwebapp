'use client';

import Link from 'next/link';
import { useQuery } from '@tanstack/react-query';
import { ArrowUpCircle } from 'lucide-react';
import { Button } from '@/components/ui/button';
import {
  bundleUpgradeCheckoutHref,
  classicUpgradeOptions,
  fetchCatalogBundles,
  findCatalogBundle,
  isUpgradeableBundleCode,
} from '@/lib/api/catalog-bundles';
import { formatPrice } from '@/lib/catalog-presentation';
import { useEntitlementSnapshot } from '@/lib/query/hooks';

/**
 * "Upgrade" on the learner home for a held Full Course / Crash Course bundle (owner brief 28 Oct 2026). Each button
 * opens the normal checkout review with a `plan_upgrade` quote to the next tier: the server prices the difference
 * (GBP 25, 55 or 80 for the Full family; 25 or 50 for Crash), the learner keeps everything they have, and nothing
 * here computes a price. It reads the same shared entitlement query as the rest of the dashboard and only asks for
 * the bundles list when the held plan can be a bundle, so most learners trigger no extra request.
 */
export function BundleUpgradeActions({ userId, enabled }: { userId: string; enabled: boolean }) {
  const entitlement = useEntitlementSnapshot(userId, { enabled }).data ?? null;
  const heldPlanCode = entitlement?.hasEligibleSubscription ? entitlement.planCode : null;
  const mayUpgrade = isUpgradeableBundleCode(heldPlanCode);
  const bundlesQuery = useQuery({
    queryKey: ['catalog', 'bundles'],
    queryFn: fetchCatalogBundles,
    enabled: enabled && mayUpgrade,
    staleTime: 60_000,
  });

  const heldBundle = mayUpgrade ? findCatalogBundle(bundlesQuery.data, heldPlanCode) : null;
  // A held Classic course is not a bundle: its pay-the-difference move comes from the server's own price gap.
  const classic = mayUpgrade && !heldBundle ? classicUpgradeOptions(bundlesQuery.data, heldPlanCode) : [];
  const upgrades = heldBundle ? heldBundle.upgrades : classic;
  if (upgrades.length === 0) return null;
  const currency = bundlesQuery.data?.currency ?? heldBundle?.currency ?? 'GBP';

  return (
    // Hidden inside the iOS shell like every other purchase surface (App Store compliance, IosPurchaseGate).
    <div className="ios-gate-children contents">
      <section
        aria-label="Upgrade your course"
        data-testid="bundle-upgrade-actions"
        className="mt-4 rounded-2xl border border-primary/20 bg-lavender/30 px-4 py-4 shadow-sm sm:px-5"
      >
        <h2 className="text-sm font-bold text-navy">Upgrade your course</h2>
        <p className="mt-0.5 text-xs text-muted">
          {heldBundle ? `You hold ${heldBundle.name}.` : 'You hold a Classic course.'} Pay only the difference and keep your progress and remaining balances.
        </p>
        <ul className="mt-3 flex flex-col gap-2 sm:flex-row sm:flex-wrap">
          {upgrades.map((upgrade) => (
            <li key={upgrade.toCode} className="sm:min-w-[16rem] sm:flex-1">
              <Button asChild fullWidth>
                <Link href={bundleUpgradeCheckoutHref(upgrade.toCode)}>
                  <ArrowUpCircle className="h-4 w-4" aria-hidden="true" />
                  <span className="min-w-0 break-words text-start">
                    Upgrade to {upgrade.toName}, pay {formatPrice(upgrade.difference, currency)}
                  </span>
                </Link>
              </Button>
            </li>
          ))}
        </ul>
      </section>
    </div>
  );
}
