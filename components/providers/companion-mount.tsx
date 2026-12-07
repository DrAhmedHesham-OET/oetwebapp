'use client';

import { Suspense } from 'react';
import { usePathname, useSearchParams } from 'next/navigation';
import { useAuth } from '@/contexts/auth-context';
import { isAdsHost } from '@/lib/ads-funnel/host';
import { useFeatureFlagMap } from '@/hooks/use-feature-flag-map';
import { AiAssistantWidget } from '@/components/domain/ai-assistant';

/**
 * Mount point for the AI assistant floating launcher.
 *
 * Two surfaces share one widget:
 *
 * - **Learners** — the AI Learning Companion, gated on the server-owned
 *   `ai_learning_companion` flag (`LearnerOnly` endpoint, fail-closed,
 *   ships disabled as `flg-026`). See docs/ai-learning-companion/.
 * - **Admins** — the developer chatbot (`ai_assistant.admin`, full codebase
 *   toolset via AiFeatureToolGrants, SafetyGuard admin-gated mutations).
 *   Mounted unconditionally: staff need it even with the learner flag off,
 *   and its own permission check (`canAccessAiAssistant`) plus the
 *   role-derived server feature code keep learners out.
 *
 * Experts use their read-only staff chatbot, mounted like admins.
 * Unauthenticated visitors render nothing here (the widget's own
 * role check is authoritative; this mount only avoids the wasted flag fetch
 * for non-learners).
 */
const COMPANION_FLAG = 'ai_learning_companion';

export function CompanionMount() {
  // useSearchParams needs a Suspense boundary, or a statically prerendered page fails the build.
  return (
    <Suspense fallback={null}>
      <CompanionMountContent />
    </Suspense>
  );
}

function CompanionMountContent() {
  const { isAuthenticated, role } = useAuth();
  const pathname = usePathname();
  const searchParams = useSearchParams();
  // The ads landing page has no floating launcher of any kind (owner spec v1.2 page 5).
  const onAdsPage =
    pathname === '/go' ||
    (pathname?.startsWith('/go/') ?? false) ||
    (typeof window !== 'undefined' && isAdsHost(window.location.hostname));
  // Mock Examination Centre: no SAMI or coaching on its pages or on any part launched from it (`examCentre=1`).
  const inMockExam = (pathname?.startsWith('/mock-exams') ?? false) || searchParams?.get('examCentre') === '1';
  const isStaff = isAuthenticated && (role === 'admin' || role === 'expert');
  const isLearner = isAuthenticated && role === 'learner';
  const flags = useFeatureFlagMap([COMPANION_FLAG], isLearner && !onAdsPage && !inMockExam);

  if (onAdsPage || inMockExam) return null;

  // Admin chatbot: bottom-right, always available to staff — never gated on
  // the learner companion flag.
  if (isStaff) return <AiAssistantWidget role={role} />;

  if (!isLearner) return null;
  if (!flags[COMPANION_FLAG]) return null;

  // The widget applies its own role check (`canAccessAiAssistant`) on top.
  return <AiAssistantWidget role={role} />;
}
