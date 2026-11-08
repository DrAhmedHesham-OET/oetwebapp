'use client';

import { useParams } from 'next/navigation';

import { CampaignWorkspace } from '@/components/admin/marketing/email-campaigns/campaign-workspace';

/**
 * Admin Panel > Marketing > Email campaigns > one campaign (route `new` creates one). The editor, preview, test email, send review,
 * history and recipient log are all in the workspace; this page only reads the address.
 */
export default function EmailCampaignPage() {
  const params = useParams<{ id: string }>();
  const id = typeof params?.id === 'string' ? decodeURIComponent(params.id) : '';
  if (!id) return null;
  return <CampaignWorkspace id={id} />;
}
