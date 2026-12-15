import type { Metadata, Viewport } from 'next';
import { headers } from 'next/headers';
import { Fraunces, Manrope } from 'next/font/google';
import { getRuntimeBootstrapScript } from '@/lib/runtime-signals';
import { loadAllMessages, resolveLocale } from '@/i18n';
import { AppProviders } from './providers';
import './globals.css';

// Middleware injects a per-request CSP nonce into `x-nonce` + the
// `Content-Security-Policy` response header. Next.js only stamps that nonce
// onto <script> tags when a page is rendered *per-request*. If any page
// (including this layout) is prerendered/cached, the HTML ships without a
// nonce but the response CSP still requires one, so every script is blocked
// by the browser and the client never hydrates (blank page). See:
// https://nextjs.org/docs/app/building-your-application/configuring/content-security-policy#adding-a-nonce-with-middleware
export const dynamic = 'force-dynamic';

const bodyFont = Manrope({
  subsets: ['latin'],
  variable: '--font-sans',
  display: 'swap',
});

const displayFont = Fraunces({
  subsets: ['latin'],
  variable: '--font-display',
  display: 'swap',
});

const zoomHttpOrigins = ['https://zoom.us', 'https://*.zoom.us', 'https://zoom.com', 'https://*.zoom.com', 'https://source.zoom.us'];
const zoomWebSocketOrigins = ['wss://zoom.us', 'wss://*.zoom.us', 'wss://zoom.com', 'wss://*.zoom.com'];
// PayPal embedded checkout SDK + Smart Buttons + card-field iframes. Must match the
// proxy.ts response-header CSP — the browser enforces the INTERSECTION of this
// meta CSP and the header, so omitting PayPal here blocks the SDK even though the
// header allows it (the "script-src ... violates" console error on /checkout/review).
const paypalHttpOrigins = ['https://*.paypal.com', 'https://*.paypalobjects.com', 'https://*.venmo.com'];
// Bunny Stream CDN — Video Library HLS playback. hls.js fetches the playlist + segments
// from the pull-zone host (vz-*.b-cdn.net) via connect-src. Must match the proxy.ts
// response-header CSP: the browser enforces the INTERSECTION of this meta CSP and the
// header, so omitting Bunny here blocks EVERY native video (connect-src violation →
// hls.js manifestLoadError code=0 → black frame) even though the header allows it.
const bunnyOrigins = ['https://*.b-cdn.net', 'https://video.bunnycdn.com'];
// Gemini Live AI patient: the browser opens this WebSocket itself. It must be in
// BOTH this meta CSP and the proxy.ts header CSP (the browser enforces both).
const geminiLiveOrigins = ['wss://generativelanguage.googleapis.com'];
// Cloudflare Turnstile (incident hotfix 11 Dec 2026): api.js (script-src), the challenge iframe (frame-src) and the widget's own
// requests (connect-src). The browser enforces the INTERSECTION of this meta CSP and the proxy.ts header, so it must be here too.
const turnstileOrigin = 'https://challenges.cloudflare.com';
const bunnyPlayerOrigins = ['https://iframe.mediadelivery.net', 'https://player.mediadelivery.net'];
// Whop Elements: the SDK (cdn.whop.com) loads Google Pay + Apple Pay JS into this page.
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

const metaScriptSrc =
  process.env.NODE_ENV === 'production'
    ? `script-src 'self' 'unsafe-inline' ${zoomHttpOrigins.join(' ')} ${paypalHttpOrigins.join(' ')} https://cdn.whop.com https://www.googletagmanager.com https://connect.facebook.net https://analytics.tiktok.com ${turnstileOrigin} ${walletOrigins.join(' ')}`
    : `script-src 'self' 'unsafe-inline' 'unsafe-eval' ${zoomHttpOrigins.join(' ')} ${paypalHttpOrigins.join(' ')} https://cdn.whop.com https://www.googletagmanager.com https://connect.facebook.net https://analytics.tiktok.com ${turnstileOrigin} ${walletOrigins.join(' ')}`;

function getOrigin(value: string | undefined, fallback: string): string {
  try {
    return new URL(value ?? fallback).origin;
  } catch {
    return new URL(fallback).origin;
  }
}

function expandLoopbackOrigins(origin: string): string[] {
  try {
    const url = new URL(origin);
    if (url.hostname !== '127.0.0.1' && url.hostname !== 'localhost') {
      return [url.origin];
    }

    const normalizedPort = url.port ? `:${url.port}` : '';
    return [
      `${url.protocol}//127.0.0.1${normalizedPort}`,
      `${url.protocol}//localhost${normalizedPort}`,
    ];
  } catch {
    return [origin];
  }
}

const defaultApiOrigin = process.env.API_PROXY_TARGET_URL ?? 'http://127.0.0.1:5198';
const apiOrigin = getOrigin(process.env.NEXT_PUBLIC_API_BASE_URL, defaultApiOrigin);
const apiOrigins = Array.from(new Set(expandLoopbackOrigins(apiOrigin)));
const apiWebSocketOrigins = apiOrigins.map((origin) =>
  origin.startsWith('https://')
    ? `wss://${origin.slice('https://'.length)}`
    : origin.startsWith('http://')
      ? `ws://${origin.slice('http://'.length)}`
      : origin
);

export const metadata: Metadata = {
  title: { default: 'OET with Dr Ahmed Hesham', template: '%s | OET with Dr Ahmed Hesham' },
  description: 'OET preparation for healthcare professionals with courses, practice and smart study tools.',
  manifest: '/manifest.json?v=2',
  // ?v=2 forces browsers to drop the old tab icon (9 Nov 2026: emblem only, no OET text); bump it when the artwork changes again.
  icons: {
    icon: [
      { url: '/favicon.ico?v=2', sizes: 'any' },
      { url: '/icon.png?v=2', sizes: '32x32', type: 'image/png' },
      { url: '/icon-192.png?v=2', sizes: '192x192', type: 'image/png' },
      { url: '/icon-512.png?v=2', sizes: '512x512', type: 'image/png' },
    ],
    apple: [{ url: '/apple-icon.png?v=2', sizes: '180x180', type: 'image/png' }],
  },
  appleWebApp: {
    capable: true,
    title: 'OET with Dr Ahmed Hesham',
  },
  openGraph: {
    title: 'OET with Dr Ahmed Hesham',
    description: 'OET preparation for healthcare professionals with courses, practice and smart study tools.',
    type: 'website',
  },
  // The marketing site (oetwithdrhesham.co.uk) is what ranks. Only /sign-in, /register and /get-app opt back in, each with its
  // own canonical: without this, every ?next= variant of an auth page was a duplicate URL in Google's index (220 of them, Nov 2026).
  robots: { index: false, follow: true },
};

export const viewport: Viewport = {
  width: 'device-width',
  initialScale: 1,
  maximumScale: 5,
  viewportFit: 'cover',
  themeColor: [
    { media: '(prefers-color-scheme: light)', color: '#f7f5ef' },
    { media: '(prefers-color-scheme: dark)', color: '#07111d' },
  ],
};

export default async function RootLayout({ children }: { children: React.ReactNode }) {
  const nonce = (await headers()).get('x-nonce') ?? undefined;
  // Resolve the active locale + load message bundles on the server so the
  // `NextIntlClientProvider` rendered inside `AppProviders` can hand them to
  // every client component beneath. Pages that don't call `useTranslations`
  // are unaffected — existing English-inline pages keep rendering as-is.
  const locale = await resolveLocale();
  // Everything except the Writing bundle: that is ~50-65 KB, and inlining it here put it in every
  // HTML response (sign-in, admin, expert, public pages). The learner layout adds it for the
  // learner routes, the only place Writing copy is shown (see app/(learner)/layout.tsx).
  const messages = await loadAllMessages(locale, { includeWriting: false });
  const direction = locale === 'ar' ? 'rtl' : 'ltr';
  return (
    <html lang={locale} dir={direction} className={`${bodyFont.variable} ${displayFont.variable}`} suppressHydrationWarning>
      <head>
        {/*
          CSP for Capacitor WebView and web — restrict script/style/connect sources.
          `frame-ancestors` is intentionally enforced only by response headers
          in next.config.ts; browsers ignore it when delivered through meta CSP.
        */}
        <meta
          httpEquiv="Content-Security-Policy"
          content={`default-src 'self'; ${metaScriptSrc}; style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; font-src 'self' https://fonts.gstatic.com; img-src 'self' data: blob: https:; connect-src 'self' blob: ${apiOrigins.join(' ')} ${apiWebSocketOrigins.join(' ')} ${zoomHttpOrigins.join(' ')} ${zoomWebSocketOrigins.join(' ')} ${paypalHttpOrigins.join(' ')} ${paymentEmbedOrigins.join(' ')} ${bunnyOrigins.join(' ')} https://*.oetwithdrhesham.co.uk wss://*.oetwithdrhesham.co.uk https://*.googleapis.com https://www.googletagmanager.com https://*.google-analytics.com https://*.analytics.google.com https://www.facebook.com https://connect.facebook.net https://analytics.tiktok.com ${turnstileOrigin} ${geminiLiveOrigins.join(' ')}; media-src 'self' blob: ${apiOrigins.join(' ')} ${zoomHttpOrigins.join(' ')} ${bunnyOrigins.join(' ')}; worker-src 'self' blob: ${zoomHttpOrigins.join(' ')}; frame-src 'self' ${zoomHttpOrigins.join(' ')} ${paypalHttpOrigins.join(' ')} ${bunnyPlayerOrigins.join(' ')} ${paymentEmbedOrigins.join(' ')} ${turnstileOrigin}; object-src 'none'; base-uri 'self'; form-action 'self';`}
        />
      </head>
      <body className="font-sans antialiased min-h-[var(--app-viewport-height,100dvh)] bg-background-light text-navy overflow-x-hidden selection:bg-primary/15 selection:text-navy" suppressHydrationWarning>
        {/*
          Inline bootstrap script. Rendered as a plain <script> rather than
          next/script so the per-request CSP nonce is guaranteed to reach the
          DOM attribute — next/script's beforeInteractive strategy hoists and
          doesn't reliably propagate nonce in production.
        */}
        <script
          nonce={nonce}
          suppressHydrationWarning
          dangerouslySetInnerHTML={{ __html: getRuntimeBootstrapScript() }}
        />
        <AppProviders nonce={nonce} locale={locale} messages={messages}>{children}</AppProviders>
      </body>
    </html>
  );
}
