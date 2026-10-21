'use client';

import { useParams } from 'next/navigation';
import { ListeningPostSubmitReview } from '@/components/domain/listening/post-submit/ListeningPostSubmitReview';

function firstParam(value: string | string[] | undefined) {
  return Array.isArray(value) ? value[0] : value;
}

/**
 * Post-submit Listening review. `/listening/results/[id]` renders the same component, so there is exactly one
 * post-submit page: result, one audio replay player, one inline "Show Script" control, then the detailed review.
 */
export default function ListeningReviewPage() {
  const params = useParams<{ id?: string | string[] }>();
  return <ListeningPostSubmitReview attemptId={firstParam(params?.id)} />;
}
