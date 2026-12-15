import type { Metadata } from 'next';
import { WebinarDetailPage } from '@/components/webinars/webinar-detail';

export const metadata: Metadata = {
  title: { absolute: 'OET Webinar | OET with Dr Ahmed Hesham' },
  description: 'A free live OET webinar with Dr Hesham on Zoom. Register to receive your personal joining link.',
  robots: { index: true, follow: true },
};

export default async function WebinarPage({ params }: { params: Promise<{ slug: string }> }) {
  const { slug } = await params;
  return <WebinarDetailPage slug={slug} />;
}
