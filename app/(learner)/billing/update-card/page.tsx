'use client';

import { useEffect, useState } from 'react';
import { useSearchParams, useRouter } from 'next/navigation';
import { CreditCard } from 'lucide-react';
import { LearnerPageHero } from '@/components/domain';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { InlineAlert } from '@/components/ui/alert';
import { MotionSection } from '@/components/ui/motion-primitives';
import { Skeleton } from '@/components/ui/skeleton';
import { apiClient } from '@/lib/api';

interface RedeemResponse {
  userId: string;
  subscriptionId: string;
}

/**
 * Phase 5 — redeem a one-time signed link emailed during dunning so a
 * learner can update their saved payment method without logging in.
 * After redeeming the token, redirect into the existing checkout-session
 * card-update flow.
 */
export default function UpdateCardPage() {
  const params = useSearchParams();
  const router = useRouter();
  const token = params?.get('token') ?? null;

  const [state, setState] = useState<'loading' | 'success' | 'invalid'>('loading');
  const [details, setDetails] = useState<RedeemResponse | null>(null);

  useEffect(() => {
    if (!token) {
      setState('invalid');
      return;
    }
    (async () => {
      try {
        // AllowAnonymous endpoint: apiClient omits the bearer when signed out.
        setDetails(await apiClient.get<RedeemResponse>(`/v1/billing/update-card/${encodeURIComponent(token)}`));
        setState('success');
      } catch {
        setState('invalid');
      }
    })();
  }, [token]);

  return (
    <>
      <LearnerPageHero
        icon={CreditCard}
        eyebrow="Billing"
        title="Update your card"
        description="This one-time link from your billing email takes you back to your subscription."
      />

      <MotionSection>
        <Card padding="lg" className="space-y-4">
          {state === 'loading' && <Skeleton className="h-24 w-full rounded-xl" />}

          {state === 'invalid' && (
            <InlineAlert variant="error">
              This link is invalid, expired, or has already been used. Sign in and open your billing page to review your subscription.
            </InlineAlert>
          )}

          {state === 'success' && details && (
            <p className="text-sm text-navy">
              Your link is verified. Sign in and open your billing page to review your subscription and payment options.
            </p>
          )}

          {state !== 'loading' && (
            <div className="flex justify-end">
              <Button onClick={() => router.push('/billing')}>Open billing</Button>
            </div>
          )}
        </Card>
      </MotionSection>
    </>
  );
}
