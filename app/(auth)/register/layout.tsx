import type { Metadata } from 'next';
import { publicPageSocial } from '@/lib/public-page-social';

const TITLE = 'Create your account';
// Says only what is true for every new account on any day: no free allowance, mock exam or assessment is promised here (10 Dec 2026 SEO audit, T6).
const DESCRIPTION = 'Create your OET with Dr Hesham account to prepare for the OET as a healthcare professional, explore courses and packages, and buy paid practice when you are ready.';

export const metadata: Metadata = {
  title: TITLE,
  description: DESCRIPTION,
  robots: { index: true, follow: true },
  ...publicPageSocial({ path: '/register', title: TITLE, description: DESCRIPTION }),
};

export default function SegmentLayout({ children }: { children: React.ReactNode }) {
  return children;
}