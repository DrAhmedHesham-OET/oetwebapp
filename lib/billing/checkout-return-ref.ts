export const CHECKOUT_RETURN_REF_KEY = 'oet.checkout.return-ref';

export type CheckoutReturnRef = {
  quoteId: string;
  sessionId: string;
  gateway: string;
  token?: string;
};

type SearchParamReader = {
  get(name: string): string | null;
};

const SAFE_REFERENCE_TOKEN = /^[A-Za-z0-9._:-]{1,128}$/;
// The return-page token is a protected, URL-safe value; it is longer than an id but never arbitrary text.
const SAFE_RETURN_TOKEN = /^[A-Za-z0-9._~-]{1,512}$/;

function readReturnToken(searchParams: SearchParamReader | null | undefined): string | null {
  const value = searchParams?.get('prt')?.trim();
  return value && SAFE_RETURN_TOKEN.test(value) ? value : null;
}

function firstNonEmpty(searchParams: SearchParamReader | null | undefined, names: string[]): string | null {
  if (!searchParams) return null;
  for (const name of names) {
    const value = searchParams.get(name)?.trim();
    if (value && SAFE_REFERENCE_TOKEN.test(value)) return value;
  }
  return null;
}

export function saveCheckoutReturnRef(ref: CheckoutReturnRef): void {
  if (typeof window === 'undefined') return;
  try {
    window.sessionStorage.setItem(CHECKOUT_RETURN_REF_KEY, JSON.stringify(ref));
  } catch {
    // sessionStorage may be blocked in private mode.
  }
}

export function readCheckoutReturnRef(): CheckoutReturnRef | null {
  if (typeof window === 'undefined') return null;
  try {
    const raw = window.sessionStorage.getItem(CHECKOUT_RETURN_REF_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as Partial<CheckoutReturnRef>;
    const quoteId = typeof parsed.quoteId === 'string' ? parsed.quoteId.trim() : '';
    const sessionId = typeof parsed.sessionId === 'string' ? parsed.sessionId.trim() : '';
    const token = typeof parsed.token === 'string' && SAFE_RETURN_TOKEN.test(parsed.token.trim()) ? parsed.token.trim() : undefined;
    if (!quoteId && !sessionId) return null;
    return {
      quoteId,
      sessionId,
      gateway: typeof parsed.gateway === 'string' ? parsed.gateway : '',
      token,
    };
  } catch {
    return null;
  }
}

export function clearCheckoutReturnRef(): void {
  if (typeof window === 'undefined') return;
  try {
    window.sessionStorage.removeItem(CHECKOUT_RETURN_REF_KEY);
  } catch {
    // ignore
  }
}

export function resolveCheckoutReturnRefsFromSearch(searchParams: SearchParamReader | null | undefined): {
  quoteId: string | null;
  sessionId: string | null;
  token: string | null;
} {
  return {
    quoteId: firstNonEmpty(searchParams, ['quote', 'quoteId', 'payLoad', 'payload']),
    sessionId: firstNonEmpty(searchParams, ['session', 'session_id', 'invoice_id', 'invoiceId']),
    token: readReturnToken(searchParams),
  };
}

export function resolveCheckoutReturnRefs(searchParams: SearchParamReader | null | undefined): {
  quoteId: string | null;
  sessionId: string | null;
} {
  const fromSearch = resolveCheckoutReturnRefsFromSearch(searchParams);
  const stored = readCheckoutReturnRef();
  return {
    quoteId: fromSearch.quoteId ?? (stored?.quoteId ? stored.quoteId : null),
    sessionId: fromSearch.sessionId ?? (stored?.sessionId ? stored.sessionId : null),
  };
}

export function buildPaymentReturnHref(input: {
  status?: string | null;
  gateway?: string | null;
  quoteId?: string | null;
  sessionId?: string | null;
  token?: string | null;
}): string {
  const params = new URLSearchParams();
  if (input.status) params.set('status', input.status);
  if (input.gateway) params.set('gateway', input.gateway);
  if (input.quoteId) params.set('quote', input.quoteId);
  if (input.sessionId) params.set('session', input.sessionId);
  if (input.token) params.set('prt', input.token);
  const query = params.toString();
  return query ? `/billing/payment-return?${query}` : '/billing/payment-return';
}
