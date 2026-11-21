'use client';

import { useParams } from 'next/navigation';

import { WebinarWorkspace } from '@/components/admin/webinars/webinar-workspace';

/** Admin Panel > Webinars > one webinar. The workspace holds the editor, Zoom, emails, registrants, report and audit. */
export default function AdminWebinarPage() {
  const params = useParams<{ id: string }>();
  const id = typeof params?.id === 'string' ? decodeURIComponent(params.id) : '';
  if (!id) return null;
  return <WebinarWorkspace id={id} />;
}
