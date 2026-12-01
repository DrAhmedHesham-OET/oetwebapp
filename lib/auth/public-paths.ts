/**
 * Pages anyone may open without a session. ONE list, read by proxy.ts (server redirect) and by
 * lib/auth-client.ts (client redirect after a lost or missing session).
 *
 * These were two hand-kept copies. The client one missed the webinar pages, so every signed-out visitor
 * was thrown from webinar registration to sign-in a second after the page opened (26 Nov 2026).
 *
 * Runtime-neutral (no browser, Node or Next imports): proxy.ts runs in the Edge runtime.
 */
// Convention: all pages under the (auth) route group are public
const PUBLIC_PATHS = new Set<string>([
  '/sign-in',
  '/register',
  '/register/success',
  '/terms',
  '/privacy',
  '/account-deletion',
  '/support',
  '/forgot-password',
  '/forgot-password/verify',
  '/reset-password',
  '/reset-password/success',
  '/verify-email',
  '/mfa/challenge',
  '/mfa/setup',
  '/mfa/recovery',
  '/device/verify',
  '/auth/callback',
  '/get-app',
  '/get-app/android-install',
  '/speaking/assessment-criteria',
  '/speaking/intro-questions',
  '/.well-known/apple-app-site-association',
  '/.well-known/assetlinks.json',
  // Whop Apple Pay / Google Pay payment-domain verification (extensionless, so the matcher doesn't skip it).
  '/.well-known/apple-developer-merchantid-domain-association',
]);

/** Webinars (owner brief 21 Nov 2026): the directory, event pages, registration and the personal join hand-off. */
export function isWebinarsPath(pathname: string): boolean {
  return pathname === '/webinars' || pathname.startsWith('/webinars/');
}

/**
 * Ads sales funnel (docs/ADS-FUNNEL-2026-12-01.md): the landing page and its thank-you page are open to anyone.
 * `/complete-registration` is public too because it must first exchange a `?resume=` link for a session; the page
 * itself sends a visitor without a session to sign-in.
 */
export function isAdsFunnelPath(pathname: string): boolean {
  return pathname === '/go' || pathname.startsWith('/go/') || pathname === '/complete-registration';
}

export function isPublicPath(pathname: string): boolean {
  if (PUBLIC_PATHS.has(pathname)) return true;
  if (isAdsFunnelPath(pathname)) return true;
  if (pathname.startsWith('/auth/callback/')) return true;
  // Paper-Based Writing phone handoff: opened from a QR code on a phone with no session; the URL token is the credential.
  if (pathname.startsWith('/paper-upload/')) return true;
  if (isWebinarsPath(pathname)) return true;
  // External payment gateway webhooks (Whop, Stripe, PayPal, Fawaterak, etc.) are server-to-server callbacks
  if (pathname.startsWith('/v1/payment/webhooks/') || pathname === '/v1/payment/webhooks') return true;
  return false;
}
