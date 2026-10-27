'use client';

import { useSearchParams } from 'next/navigation';
import { AuthPageGate } from '@/components/auth/auth-page-gate';
import { RegisterForm } from '@/components/auth/register/register-original-form';
import { RegisterPlacementForm } from '@/components/auth/register/register-placement-form';
import { normalizeAuthNextPath } from '@/lib/auth/next-path';

export default function RegisterPage() {
  const searchParams = useSearchParams();
  // Minimal signup for the free placement test: identity + consent only —
  // healthcare-enrollment fields are deferred until the learner enrolls.
  const isPlacementSignup = searchParams?.get('purpose') === 'placement';

  return (
    // An already signed-in visitor (e.g. from the website's "Explore Packages" / "Ask Sami"
    // links) goes straight to the destination they chose, not the dashboard.
    <AuthPageGate nextHref={normalizeAuthNextPath(searchParams?.get('next'))}>
      {isPlacementSignup ? <RegisterPlacementForm /> : <RegisterForm />}
    </AuthPageGate>
  );
}
