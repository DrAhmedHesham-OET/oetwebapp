'use client';

import { useSearchParams } from 'next/navigation';
import { AuthPageGate } from '@/components/auth/auth-page-gate';
import { RegisterCandidateForm } from '@/components/auth/register/register-candidate-form';
import { RegisterForm } from '@/components/auth/register/register-original-form';
import { RegisterPlacementForm } from '@/components/auth/register/register-placement-form';
import { normalizeAuthNextPath } from '@/lib/auth/next-path';
import { useSignupCatalog } from '@/lib/hooks/use-signup-catalog';

export default function RegisterPage() {
  const searchParams = useSearchParams();
  // Minimal signup for the free placement test: identity + consent only —
  // healthcare-enrollment fields are deferred until the learner enrolls.
  const isPlacementSignup = searchParams?.get('purpose') === 'placement';
  const { candidateSignupEnabled } = useSignupCatalog();

  return (
    // An already signed-in visitor (e.g. from the website's "Explore Packages" / "Ask Sami"
    // links) goes straight to the destination they chose, not the dashboard.
    <AuthPageGate nextHref={normalizeAuthNextPath(searchParams?.get('next'))}>
      {isPlacementSignup ? <RegisterPlacementForm /> : candidateSignupEnabled ? <RegisterCandidateForm /> : <RegisterForm />}
    </AuthPageGate>
  );
}
