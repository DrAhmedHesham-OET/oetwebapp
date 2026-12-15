import type { Metadata } from 'next';
import { WebinarsDirectory } from '@/components/webinars/webinars-directory';
import { publicPageSocial } from '@/lib/public-page-social';

const TITLE = 'OET Webinars | OET with Dr Ahmed Hesham';
const DESCRIPTION = 'Free live OET webinars with Dr Hesham on Zoom. See upcoming and previous webinars and register in under a minute.';

export const metadata: Metadata = {
  title: { absolute: TITLE },
  description: DESCRIPTION,
  robots: { index: true, follow: true },
  ...publicPageSocial({ path: '/webinars', title: TITLE, description: DESCRIPTION }),
};

export default function WebinarsPage() {
  return <WebinarsDirectory />;
}
