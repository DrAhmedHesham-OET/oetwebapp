'use client';

import { createContext, useContext, useMemo, useState, type ReactNode } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Gift } from 'lucide-react';
import { createPortal } from 'react-dom';
import { usePathname } from 'next/navigation';
import { useTranslations } from 'next-intl';
import { LearnerBreadcrumbs } from '@/components/domain/learner-breadcrumbs';
import { PresenceHeartbeat } from '@/components/shell/presence-heartbeat';
import { MotionStill } from '@/components/ui/motion-primitives';
import { AppShell, type AppShellProps } from './app-shell';
import { resolveLearnerChrome } from './learner-dashboard-route-policy';
import { LearnerWorkspaceContainer } from './learner-workspace-container';
import { learnerMainNavItems, learnerMobileNavItems, type NavItem } from './sidebar';
import { AuthContext } from '@/contexts/auth-context';
import { useFreeTrialStatus } from '@/hooks/use-free-trial-status';
import { freeTrialHasCentre } from '@/lib/api/free-trial';
import { fetchMockExamStatus } from '@/lib/api/mock-exams';
import { fetchTutorBookOffer } from '@/lib/api/tutor-book-offer';

/**
 * The "Coming Soon" pills of Mock Exams and Tutor Book (owner brief v1.2, 8 Dec 2026): shown until the area is released (Mock
 * Exams: release mode public; Tutor Book: the digital edition released by the owner). An unreadable state keeps the pill.
 */
function useLearnerNavComingSoon(items: NavItem[]): NavItem[] {
  const auth = useContext(AuthContext);
  const enabled = Boolean(auth && !auth.loading && auth.isAuthenticated && auth.user?.role === 'learner');
  const { data } = useQuery({
    queryKey: ['learner-nav-release', auth?.user?.userId ?? 'current'],
    queryFn: async () => {
      const [mocks, tutorBook] = await Promise.allSettled([fetchMockExamStatus(), fetchTutorBookOffer()]);
      return {
        '/mock-exams': mocks.status === 'fulfilled' && mocks.value.releaseMode === 'public',
        '/tutor-book': tutorBook.status === 'fulfilled' && tutorBook.value.released,
      } as Record<string, boolean>;
    },
    staleTime: 5 * 60_000,
    retry: false,
    enabled,
  });
  return useMemo(() => {
    if (!data) return items;
    return items.map((item) => (item.statusLabel && data[item.href] ? { ...item, statusLabel: undefined } : item));
  }, [items, data]);
}

/**
 * The learner menu with the one-time Free Practice Trial's entry (owner specification 8 Dec 2026): "Free Practice" right after the
 * Dashboard, with the free balance in its label, while one-time mode is live and the account has a trial. Everything else unchanged.
 */
function useLearnerNavWithFreeTrial(items: NavItem[]): NavItem[] {
  const { status } = useFreeTrialStatus();
  return useMemo(() => {
    if (!freeTrialHasCentre(status) || items.some((item) => item.href === '/free-practice')) return items;
    const wallet = status.state === 'granted' || status.state === 'exhausted';
    const entry: NavItem = {
      href: '/free-practice',
      label: 'Free Practice',
      mobileLabel: 'Free',
      sidebarLabel: wallet ? `Free Practice · ${status.balance} credits` : 'Free Practice',
      icon: <Gift className="w-5 h-5" />,
      matchPrefix: '/free-practice',
      keywords: 'free trial credits',
    };
    const dashboardIndex = items.findIndex((item) => item.href === '/');
    const next = [...items];
    next.splice(dashboardIndex >= 0 ? dashboardIndex + 1 : 0, 0, entry);
    return next;
  }, [items, status]);
}

/**
 * The TopNav actions element of the layout-owned learner shell: `undefined`
 * outside app/(learner)/layout.tsx, `null` inside it until the header mounts.
 */
const LearnerShellSlot = createContext<HTMLElement | null | undefined>(undefined);

/** Renders page-owned header actions into the learner shell's TopNav. */
export function LearnerNavActions({ children }: { children: ReactNode }) {
  const slot = useContext(LearnerShellSlot);
  return slot ? createPortal(children, slot) : null;
}

export interface LearnerDashboardShellProps extends AppShellProps {
  workspaceClassName?: string;
  children: ReactNode;
}

export function LearnerDashboardShell({
  children,
  workspaceClassName,
  distractionFree,
  mobileMenuSections,
  mobileNavItems,
  navItems,
  navActions,
  ...shellProps
}: LearnerDashboardShellProps) {
  // Learner sidebar (owner brief v1.2, 8 Dec 2026): learnerMainNavItems in sidebar.tsx is the one order, with Mock Exams and
  // Tutor Book marked Coming Soon until released. The legacy Learn group (Grammar/Classes/Lessons/Strategies/Conversation) is
  // not surfaced in the candidate workspace.
  const learnerNavItems = useLearnerNavComingSoon(useLearnerNavWithFreeTrial(navItems ?? learnerMainNavItems));
  const learnerMobileMenuSections = mobileMenuSections ?? [
    { label: 'Practice', items: learnerNavItems },
  ];
  const learnerBottomNavItems = mobileNavItems ?? learnerMobileNavItems;

  return (
    <AppShell
      requiredRole="learner"
      distractionFree={distractionFree}
      navActions={navActions}
      {...shellProps}
      navItems={learnerNavItems}
      mobileNavItems={learnerBottomNavItems}
      mobileMenuSections={learnerMobileMenuSections}
      workspaceRole="learner"
    >
      <LearnerWorkspaceContainer className={workspaceClassName}>
        {distractionFree ? children : (
          <>
            <LearnerBreadcrumbs />
            <div className="learner-page-flow">{children}</div>
          </>
        )}
      </LearnerWorkspaceContainer>
    </AppShell>
  );
}

/**
 * The learner shell for every page in app/(learner), mounted once by its
 * layout so TopNav, Sidebar, BottomNav and AuthGuard persist across learner
 * navigations. The chrome comes from the URL (resolveLearnerChrome):
 * self-chromed routes render bare, focus routes distraction-free. Pages add
 * header actions through LearnerNavActions.
 */
export function LearnerShellLayout({ children }: { children: ReactNode }) {
  const t = useTranslations();
  const chrome = resolveLearnerChrome(usePathname());
  const [slot, setSlot] = useState<HTMLElement | null>(null);

  const shell = chrome.mode === 'none' ? children : (
    <LearnerDashboardShell
      distractionFree={chrome.mode === 'focus'}
      requireAuth={chrome.requireAuth}
      pageTitle={chrome.titleKey ? t(chrome.titleKey) : chrome.title}
      navActions={<span ref={setSlot} className="contents" />}
    >
      <LearnerShellSlot.Provider value={slot}>{children}</LearnerShellSlot.Provider>
    </LearnerDashboardShell>
  );

  // Exam and live routes never animate (DESIGN.md §5): the whole shell, header
  // flourishes included, holds still. Always rendered, so the shell never remounts.
  return (
    <>
      <PresenceHeartbeat />
      <MotionStill still={chrome.examOrLive}>{shell}</MotionStill>
    </>
  );
}
