import type { Metadata } from 'next';
import { Suspense } from 'react';
import { publicPageSocial } from '@/lib/public-page-social';
import { SignInPageContent } from './page-content';

const TITLE = 'Sign in | OET with Dr Ahmed Hesham';
const DESCRIPTION =
  'Sign in to your OET with Dr Ahmed Hesham account to continue listening, reading, writing, and speaking practice.';

/**
 * The bare /sign-in page is the one indexable sign-in address (layout: canonical + index). Every protected page a signed-out
 * visitor opens redirects here as /sign-in?next=<page>, which crawlers read as an indexable copy of that page
 * (/pricing, /catalog, /referral ... in the 10 Dec 2026 audit). A `next` destination marks a login hand-off, so those
 * addresses are noindex; links stay followable and the canonical is unchanged.
 */
export async function generateMetadata({
  searchParams,
}: {
  searchParams: Promise<Record<string, string | string[] | undefined>>;
}): Promise<Metadata> {
  const params = await searchParams;
  const isHandOff = params.next !== undefined;
  return {
    title: { absolute: TITLE },
    description: DESCRIPTION,
    ...publicPageSocial({ path: '/sign-in', title: TITLE, description: DESCRIPTION }),
    ...(isHandOff ? { robots: { index: false, follow: true } } : {}),
  };
}

export default function SignInPage() {
  return (
    <Suspense>
      <SignInPageContent />
    </Suspense>
  );
}
