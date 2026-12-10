import type { Metadata } from 'next';

export const metadata: Metadata = {
  title: 'Create your account',
  // Says only what is true for every new account on any day: no free allowance, mock exam or assessment is promised here (10 Dec 2026 SEO audit, T6).
  description: 'Create your OET with Dr Hesham account to prepare for the OET as a healthcare professional, explore our courses and packages, and unlock paid practice when you are ready.',
  alternates: { canonical: 'https://app.oetwithdrhesham.co.uk/register' },
  robots: { index: true, follow: true },
};

export default function SegmentLayout({ children }: { children: React.ReactNode }) {
  return children;
}