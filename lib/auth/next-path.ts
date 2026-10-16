/**
 * Hardened `next`-destination helpers for the auth screens and the middleware.
 *
 * These helpers originally lived in `lib/auth/routes.ts`. That module feeds the
 * app-wide API/auth clients (`lib/api/client.ts`, `lib/auth-client.ts` ->
 * `contexts/auth-context.tsx`), so every edit to it invalidated the chunk graph
 * of essentially the whole application and the production web build needed more
 * memory than the CI runner has. Keeping the helpers here means the fix only
 * recompiles the auth screens, their forms and `proxy.ts`.
 *
 * The 414 bug (Oct 2026): every auth screen appended its own `next` on top of
 * the value it received (`/device/verify?next=%2Fsign-in%3Fnext%3D…`), which
 * re-encoded the whole chain on every hop (~x1.3-2 per hop) until the URL
 * crossed nginx's ~8 KB request-line limit and the mobile app answered
 * `414 Request-URI Too Large`. `normalizeAuthNextPath` flattens a chain to its
 * innermost destination, drops any nested `next` and caps the result, so a
 * destination can never grow another level.
 *
 * `lib/auth/routes.ts` keeps its legacy validate-only variant for its existing
 * callers (`lib/auth-routes.ts`, the admin/expert/sponsor hooks). New
 * auth-screen code should import from here.
 */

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
