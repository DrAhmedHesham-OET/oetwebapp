import type { ManualPaymentOrderDto } from '@/lib/api/billing-expansion';
import { formatMoney } from '@/lib/money';
import { cn } from '@/lib/utils';

/**
 * Every purchased item of a locked checkout order, with discount, total and order id. Used on the proof page,
 * on the submission confirmation and in the submission history so the item list is the same everywhere
 * (and the same as the server-built message that goes to staff).
 */
export function ManualPaymentOrderSummary({
  order,
  compact = false,
  className,
}: {
  order: ManualPaymentOrderDto;
  compact?: boolean;
  className?: string;
}) {
  const money = (amount: number) => formatMoney(amount, { currency: order.currency });
  const hasDiscount = order.discountAmount > 0;

  return (
    <div className={cn('text-sm', className)}>
      <p className="text-2xs font-semibold uppercase tracking-wide text-muted">
        Purchased items ({order.items.length})
      </p>
      <ol className="mt-1.5 space-y-1.5">
        {order.items.map((item, index) => (
          <li key={`${item.kind}:${item.code}:${index}`} className="flex items-start justify-between gap-3">
            <span className="min-w-0 break-words text-navy">
              <span className="tabular-nums text-muted">{index + 1}. </span>
              {item.name}
              {item.quantity > 1 ? <span className="text-muted"> × {item.quantity}</span> : null}
            </span>
            <span className="shrink-0 font-medium tabular-nums text-navy">{money(item.listAmount)}</span>
          </li>
        ))}
      </ol>

      <div className={cn('mt-2 space-y-1 border-t border-border pt-2', compact && 'text-xs')}>
        {hasDiscount ? (
          <>
            <p className="flex items-center justify-between gap-3 text-muted">
              <span>Subtotal</span>
              <span className="tabular-nums">{money(order.subtotalAmount)}</span>
            </p>
            <p className="flex items-center justify-between gap-3 text-success-strong">
              <span>Discount{order.couponCode ? ` (${order.couponCode})` : ''}</span>
              <span className="tabular-nums">-{money(order.discountAmount)}</span>
            </p>
          </>
        ) : null}
        <p className="flex items-center justify-between gap-3 font-semibold text-navy">
          <span>Total order amount</span>
          <span className="tabular-nums">{money(order.totalAmount)}</span>
        </p>
        {order.orderId ? <p className="break-all text-xs text-muted">Order ID: {order.orderId}</p> : null}
      </div>
    </div>
  );
}
