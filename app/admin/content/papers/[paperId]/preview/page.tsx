'use client';

import { use, useCallback, useEffect, useState } from 'react';
import { AdminSettingsLayout } from '@/components/admin/layout/admin-settings-layout';
import { ListeningPaperPreview } from '@/components/admin/content/paper-preview/listening-paper-preview';
import { ReadingPaperPreview } from '@/components/admin/content/paper-preview/reading-paper-preview';
import { StructurePaperPreview } from '@/components/admin/content/paper-preview/structure-paper-preview';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { InlineAlert } from '@/components/ui/alert';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import { getContentPaper } from '@/lib/content-upload-api';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import { useCurrentUser } from '@/lib/hooks/use-current-user';

type PageStatus = 'loading' | 'success' | 'error';

/**
 * The one admin paper Preview. It looks up the paper's subtest and renders that subtest's
 * existing preview view; Writing and other subtests keep the structure view this page had.
 * Reading and Listening previews used to be separate pages (now redirected here).
 */
export default function AdminPaperPreviewPage({ params }: { params: Promise<{ paperId: string }> }) {
  const { paperId } = use(params);
  const { isAuthenticated, isLoading: isAdminLoading, role } = useAdminAuth();
  const { user, isLoading: isUserLoading } = useCurrentUser();
  // Strictest of the three former gates (the Reading and Listening route gate): Content read.
  const canViewContent = hasPermission(user?.adminPermissions, AdminPermission.ContentRead);

  const [status, setStatus] = useState<PageStatus>('loading');
  const [subtest, setSubtest] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    if (!canViewContent) return;
    setStatus('loading');
    try {
      const paper = await getContentPaper(paperId);
      setSubtest(paper.subtestCode.toLowerCase());
      setStatus('success');
    } catch (e) {
      setError((e as Error).message ?? 'Failed to load paper.');
      setStatus('error');
    }
  }, [canViewContent, paperId]);

  useEffect(() => {
    if (!canViewContent) return;
    queueMicrotask(() => { void load(); });
  }, [canViewContent, load]);

  const breadcrumbs = [
    { label: 'Admin', href: '/admin' },
    { label: 'Content', href: '/admin/content' },
    { label: 'Papers', href: '/admin/content/papers' },
    { label: 'Preview' },
  ];

  if (isAdminLoading || isUserLoading) return null;
  if (!isAuthenticated || role !== 'admin') return null;
  if (!canViewContent) return (
    <AdminSettingsLayout title="Paper Preview" breadcrumbs={breadcrumbs}>
      <InlineAlert variant="error">You do not have permission to view paper content.</InlineAlert>
    </AdminSettingsLayout>
  );

  if (status === 'success') {
    if (subtest === 'reading') return <ReadingPaperPreview paperId={paperId} />;
    if (subtest === 'listening') return <ListeningPaperPreview paperId={paperId} />;
    return <StructurePaperPreview paperId={paperId} />;
  }

  return (
    <AdminSettingsLayout title="Paper Preview" breadcrumbs={breadcrumbs}>
      <AsyncStateWrapper status={status} errorMessage={error ?? undefined} onRetry={load}>
        {null}
      </AsyncStateWrapper>
    </AdminSettingsLayout>
  );
}
