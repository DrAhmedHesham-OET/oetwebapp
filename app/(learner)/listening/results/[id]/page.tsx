'use client';

import { useParams } from 'next/navigation';
import { ListeningPostSubmitReview } from '@/components/domain/listening/post-submit/ListeningPostSubmitReview';

function firstParam(value: string | string[] | undefined) {
  return Array.isArray(value) ? value[0] : value;
}

/**
 * Where a submitted Listening attempt lands. `/listening/review/[id]` renders the same component, so a learner never
 * meets two overlapping post-submit screens (owner remediation spec LIS-03, 21 Oct 2026).
 */
export default function ListeningResults() {
  const params = useParams<{ id?: string | string[] }>();
  return <ListeningPostSubmitReview attemptId={firstParam(params?.id)} />;
}
