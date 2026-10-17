'use client';

import { useParams } from 'next/navigation';
import { PaperStatusView } from '@/components/domain/writing/paper/PaperStatusView';

export default function WritingPaperStatusPage() {
  const params = useParams<{ id: string }>();
  const attemptId = String(params?.id ?? '');
  if (!attemptId) return null;
  return <PaperStatusView attemptId={attemptId} />;
}
