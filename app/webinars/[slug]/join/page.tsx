import type { Metadata } from 'next';
import { WebinarPublicJoin } from '@/components/webinars/webinar-public-join';

// A join page, not content: it must never be indexed or cached.
export const metadata: Metadata = {
  title: { absolute: 'Joining the webinar | OET with Dr Ahmed Hesham' },
  robots: { index: false, follow: false },
};

export default async function WebinarJoinPage({ params }: { params: Promise<{ slug: string }> }) {
  const { slug } = await params;
  return <WebinarPublicJoin slug={slug} />;
}
