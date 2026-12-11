import type { Metadata } from 'next';
import { publicPageSocial } from '@/lib/public-page-social';

const TITLE = 'Download the OET with Dr Hesham App';
const DESCRIPTION = 'Get the OET with Dr Hesham app for iPhone, Android, Windows and Mac: your courses, practice and study tools in one place.';

export const metadata: Metadata = {
  title: TITLE,
  description: DESCRIPTION,
  robots: { index: true, follow: true },
  ...publicPageSocial({ path: '/get-app', title: TITLE, description: DESCRIPTION }),
};

export default function SegmentLayout({ children }: { children: React.ReactNode }) {
  return children;
}
