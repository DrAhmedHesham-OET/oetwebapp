export const AUTH_ROUTES = {
  signIn: "/sign-in",
  signUp: "/register",
  signUpSuccess: "/register/success",
  passwordReset: "/forgot-password",
  passwordResetOtp: "/forgot-password/verify",
  passwordCreate: "/reset-password",
  passwordResetSuccess: "/reset-password/success",
  twoStepVerification: "/verify-email",
  terms: "/terms",
} as const;

export type AuthScreenKey = Exclude<
  keyof typeof AUTH_ROUTES,
  "terms" | "signUpSuccess" | "passwordResetSuccess"
>;

export function getAuthFlowLinks(screen: AuthScreenKey): {
  primary: string;
  secondary: string;
} {
  switch (screen) {
    case "signIn":
      return {
        primary: AUTH_ROUTES.signUp,
        secondary: AUTH_ROUTES.passwordReset,
      };
    case "signUp":
      return {
        primary: AUTH_ROUTES.signIn,
        secondary: AUTH_ROUTES.twoStepVerification,
      };
    case "passwordReset":
      return {
        primary: AUTH_ROUTES.signIn,
        secondary: AUTH_ROUTES.passwordResetOtp,
      };
    case "passwordResetOtp":
      return {
        primary: AUTH_ROUTES.passwordReset,
        secondary: AUTH_ROUTES.passwordCreate,
      };
    case "passwordCreate":
      return {
        primary: AUTH_ROUTES.signIn,
        secondary: AUTH_ROUTES.passwordResetSuccess,
      };
    case "twoStepVerification":
      return {
        primary: AUTH_ROUTES.signIn,
        secondary: AUTH_ROUTES.signUp,
      };
  }
}

/**
 * Safe upper bound for an auth `next` destination. A `next` chain that kept
 * wrapping the previous URL inside the next one grew without bound, crossed
 * nginx's 8 KB request-line limit and produced `414 Request-URI Too Large`
 * inside the mobile app (15 Oct 2026). The cap makes that impossible: `next`
 * is always a single flat path and never exceeds this length.
 */
export const AUTH_NEXT_MAX_LENGTH = 1024;

/** Deepest legitimate `next` chain before it is treated as corrupt. */
const AUTH_NEXT_MAX_DEPTH = 10;

/**
 * Collapse a nested `next` chain to its innermost destination. Every auth
 * screen appends its own `next` on top of the value it received
 * (`/device/verify?next=%2Fsign-in%3Fnext%3D…`), so the chain deepens by one
 * level per redirect and the URL-encoded value roughly doubles in size on
 * every hop. Unwrapping returns the page the user was actually headed to.
 * Returns null when the chain is deeper than any legitimate flow produces.
 */
function unwrapNestedAuthNext(value: string): string | null {
  let current = value;

  for (let depth = 0; depth <= AUTH_NEXT_MAX_DEPTH; depth += 1) {
    let parsed: URL;
    try {
      parsed = new URL(current, 'https://auth.invalid');
    } catch {
      return null;
    }

    const inner = parsed.searchParams.get('next');
    if (!inner) {
      return current;
    }

    current = inner;
  }

  return null;
}

export function normalizeAuthNextPath(nextPath?: string | null): string | null {
  const normalizedNext = nextPath?.trim();
  if (!normalizedNext || !normalizedNext.startsWith('/') || normalizedNext.startsWith('//')
    || /[\\\u0000-\u001f\u007f]/.test(normalizedNext)) {
    return null;
  }

  // Flatten first: a long legacy chain collapses to its (short) innermost
  // destination, which is exactly where the user was headed. This also heals
  // links/history entries that were already nested before the fix.
  const flattenedNext = unwrapNestedAuthNext(normalizedNext);
  if (!flattenedNext || !flattenedNext.startsWith('/') || flattenedNext.startsWith('//')
    || /[\\\u0000-\u001f\u007f]/.test(flattenedNext)) {
    return null;
  }

  try {
    const origin = 'https://auth.invalid';
    const parsed = new URL(flattenedNext, origin);
    const decodedPath = decodeURIComponent(parsed.pathname);
    if (parsed.origin !== origin || decodedPath.startsWith('//')
      || /[\\?#\u0000-\u001f\u007f]|%[0-9a-f]{2}/i.test(decodedPath)) {
      return null;
    }

    const resolved = new URL(decodedPath, origin);
    if (resolved.origin !== origin || resolved.pathname.startsWith('//')) {
      return null;
    }

    // Invariant: a `next` value never contains another `next`. Otherwise it
    // grows by one URL-encoding pass on every hop between auth screens.
    const searchParams = new URLSearchParams(parsed.search);
    searchParams.delete('next');
    const search = searchParams.toString();

    const normalized = `${resolved.pathname}${search ? `?${search}` : ''}${parsed.hash}`;
    if (normalized.length > AUTH_NEXT_MAX_LENGTH) {
      return null;
    }

    return normalized;
  } catch {
    return null;
  }
}

/**
 * Query-string fragment (`?next=%2Ftarget`) for an auth screen link/redirect,
 * built from a normalized (flattened, length-capped) destination. Empty
 * string when there is no usable destination.
 */
export function authNextQuery(nextPath?: string | null): string {
  const normalizedNext = normalizeAuthNextPath(nextPath);
  return normalizedNext ? `?next=${encodeURIComponent(normalizedNext)}` : '';
}

export function appendAuthNextParam(href: string, nextPath?: string | null): string {
  const normalizedNext = normalizeAuthNextPath(nextPath);
  if (!normalizedNext) {
    return href;
  }

  const [pathname, query = ''] = href.split('?');
  const params = new URLSearchParams(query);
  params.set('next', normalizedNext);

  const nextQuery = params.toString();
  return nextQuery ? `${pathname}?${nextQuery}` : pathname;
}
