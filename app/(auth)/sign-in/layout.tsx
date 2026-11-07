import type { Metadata } from 'next';

export const metadata: Metadata = {
  title: 'Sign in',
  description: 'Sign in to your OET with Dr Hesham account to continue your preparation.',
  alternates: { canonical: 'https://app.oetwithdrhesham.co.uk/sign-in' },
  robots: { index: true, follow: true },
};

export default function SegmentLayout({ children }: { children: React.ReactNode }) {
  return children;
}