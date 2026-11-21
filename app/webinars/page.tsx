import type { Metadata } from 'next';
import { WebinarsDirectory } from '@/components/webinars/webinars-directory';

export const metadata: Metadata = {
  title: 'OET Webinars | OET with Dr Hesham',
  description: 'Free live OET webinars with Dr Hesham on Zoom. See upcoming and previous webinars and register in under a minute.',
  robots: { index: true, follow: true },
  alternates: { canonical: '/webinars' },
};

export default function WebinarsPage() {
  return <WebinarsDirectory />;
}
