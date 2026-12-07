'use client';

import { useParams } from 'next/navigation';
import { MockExamAssessmentWorkspace } from '@/components/mock-exams/assessment-workspace';

export default function ExpertMockExamAssessmentPage() {
  const params = useParams();
  const raw = params?.id;
  const id = Array.isArray(raw) ? raw[0] ?? '' : raw ?? '';
  if (!id) return null;
  return <MockExamAssessmentWorkspace apiBase="/v1/expert/mock-exams" assessmentId={id} backHref="/expert/mock-exams?tab=assessments" />;
}
