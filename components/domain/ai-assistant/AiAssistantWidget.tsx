'use client';

import { useState } from 'react';
import { usePathname } from 'next/navigation';
import { MessageSquare } from 'lucide-react';
import { canAccessAiAssistant } from '@/lib/ai-assistant/permissions';
import type { UserRole } from '@/lib/types/auth';
import { AiAssistantPanel } from './AiAssistantPanel';
import { SamiAvatar } from './SamiAvatar';

export interface AiAssistantWidgetProps {
  role: UserRole | null | undefined;
  hasNotification?: boolean;
}

// Pages whose price and Add to cart / Buy controls must never sit under the launcher. On phones the launcher
// steps aside there (lg+ keeps it: the sidebar layout leaves the bottom-right corner clear of the cards).
const PURCHASE_ROUTE = /^\/(subscriptions|catalog|marketplace\/packages|checkout|cart)(\/|$)/;

export function AiAssistantWidget({ role, hasNotification = false }: AiAssistantWidgetProps) {
  const [isOpen, setIsOpen] = useState(false);
  const pathname = usePathname();

  if (!canAccessAiAssistant(role)) return null;

  // Learners meet Sami; the staff assistants keep their own, neutral launcher.
  const isLearner = role === 'learner';

  // Small and quiet on purpose (48 px): it sits above the bottom navigation and the Android
  // gesture bar through the same inset variables the nav uses, so it never covers a nav item,
  // an exam control or the content being read. z-40 keeps modals and exam chrome above it.
  const base =
    'fixed right-3 bottom-[calc(var(--bottom-nav-height)+var(--safe-area-inset-bottom)+0.75rem)] lg:right-6 lg:bottom-6 z-40 flex h-12 w-12 items-center justify-center rounded-full shadow-md ring-2 ring-white/80 active:scale-[0.98] motion-reduce:active:scale-100 dark:ring-white/10 transition-[color,background-color,transform] duration-200 keyboard-hide-bottom-nav';
  const look = isLearner
    ? 'bg-lavender p-0'
    : 'bg-primary text-white hover:bg-primary-dark dark:bg-violet-700 dark:hover:bg-violet-600';

  return (
    <>
      <button
        onClick={() => setIsOpen((prev) => !prev)}
        // globals.css keys the extra #main-content bottom padding off this.
        data-ai-assistant-fab=""
        className={`${base} ${look} ${pathname && PURCHASE_ROUTE.test(pathname) ? 'max-lg:hidden' : ''}`}
        aria-label={isLearner ? (isOpen ? 'Close Sami' : 'Open Sami') : 'Toggle AI Assistant'}
        aria-expanded={isOpen}
      >
        {isLearner ? (
          <SamiAvatar size={48} title={null} />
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
