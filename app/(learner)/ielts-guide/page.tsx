'use client';

import { useEffect } from 'react';
import Link from 'next/link';
import { Globe, Mail } from 'lucide-react';
import { LearnerPageHero } from '@/components/domain';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { analytics } from '@/lib/analytics';

export default function IeltsGuidePage() {
  useEffect(() => {
    analytics.track('page_viewed', { page: 'ielts-guide' });
  }, []);

  return (
    <>
      {/* No highlight chips: "beta gated" and "OET only" restated the description, they were not data. */}
      <LearnerPageHero
        eyebrow="IELTS"
        icon={Globe}
        accent="primary"
        title="IELTS preparation is not available yet"
        description="This platform is built for the OET. IELTS practice and guidance are not available at the moment."
      />
      <InlineAlert variant="info" live="polite" title="IELTS unavailable">
        IELTS practice is not open yet. Everything you need to prepare for the OET is available from your dashboard.
      </InlineAlert>
      <div className="flex flex-wrap gap-3">
        <Button asChild>
          <Link href="/support">
            <Mail className="h-4 w-4" aria-hidden="true" /> Contact support
          </Link>
        </Button>
        <Button asChild variant="outline">
          <Link href="/dashboard">Return to dashboard</Link>
        </Button>
      </div>
    </>
  );
}
