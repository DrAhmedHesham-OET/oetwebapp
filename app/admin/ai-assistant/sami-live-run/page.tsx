import type { Metadata } from 'next';
import { SamiLiveRun } from '@/components/domain/admin/ai-assistant/sami-live-run';
import { SamiKnowledgeReindex } from '@/components/domain/admin/ai-assistant/sami-knowledge-reindex';

export const metadata: Metadata = {
  title: 'Sami live response run · Admin',
  description:
    'On-demand, admin-only run of the 200 canonical candidate questions against the production Sami chatbot, capturing the actual answers.',
};

export default function SamiLiveRunPage() {
  return (
    <>
      <SamiLiveRun />
      <SamiKnowledgeReindex />
    </>
  );
}
