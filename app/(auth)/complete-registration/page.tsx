import type { Metadata } from 'next';
import { Suspense } from 'react';
import { CompleteRegistrationForm } from '@/components/ads-funnel/complete-registration-form';

export const metadata: Metadata = {
  title: { absolute: 'Complete your registration | OET with Dr Ahmed Hesham' },
  robots: { index: false, follow: false },
};

export default function CompleteRegistrationPage() {
  return (
    <Suspense fallback={null}>
      <CompleteRegistrationForm />
    </Suspense>
  );
}
