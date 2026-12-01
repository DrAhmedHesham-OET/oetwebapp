import { Suspense } from 'react';
import { AdsLandingPage } from '@/components/ads-funnel/ads-landing-page';

export default function AdsLandingRoute() {
  return (
    <Suspense fallback={null}>
      <AdsLandingPage />
    </Suspense>
  );
}
