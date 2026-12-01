/**
 * The ads landing host (docs/ADS-FUNNEL-2026-12-01.md section 3). Runtime-neutral: read by proxy.ts (Edge) and app/robots.ts.
 * `go.localhost` is the local development twin.
 */
const ADS_HOSTS = new Set(['go.oetwithdrhesham.co.uk', 'go.localhost']);

/** First host from a `host` / `x-forwarded-host` value, lower-case, without a port. */
export function normalizeHost(value: string | null | undefined): string {
  return (value ?? '').split(',')[0]!.trim().toLowerCase().replace(/:\d+$/, '');
}

export function isAdsHost(value: string | null | undefined): boolean {
  return ADS_HOSTS.has(normalizeHost(value));
}

/** The host a request was made to: the forwarded host when a proxy sets one, else the Host header. */
export function requestHost(headers: { get(name: string): string | null }): string {
  return normalizeHost(headers.get('x-forwarded-host') || headers.get('host'));
}

/** Public paths of the ads host that map onto the /go route. Anything else is served as on the app host. */
export function adsHostRewrite(pathname: string): string | null {
  if (pathname === '/' || pathname === '') return '/go';
  if (pathname === '/thank-you') return '/go/thank-you';
  return null;
}
