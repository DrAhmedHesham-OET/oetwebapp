'use client';

import { useCallback, useEffect, useState } from 'react';

import { listPublicPaymentMethods, type PaymentMethodConfigDto } from '@/lib/api';

export type ActivePaymentMethodsStatus = 'loading' | 'ready' | 'failed';

/**
 * The payment methods the admin has ENABLED (Admin > Billing > Payment methods), in the admin's order.
 * A manual-payment destination (bank, wallet, handle) may only be offered when it is in this list; when the
 * lookup fails the status is `failed` and the list is empty - nothing is ever invented as a fallback.
 */
export function useActivePaymentMethods(): {
  status: ActivePaymentMethodsStatus;
  methods: PaymentMethodConfigDto[];
  /** Keys of the enabled methods, for matching a static panel to its configuration. */
  keys: ReadonlySet<string>;
  reload: () => void;
} {
  const [status, setStatus] = useState<ActivePaymentMethodsStatus>('loading');
  const [methods, setMethods] = useState<PaymentMethodConfigDto[]>([]);
  const [reloadKey, setReloadKey] = useState(0);

  useEffect(() => {
    let cancelled = false;
    listPublicPaymentMethods()
      .then((rows) => {
        if (cancelled) return;
        setMethods((Array.isArray(rows) ? rows : []).filter((method) => method.isActive !== false));
        setStatus('ready');
      })
      .catch(() => {
        if (cancelled) return;
        setMethods([]);
        setStatus('failed');
      });
    return () => {
      cancelled = true;
    };
  }, [reloadKey]);

  const reload = useCallback(() => {
    setStatus('loading');
    setReloadKey((key) => key + 1);
  }, []);

  return { status, methods, keys: new Set(methods.map((method) => method.key)), reload };
}

/** Appends `method=<key>` to the proof-page link so the learner's choice on the checkout panel reaches the proof page. */
export function withMethodParam(href: string, methodKey: string | null | undefined): string {
  if (!methodKey) return href;
  return `${href}${href.includes('?') ? '&' : '?'}method=${encodeURIComponent(methodKey)}`;
}
