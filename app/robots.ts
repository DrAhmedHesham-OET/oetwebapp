import type { MetadataRoute } from 'next';
import { headers } from 'next/headers';
import { isAdsHost, requestHost } from '@/lib/ads-funnel/host';

const PUBLIC_ORIGIN = 'https://app.oetwithdrhesham.co.uk';

export default async function robots(): Promise<MetadataRoute.Robots> {
  // The ads landing host (go.oetwithdrhesham.co.uk) is reachable by direct link only and is never crawled.
  if (isAdsHost(requestHost(await headers()))) {
    return { rules: [{ userAgent: '*', disallow: '/' }] };
  }
  return {
    rules: [
      {
        userAgent: '*',
        allow: [
          '/',
          '/sign-in',
          '/register',
          '/register/success',
          '/forgot-password',
          '/forgot-password/verify',
          '/reset-password',
          '/reset-password/success',
          '/privacy',
          '/terms',
          '/account-deletion',
          '/support',
          '/get-app',
          '/exam-guide',
          '/webinars',
        ],
        disallow: [
          '/admin',
          '/admin/',
          '/expert',
          '/expert/',
          '/tutor',
          '/tutor/',
          '/sponsor',
          '/sponsor/',
          '/billing',
          '/billing/',
          '/checkout',
          '/checkout/',
          '/settings',
          '/settings/',
          '/account',
          '/account/',
          '/reading',
          '/reading/',
          '/writing',
          '/writing/',
          '/listening',
          '/listening/',
          '/speaking',
          '/speaking/',
          '/mocks',
          '/mocks/',
          '/progress',
          '/dashboard',
          '/api/',
          '/auth/callback',
          '/auth/callback/',
          '/mfa/',
          '/device/',
          '/my-webinars',
          '/free-practice',
          '/go',
          '/go/',
          '/complete-registration',
        ],
      },
    ],
    sitemap: `${PUBLIC_ORIGIN}/sitemap.xml`,
    host: PUBLIC_ORIGIN,
  };
}
