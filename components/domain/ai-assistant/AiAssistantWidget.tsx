'use client';

import { useState } from 'react';
import { MessageSquare } from 'lucide-react';
import { canAccessAiAssistant } from '@/lib/ai-assistant/permissions';
import type { UserRole } from '@/lib/types/auth';
import { AiAssistantPanel } from './AiAssistantPanel';
import { SamiAvatar } from './SamiAvatar';

export interface AiAssistantWidgetProps {
  role: UserRole | null | undefined;
  hasNotification?: boolean;
}

export function AiAssistantWidget({ role, hasNotification = false }: AiAssistantWidgetProps) {
  const [isOpen, setIsOpen] = useState(false);

  if (!canAccessAiAssistant(role)) return null;

  // Learners meet Sami; the staff assistants keep their own, neutral launcher.
  const isLearner = role === 'learner';

  return (
    <>
      <button
        onClick={() => setIsOpen((prev) => !prev)}
        // globals.css keys the extra #main-content bottom padding off this.
        data-ai-assistant-fab=""
        // Small and quiet on purpose (48px, not the old 56px primary slab): it sits above the
        // bottom navigation and the Android gesture bar via the same inset variables the nav uses,
        // so it never covers a nav item, an exam control or the content being read.
        className="fixed right-3 bottom-[calc(var(--bottom-nav-height)+var(--safe-area-inset-bottom)+0.75rem)] lg:right-6 lg:bottom-6 z-40 flex h-12 w-12 items-center justify-center rounded-full bg-primary text-white shadow-md ring-2 ring-white/70 hover:bg-primary-dark active:scale-[0.98] motion-reduce:active:scale-100 dark:bg-violet-700 dark:ring-white/10 dark:hover:bg-violet-600 transition-[color,background-color,transform] duration-200 keyboard-hide-bottom-nav"
        aria-label={isLearner ? (isOpen ? 'Close Sami' : 'Open Sami') : 'Toggle AI Assistant'}
        aria-expanded={isOpen}
      >
        {isLearner ? (
          <SamiAvatar size={40} title={null} />
        ) : (
          <MessageSquare className="h-5 w-5" />
        )}
        {hasNotification && (
          <span
            className="absolute -top-0.5 -right-0.5 h-3 w-3 rounded-full bg-danger"
            data-testid="notification-indicator"
          />
        )}
      </button>
      {isOpen && <AiAssistantPanel onClose={() => setIsOpen(false)} />}
    </>
  );
}
