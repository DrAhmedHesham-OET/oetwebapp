'use client';

import Link from 'next/link';
import { useQuery } from '@tanstack/react-query';
import { ArrowUpCircle } from 'lucide-react';
import { Button } from '@/components/ui/button';
import {
  classicUpgradeOptions,
  fetchCatalogBundles,
  findCatalogBundle,
  isUpgradeableBundleCode,
} from '@/lib/api/catalog-bundles';
import { useEntitlementSnapshot } from '@/lib/query/hooks';

/**
 * "Explore Upgrade Options" on the learner home for a held Full Course / Crash Course / Classic course (owner correction 10 Nov 2026,
 * replacing the single "Upgrade to ... pay GBP 35" button). It opens the Subscription & Packages catalogue, which shows every tier
 * the learner's profession can legitimately buy with live server prices and says on each card whether it is an upgrade (pay only the
 * difference) or a new purchase at the full price. Nothing here names or computes a price. It reads the same shared entitlement query
 * as the rest of the dashboard and only asks for the bundles list when the held plan can be upgraded, so most learners trigger no
 * extra request.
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
          {heldBundle ? `You hold ${heldBundle.name}.` : 'You hold a Classic course.'} See which courses you can move up to, and what each one costs you.
        </p>
        <div className="mt-3">
          <Button asChild fullWidth>
            <Link href="/subscriptions">
              <ArrowUpCircle className="h-4 w-4" aria-hidden="true" />
              Explore Upgrade Options
            </Link>
          </Button>
        </div>
      </section>
    </div>
  );
}
