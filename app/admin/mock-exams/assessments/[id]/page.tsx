'use client';

import { useParams } from 'next/navigation';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { MockExamAssessmentWorkspace } from '@/components/mock-exams/assessment-workspace';

/** Admin Panel > Mock Examination Centre > one human assessment (the shared mentor/admin workspace). */
export default function AdminMockExamAssessmentPage() {
  const params = useParams<{ id: string }>();
  const id = typeof params?.id === 'string' ? decodeURIComponent(params.id) : '';
  if (!id) return null;
  return (
    <AdminPageShell>
      <MockExamAssessmentWorkspace apiBase="/v1/admin/mock-exams" assessmentId={id} backHref="/admin/mock-exams?tab=assessments" />
    </AdminPageShell>
  );
}
