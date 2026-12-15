'use client';

import { Globe, Landmark, PoundSterling } from 'lucide-react';
import { cn } from '@/lib/utils';
import { CHECKOUT_ROUTES, type PayRoute } from '@/lib/billing/checkout-routes';
import { EgyptPaymentMethods } from './egypt-payment-methods';
import { UkBankTransfer } from './uk-bank-transfer';

export type { PayRoute } from '@/lib/billing/checkout-routes';

interface CheckoutPayRegionProps {
  value: PayRoute;
  onChange: (value: PayRoute) => void;
  egyptHref: string;
  /** Pre-filled link to /billing/manual-payment for uploading an offline transfer receipt. */
  manualPaymentHref?: string;
  disabled?: boolean;
  /**
   * The card / wallet gateway picker and its on-page payment flow. Rendered inside "Pay globally", and also
   * inside "Pay inside Egypt" when `egyptHasGateways`.
   */
  children: React.ReactNode;
  /** The admin switched on at least one gateway for Inside Egypt: show the picker there too. */
  egyptHasGateways?: boolean;
  /** Route summaries, built from the admin's gateway order. */
  subtitles?: Partial<Record<PayRoute, string>>;
  /**
   * Ads orders only (owner, 2 Dec 2026): the categories that charge the order's own currency. Omitted for every other
   * order, which always gets all three.
   */
  routes?: readonly PayRoute[];
}

const GRID_COLUMNS = ['sm:grid-cols-1', 'sm:grid-cols-1', 'sm:grid-cols-2', 'sm:grid-cols-3'] as const;

const ROUTE_ICONS: Record<PayRoute, React.ReactNode> = {
  global: <Globe className="h-5 w-5" />,
  egypt: <Landmark className="h-5 w-5" />,
  uk: <PoundSterling className="h-5 w-5" />,
};

/**
 * The three payment categories, ALWAYS rendered: the product being bought, the gateway priority and the
 * health of any one gateway decide what is INSIDE a category, never whether the category exists.
 */
export function CheckoutPayRegion({
  value,
  onChange,
  egyptHref,
  manualPaymentHref,
  disabled,
  children,
  egyptHasGateways,
  subtitles,
  routes,
}: CheckoutPayRegionProps) {
  const shown = routes?.length ?? CHECKOUT_ROUTES.length;
  return (
    <div>
      <div className={cn('grid grid-cols-1 gap-3', GRID_COLUMNS[Math.min(shown, 3)])} role="group" aria-label="Payment routes">
        {CHECKOUT_ROUTES.map((route) => routes && !routes.includes(route.id) ? null : (
          <RegionCard
            key={route.id}
            routeId={route.id}
            active={value === route.id}
            onClick={() => onChange(route.id)}
            icon={ROUTE_ICONS[route.id]}
            title={route.title}
            subtitle={subtitles?.[route.id] ?? route.fallbackSubtitle}
          />
        ))}
      </div>

      <div className="mt-5">
        {value === 'global' ? (
          <div className="space-y-4">{children}</div>
        ) : value === 'egypt' ? (
          <div className="space-y-4">
            {egyptHasGateways ? (
              <>
                {children}
                <Divider label="Or pay with a local method" />
              </>
            ) : null}
            <EgyptPaymentMethods egyptHref={egyptHref} disabled={disabled} />
          </div>
        ) : (
          <UkBankTransfer uploadHref={manualPaymentHref} defaultOpen />
        )}
      </div>
    </div>
  );
}

function RegionCard({
  routeId,
  active,
  onClick,
  icon,
  title,
  subtitle,
}: {
  routeId: PayRoute;
  active: boolean;
  onClick: () => void;
  icon: React.ReactNode;
  title: string;
  subtitle: string;
}) {
  return (
    <button
      type="button"
      onClick={onClick}
      aria-pressed={active}
      data-pay-route={routeId}
      className={cn(
        'group relative flex items-center gap-3.5 rounded-2xl border-2 p-4 text-left transition sm:flex-col sm:items-start sm:gap-2.5',
        active
          ? 'border-primary bg-primary/5 shadow-sm'
          : 'border-border bg-surface hover:border-primary/40 hover:bg-background-light',
      )}
    >
      <span
        className={cn(
          'flex h-11 w-11 shrink-0 items-center justify-center rounded-xl transition',
          active ? 'bg-primary text-white dark:bg-primary-700' : 'bg-background-light text-muted group-hover:text-primary',
        )}
      >
        {icon}
      </span>
      <span className="min-w-0 flex-1">
        <span className="block text-base font-bold text-navy">{title}</span>
        <span className="block text-xs text-muted">{subtitle}</span>
      </span>
      <span
        className={cn(
          'flex h-5 w-5 shrink-0 items-center justify-center rounded-full border-2 transition sm:absolute sm:right-3 sm:top-3',
          active ? 'border-primary' : 'border-border',
        )}
      >
        {active ? <span className="h-2.5 w-2.5 rounded-full bg-primary" /> : null}
      </span>
    </button>
  );
}

function Divider({ label }: { label: string }) {
  return (
    <div className="flex items-center gap-3">
      <span className="h-px flex-1 bg-border" />
      <span className="text-xs font-medium uppercase tracking-wide text-muted">{label}</span>
      <span className="h-px flex-1 bg-border" />
    </div>
  );
}
