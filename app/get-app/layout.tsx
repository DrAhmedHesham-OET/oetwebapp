import type { Metadata } from 'next';

export const metadata: Metadata = {
  title: 'Download the OET with Dr Hesham App',
  description: 'Get the OET with Dr Hesham app for iPhone, Android, Windows and Mac: your courses, practice and study tools in one place.',
  alternates: { canonical: 'https://app.oetwithdrhesham.co.uk/get-app' },
  robots: { index: true, follow: true },
};

export default function SegmentLayout({ children }: { children: React.ReactNode }) {
  return children;
}
