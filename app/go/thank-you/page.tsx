import type { Metadata } from 'next';
import { Suspense } from 'react';
import { AdsThankYou } from '@/components/ads-funnel/ads-thank-you';

export const metadata: Metadata = {
  title: 'Thank you | OET with Dr Hesham',
  robots: { index: false, follow: false },
};

export default function AdsThankYouRoute() {
  return (
    <Suspense fallback={null}>
      <AdsThankYou />
    </Suspense>
  );
}
