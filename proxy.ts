import { NextRequest, NextResponse } from 'next/server';
import { buildOwnerAgentConsoleCsp } from '@/lib/owner-agent/csp';
import { isOwnerAgentConsolePath } from '@/lib/owner-agent/route-scope';
import { normalizeAuthNextPath } from '@/lib/auth/next-path';
import { isPublicPath, isWebinarsPath } from '@/lib/auth/public-paths';
import { adsHostRewrite, isAdsHost, requestHost } from '@/lib/ads-funnel/host';

// Cookie name must match AUTH_INDICATOR_COOKIE in lib/auth-storage.ts
// Duplicated here because Edge runtime cannot import browser-only modules
const AUTH_COOKIE = 'oet_auth';
const CSRF_COOKIE = 'oet_csrf';
const NONCE_HEADER = 'x-nonce';

/** Generate a hex CSRF token using Web Crypto (Edge Runtime compatible). */
function generateCsrfToken(): string {
  const bytes = new Uint8Array(32);
  crypto.getRandomValues(bytes);
  return Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
}

/** Per-request CSP nonce. Base64 keeps it small and CSP-header-safe. */
function generateNonce(): string {
  const bytes = new Uint8Array(16);
  crypto.getRandomValues(bytes);
  // btoa handles binary-to-base64 in Edge runtime.
  let binary = '';
  for (let i = 0; i < bytes.length; i += 1) {
    binary += String.fromCharCode(bytes[i]);
  }
  return btoa(binary);
}

/**
 * Build the per-response Content-Security-Policy.
 *
 * Notes:
 * - We deliberately do NOT use 'strict-dynamic'. Turbopack (unlike webpack's
 *   __webpack_nonce__) does not stamp the per-request nonce onto its chunk-loader
 *   scripts, so under 'strict-dynamic' Firefox/Chromium reject our own same-origin
 *   /_next/static chunks ("script-src-elem … violates 'strict-dynamic'"), while
 *   WebKit silently passes (it doesn't enforce 'strict-dynamic'). Instead we allowlist
 *   'self' for our own bundles and require 'nonce-…' for inline scripts — enforced
 *   uniformly across browsers. Dropping 'strict-dynamic' also re-activates the host
 *   allowlists below (e.g. the Zoom origins), which it had otherwise suppressed.
 * - Styles still need 'unsafe-inline' because Tailwind's CSS-in-JS and Next.js dev-time
 *   style injection emit inline <style>. Nonce-only styles break in practice. We accept
 *   this because style-based XSS is rare and we kill script-based XSS which is the real
 *   risk for this app (stored learner HTML renders via dangerouslySetInnerHTML in the
 *   reading module — that path is being additionally sanitized server-side separately).
 * - 'unsafe-eval' only in dev for React fast-refresh.
 */
function buildCsp(nonce: string, apiOrigins: string[], apiWsOrigins: string[], mediaCdnOrigins: string[], isDev: boolean): string {
  const zoomHttpOrigins = ['https://zoom.us', 'https://*.zoom.us', 'https://zoom.com', 'https://*.zoom.com', 'https://source.zoom.us'];
  const zoomWsOrigins = ['wss://zoom.us', 'wss://*.zoom.us', 'wss://zoom.com', 'wss://*.zoom.com'];
  // PayPal embedded checkout (JS SDK + Smart Buttons + Advanced Card Fields). The SDK
  // loads its script from www.paypal.com / paypalobjects.com, renders the buttons and
  // hosted card fields inside *.paypal.com iframes, and calls the *.paypal.com REST /
  // GraphQL endpoints. Without these, the SDK is blocked by CSP and silently fails to
  // render ("Loading secure payment…" then a blank box). Covers live + sandbox (both
  // are *.paypal.com) and Venmo, which the SDK offers alongside PayPal.
  const paypalHttpOrigins = ['https://*.paypal.com', 'https://*.paypalobjects.com', 'https://*.venmo.com'];
  const bunnyPlayerOrigins = ['https://iframe.mediadelivery.net', 'https://player.mediadelivery.net'];
  const recaptchaOrigins = [
    'https://www.google.com',
    'https://www.gstatic.com',
    'https://www.recaptcha.net',
    'https://www.google.com/recaptcha',
    'https://apis.google.com',
    'https://*.firebaseapp.com',
    // Cloudflare Turnstile (owner brief 10 Dec 2026): api.js loads from, and the challenge iframe is served by, challenges.cloudflare.com.
    'https://challenges.cloudflare.com',
  ];
  // Whop Elements checkout: SDK from cdn.whop.com, element iframes/API on *.whop.com.
  // The SDK loads Google Pay (pay.google.com) and Apple Pay (applepay.cdn-apple.com)
  // JS into THIS page for the wallet sheets — without them wallets never appear.
  // Fawaterak on-page checkout iframe: v2 lives on fawaterk.com, v3 may answer on either spelling.
  const walletOrigins = ['https://pay.google.com', 'https://applepay.cdn-apple.com'];
  const paymentEmbedOrigins = [
    'https://whop.com',
    'https://*.whop.com',
    'https://whop.io',
    'https://*.whop.io',
    'https://app.fawaterk.com',
    'https://*.fawaterk.com',
    'https://fawaterk.com',
    'https://fawaterak.com',
    'https://app.fawaterak.com',
    'https://*.fawaterak.com',
    ...walletOrigins,
  ];
  const scriptSrc = [
    "'self'",
    `'nonce-${nonce}'`,
    ...zoomHttpOrigins,
    ...paypalHttpOrigins,
    ...recaptchaOrigins,
    'https://cdn.whop.com',
    ...walletOrigins,
    // Consent-gated Google Analytics and Meta Pixel (components/analytics/marketing-tags.tsx).
    'https://www.googletagmanager.com',
    'https://connect.facebook.net',
    // Consent-gated TikTok pixel (ads funnel, docs/ADS-FUNNEL-2026-12-01.md section 5).
    'https://analytics.tiktok.com',
    ...(isDev ? ["'unsafe-eval'"] : []),
  ].join(' ');

  const connectSrc = [
    "'self'",
    'blob:',
    ...apiOrigins,
    ...apiWsOrigins,
    ...zoomHttpOrigins,
    ...zoomWsOrigins,
    ...paypalHttpOrigins,
    ...paymentEmbedOrigins,
    // Bunny Stream. Two distinct hosts:
    //  - playback CDN (vz-*.b-cdn.net): hls.js fetches HLS playlists/segments via
    //    XHR inside the native app WebViews (which load this same remote origin).
    //  - upload API (video.bunnycdn.com): the admin browser uploads video files
    //    straight to Bunny via resumable TUS (POST/PATCH/HEAD). Without this host
    //    in connect-src the browser blocks the upload ("response code: n/a").
    ...mediaCdnOrigins,
    'https://video.bunnycdn.com',
    // Cloudflare Turnstile (incident hotfix 11 Dec 2026): the widget's own XHR/fetch calls go to challenges.cloudflare.com; without this exact origin
    // in connect-src the challenge times out ("security check could not be loaded"). script-src and frame-src already allow it. No wildcard.
    'https://challenges.cloudflare.com',
    'https://*.googleapis.com',
    'https://www.googletagmanager.com',
    'https://*.google-analytics.com',
    'https://*.analytics.google.com',
    'https://www.facebook.com',
    'https://connect.facebook.net',
    'https://analytics.tiktok.com',
    // Gemini Live AI patient: the browser opens this WebSocket itself with an
    // ephemeral token. Without it every Gemini role-play failed to connect
    // ("The Gemini Live connection could not be established"). OpenAI GPT-Live
    // uses WebRTC, which connect-src does not govern.
    'wss://generativelanguage.googleapis.com',
  ].join(' ');

  const directives = [
    "default-src 'self'",
    `script-src ${scriptSrc}`,
    "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com",
    "font-src 'self' https://fonts.gstatic.com",
    `img-src 'self' data: blob: ${zoomHttpOrigins.join(' ')} ${paypalHttpOrigins.join(' ')} ${mediaCdnOrigins.join(' ')} https://*.whop.com ${walletOrigins.join(' ')} https://www.google-analytics.com https://www.googletagmanager.com https://www.facebook.com https://analytics.tiktok.com`,
    `connect-src ${connectSrc}`,
    `media-src 'self' blob: ${apiOrigins.join(' ')} ${zoomHttpOrigins.join(' ')} ${mediaCdnOrigins.join(' ')}`,
    `worker-src 'self' blob: ${zoomHttpOrigins.join(' ')}`,
    `frame-src 'self' blob: ${zoomHttpOrigins.join(' ')} ${paypalHttpOrigins.join(' ')} ${bunnyPlayerOrigins.join(' ')} ${recaptchaOrigins.join(' ')} ${paymentEmbedOrigins.join(' ')}`,
    "frame-ancestors 'self'",
    "object-src 'none'",
    "base-uri 'self'",
    "form-action 'self'",
    // upgrade-insecure-requests breaks plain-HTTP local dev (assets get rewritten to https://);
    // only emit it in production where the app is served over HTTPS.
    ...(isDev ? [] : ['upgrade-insecure-requests']),
  ];
  return directives.join('; ');
}

/**
 * API origins whitelisted for connect-src/media-src. Computed at module load; the
 * middleware runs in Edge runtime so process.env is read at build time.
 */
function resolveApiOrigins(): { http: string[]; ws: string[] } {
  const publicBase = process.env.NEXT_PUBLIC_API_BASE_URL;
  const proxyBase = process.env.API_PROXY_TARGET_URL;
  const fallback = 'http://127.0.0.1:5198';
  const raw = publicBase || proxyBase || fallback;
  let origin: string;
  try {
    origin = new URL(raw).origin;
  } catch {
    origin = new URL(fallback).origin;
  }
  // Expand loopback to both 127.0.0.1 and localhost so dev works on either.
  let http: string[] = [origin];
  try {
    const u = new URL(origin);
    if (u.hostname === '127.0.0.1' || u.hostname === 'localhost') {
      const port = u.port ? `:${u.port}` : '';
      http = [`${u.protocol}//127.0.0.1${port}`, `${u.protocol}//localhost${port}`];
    }
  } catch {
    // keep http as-is
  }
  const ws = http.map((o) =>
    o.startsWith('https://')
      ? `wss://${o.slice('https://'.length)}`
      : o.startsWith('http://')
        ? `ws://${o.slice('http://'.length)}`
        : o,
  );
  return { http, ws };
}

const API_ORIGINS = resolveApiOrigins();

/**
 * Media CDN origins (Bunny Stream) for media-src/connect-src/img-src.
 * The wildcard default covers every Bunny pull-zone host (vz-*.b-cdn.net) so
 * the admin-configured hostname works without a rebuild; a custom CNAME needs
 * MEDIA_CDN_ORIGINS set (comma-separated origins) + redeploy — Edge middleware
 * env is baked at build time.
 */
function resolveMediaCdnOrigins(): string[] {
  const raw = process.env.MEDIA_CDN_ORIGINS;
  if (!raw) return ['https://*.b-cdn.net'];
  return raw
    .split(',')
    .map((value) => value.trim())
    .filter(Boolean);
}

const MEDIA_CDN_ORIGINS = resolveMediaCdnOrigins();

function isSponsorPortalEnabled(): boolean {
  return process.env.NEXT_PUBLIC_SPONSOR_PORTAL_ENABLED === 'true';
}

/**
 * Campaign tags and ad click ids survive the auth redirects (tracking handoff, 7 Dec 2026).
 * Flattening `next` keeps only the innermost destination, so `/placement-test?next=%2Fplacement-test&utm_source=...`
 * used to reach /register with every campaign tag gone. They are copied onto the redirect itself, where
 * `captureAttribution()` (lib/attribution.ts) reads them as the sign-up's first touch. A value already on the target wins.
 */
const CAMPAIGN_PARAMS = [
  'utm_source', 'utm_medium', 'utm_campaign', 'utm_id', 'utm_content', 'utm_term',
  'gclid', 'gbraid', 'wbraid', 'fbclid', 'ttclid', 'msclkid',
] as const;

function carryCampaignParams(from: URLSearchParams, to: URL): void {
  for (const key of CAMPAIGN_PARAMS) {
    const value = from.get(key);
    if (!value || to.searchParams.has(key)) continue;
    // A click id is carried whole (up to the server's 500) or not at all: a shortened one is useless to the ad platform.
    if (!/(clid|clkid|braid)$/.test(key)) to.searchParams.set(key, value.slice(0, 200));
    else if (value.length <= 500) to.searchParams.set(key, value);
  }
}

/**
 * Capture affiliate / agent attribution from URL params and persist as a cookie.
 * Phase 8 cookie-attribution: `?ref=CODE` or `?agent=CODE` sets `oet_affiliate`
 * for `cookieDays` (default 30). The cookie is read at signup and POSTed to
 * /v1/affiliates/track to record the AffiliateAttribution row.
 */
const AFFILIATE_COOKIE = 'oet_affiliate';
const AFFILIATE_COOKIE_DAYS = 30;

function applyAffiliateCookie(request: NextRequest, response: NextResponse): NextResponse {
  const code = request.nextUrl.searchParams.get('ref') ?? request.nextUrl.searchParams.get('agent');
  if (!code || !/^[A-Za-z0-9_-]{2,64}$/.test(code)) return response;
  if (request.cookies.get(AFFILIATE_COOKIE)) return response; // first-click wins
  response.cookies.set(AFFILIATE_COOKIE, code, {
    maxAge: AFFILIATE_COOKIE_DAYS * 24 * 60 * 60,
    path: '/',
    sameSite: 'lax',
    secure: process.env.NODE_ENV === 'production',
  });
  return response;
}

/**
 * Unknown webinar addresses must answer a genuine 404 (10 Dec 2026 SEO audit, T2). The page itself cannot: app/loading.tsx makes
 * Next stream the response with 200 before the page's own lookup finishes, so a missing webinar showed as an indexable 200.
 * The check therefore runs here, before anything streams. It asks the public webinar API (the same endpoint the page reads) and
 * only a definite 404 counts as "unknown": a timeout, an error, a rate limit or an unreadable setting lets the page load as before.
 * Answers are kept briefly in memory so a popular webinar costs one lookup per half minute, not one per visit.
 */
const WEBINAR_SLUG_PATH = /^\/webinars\/([^/]+)$/;
const WEBINAR_SLUG_RULE = /^[a-z0-9]+(?:-[a-z0-9]+)*$/; // backend/.../WebinarRules.cs SlugPattern
const WEBINAR_LOOKUP_TTL_MS = 30_000;
const WEBINAR_LOOKUP_TIMEOUT_MS = 3_000;
const WEBINAR_LOOKUP_CACHE_MAX = 500;
const webinarLookups = new Map<string, { unknown: boolean; until: number }>();

async function isUnknownWebinar(slug: string): Promise<boolean> {
  // A slug the backend could never have issued is unknown without asking.
  if (slug.length < 3 || slug.length > 120 || !WEBINAR_SLUG_RULE.test(slug)) return true;

  const now = Date.now();
  const cached = webinarLookups.get(slug);
  if (cached && cached.until > now) return cached.unknown;

  try {
    // Runtime internal address first; the build-time public API origin is the fallback if a runtime variable is not visible here.
    const base = (process.env.API_PROXY_TARGET_URL ?? process.env.NEXT_PUBLIC_API_BASE_URL ?? 'http://127.0.0.1:5198').trim().replace(/\/$/, '');
    if (!/^https?:\/\//.test(base)) return false;
    const response = await fetch(`${base}/v1/public/webinars/${slug}`, {
      cache: 'no-store',
      headers: { accept: 'application/json' },
      signal: AbortSignal.timeout(WEBINAR_LOOKUP_TIMEOUT_MS),
    });
    await response.body?.cancel();
    if (response.status !== 404 && response.status !== 200) return false; // rate limit / server error: fail open, not cached
    if (webinarLookups.size >= WEBINAR_LOOKUP_CACHE_MAX) webinarLookups.clear();
    webinarLookups.set(slug, { unknown: response.status === 404, until: now + WEBINAR_LOOKUP_TTL_MS });
    return response.status === 404;
  } catch {
    return false;
  }
}

/** Not a route: Next answers it with the app's not-found page and a real 404 status. */
const NOT_FOUND_REWRITE_PATH = '/not-found-404';

export async function proxy(request: NextRequest) {
  const { pathname } = request.nextUrl;
  const isDev = process.env.NODE_ENV !== 'production';

  // ── Generate per-request CSP nonce ──
  // Next.js reads the x-nonce request header and auto-injects the nonce into its
  // framework <script> tags. 'strict-dynamic' lets those trusted scripts then
  // load further chunks without every chunk needing its own allowlist entry.
  const nonce = generateNonce();
  // The owner-only agent console gets its own strict policy (same-origin only,
  // no frames, no third-party script/img/connect hosts) — see lib/owner-agent/csp.ts.
  const csp = isOwnerAgentConsolePath(pathname)
    ? buildOwnerAgentConsoleCsp(nonce, isDev)
    : buildCsp(nonce, API_ORIGINS.http, API_ORIGINS.ws, MEDIA_CDN_ORIGINS, isDev);

  const requestHeaders = new Headers(request.headers);
  requestHeaders.set(NONCE_HEADER, nonce);
  // Next.js specifically looks for the CSP value on the request headers so it
  // can extract the nonce and stamp it onto framework scripts during SSR.
  requestHeaders.set('content-security-policy', csp);

  // Build the response early so we can attach the CSP header regardless of the
  // auth branch taken below.
  // Ads landing host (go.oetwithdrhesham.co.uk): never indexed, whatever path is served on it.
  const adsHost = isAdsHost(requestHost(request.headers));

  function withCsp(res: NextResponse): NextResponse {
    res.headers.set('Content-Security-Policy', csp);
    if (adsHost) res.headers.set('X-Robots-Tag', 'noindex, nofollow');
    return applyAffiliateCookie(request, res);
  }

  // The ads host's root and thank-you addresses are the public /go pages (no session needed, query kept).
  const adsTarget = adsHost ? adsHostRewrite(pathname) : null;
  if (adsTarget) {
    const url = request.nextUrl.clone();
    url.pathname = adsTarget;
    return withCsp(NextResponse.rewrite(url, { request: { headers: requestHeaders } }));
  }

  if (pathname.startsWith('/sponsor') && !isSponsorPortalEnabled()) {
    return withCsp(NextResponse.redirect(new URL('/support', request.url)));
  }

  if (request.method === 'GET' && !adsHost) {
    const webinarMatch = WEBINAR_SLUG_PATH.exec(pathname);
    if (webinarMatch && (await isUnknownWebinar(webinarMatch[1]))) {
      const url = request.nextUrl.clone();
      url.pathname = NOT_FOUND_REWRITE_PATH;
      url.search = '';
      return withCsp(NextResponse.rewrite(url, { request: { headers: requestHeaders } }));
    }
  }

  // A signed-in visitor on a public webinar page still gets the CSRF cookie (issued below), so registering from it works.
  if (isPublicPath(pathname) && !(isWebinarsPath(pathname) && request.cookies.get(AUTH_COOKIE))) {
    return withCsp(NextResponse.next({ request: { headers: requestHeaders } }));
  }

  const authCookie = request.cookies.get(AUTH_COOKIE);

  if (!authCookie) {
    // Normalize the destination so a URL that already carries a `next` can
    // never nest it again (the unbounded-growth loop that produced
    // `414 Request-URI Too Large` in the mobile app - see lib/auth/routes.ts).
    // Falls back to the bare pathname when the URL is not a trusted shape.
    const nextPath = normalizeAuthNextPath(`${pathname}${request.nextUrl.search}`) ?? pathname;
    // Placement entry: unauthenticated visitors get the MINIMAL placement
    // signup (identity + consent only) instead of the standard sign-in wall;
    // existing accounts follow the sign-in link on that screen. Mirrors the
    // client-side AuthGuard so the redirect is already correct on first paint.
    if (pathname === '/placement-test' || pathname.startsWith('/placement-test/')) {
      const registerUrl = new URL('/register', request.url);
      registerUrl.searchParams.set('purpose', 'placement');
      registerUrl.searchParams.set('next', nextPath);
      carryCampaignParams(request.nextUrl.searchParams, registerUrl);
      return withCsp(NextResponse.redirect(registerUrl));
    }
    const signInUrl = new URL('/sign-in', request.url);
    signInUrl.searchParams.set('next', nextPath);
    carryCampaignParams(request.nextUrl.searchParams, signInUrl);
    // A protected page's address must never be indexed as a copy of the sign-in page (10 Dec 2026 SEO audit, T2).
    const gated = NextResponse.redirect(signInUrl);
    gated.headers.set('X-Robots-Tag', 'noindex, nofollow');
    return withCsp(gated);
  }

  // ── CSRF double-submit cookie pattern ──
  // Enforcement for /api/backend/* lives in the proxy route handler
  // (validateProxyCsrf in lib/backend-proxy.ts), NOT here — see the note on
  // config.matcher below. This middleware only issues the cookie.
  //
  // Ensure every authenticated response has a CSRF cookie
  const response = NextResponse.next({ request: { headers: requestHeaders } });
  const existingCsrf = request.cookies.get(CSRF_COOKIE);
  if (!existingCsrf) {
    const token = generateCsrfToken();
    response.cookies.set(CSRF_COOKIE, token, {
      httpOnly: false, // Must be readable by JS to include in headers
      secure: request.nextUrl.protocol === 'https:',
      sameSite: 'strict',
      path: '/',
      maxAge: 60 * 60 * 24, // 24 hours
    });
  }

  return withCsp(response);
}

export const config = {
  matcher: [
    // NOTE: `/api` is excluded here, so this middleware NEVER runs for
    // /api/backend/*. Anything those requests need — CSRF validation, origin
    // checks, auth — must live in app/api/backend/[...path]/route.ts, which
    // enforces them via validateRequestOrigin/validateProxyCsrf. Adding a
    // guard to the middleware for an /api path is dead code.
    //
    // Skip:
    //  - /api routes (proxied separately)
    //  - Next.js internal static + image optimizer paths
    //  - favicon, robots, manifest, common PWA + static asset extensions
    //  - JSON files served from /public (e.g. manifest.json, well-known)
    // Without skipping manifest.json the middleware redirects it to /sign-in
    // when the user is anonymous, browser then parses the HTML as JSON and
    // logs a "Manifest: Syntax error" in the console on every page load.
    '/((?!api|_next/static|_next/image|favicon\\.ico|manifest\\.json|robots\\.txt|sitemap\\.xml|.*\\.(?:svg|png|jpg|jpeg|gif|webp|ico|woff|woff2|ttf|eot|css|js|map|json)$).*)',
  ],
};
