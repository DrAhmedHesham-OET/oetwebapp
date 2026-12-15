import type { Metadata } from 'next';
import type { ReactNode } from 'react';

/**
 * Ads landing surface (docs/ADS-FUNNEL-2026-12-01.md section 3): no learner shell, no public navigation, never indexed.
 * proxy.ts also sends `X-Robots-Tag: noindex, nofollow` for the go.oetwithdrhesham.co.uk host.
 */
export const metadata: Metadata = {
  title: { absolute: 'Find your OET package | OET with Dr Ahmed Hesham' },
  description: 'Choose your OET course or practice package and enrol in minutes.',
  robots: { index: false, follow: false, nocache: true, googleBot: { index: false, follow: false } },
};

export default function AdsFunnelLayout({ children }: { children: ReactNode }) {
  return children;
}
