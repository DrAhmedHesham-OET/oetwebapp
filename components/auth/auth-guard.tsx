'use client';

import { useEffect } from 'react';
import { usePathname, useRouter } from 'next/navigation';
import Image from 'next/image';
import { Calendar, CheckCircle2, Lock, Menu, Sparkles, Star } from 'lucide-react';
import type { ReactNode } from 'react';
import type { UserRole } from '@/lib/types/auth';
import { useAuth } from '@/contexts/auth-context';
import { defaultRouteForRole, roleSatisfiesRequired } from '@/lib/auth-routes';
import { normalizeAuthNextPath } from '@/lib/auth/next-path';
import { useExamDateGate, useWelcomeGate } from '@/hooks/use-exam-date-gate';
import { useAccountSetupPending } from '@/lib/ads-funnel/use-account-setup-pending';
import { LearnerDashboardLoadingCard } from '@/components/domain/learner-dashboard-loading';
import { LearnerPageHero } from '@/components/domain/learner-surface';
import { learnerMobileNavItems } from '@/components/layout/sidebar';

interface AuthGuardProps {
  children: ReactNode;
  requiredRole?: UserRole;
}

const EXAM_DATE_EXEMPT_PATHS = ['/goals', '/onboarding', '/onboarding-tour', '/placement-test'];

/// Unauthenticated visitors of these paths get the minimal placement
/// signup instead of the standard sign-in wall (existing accounts can
/// follow the sign-in link on that screen).
const PLACEMENT_SIGNUP_PATHS = ['/placement-test'];

/// An ads-checkout account still finishing registration may pay, upload a receipt and return to the ads pages;
/// every other learner page sends it to /complete-registration first (docs/ADS-FUNNEL-2026-12-01.md).
const ACCOUNT_SETUP_EXEMPT_PATHS = ['/checkout', '/billing', '/go', '/complete-registration', '/sign-out'];

function LearnerMobileNavigationLoadingState() {
  return (
    <nav
      aria-hidden="true"
      // Mirrors BottomNav's container classes exactly so the skeleton -> real swap does not move.
      className="lg:hidden fixed z-40 mx-auto max-w-md bottom-bar-surface rounded-[1.25rem] border border-border/60 px-1 py-1 shadow-[0_18px_40px_rgba(15,23,42,0.18)] keyboard-safe-floating-bottom start-[max(0.5rem,var(--safe-area-inset-left))] end-[max(0.5rem,var(--safe-area-inset-right))]"
    >
      <ul className="grid grid-cols-7 gap-1">
        {learnerMobileNavItems.map((item) => (
          <li key={item.href}>
            <span className="relative flex min-h-12 flex-col items-center justify-center gap-0.5 overflow-hidden rounded-[0.85rem] px-1 py-0.5 text-2xs font-semibold leading-none text-muted">
              <span className="relative z-10 rounded-full p-1 [&_svg]:h-[18px] [&_svg]:w-[18px]">
                {item.icon}
              </span>
              <span className="relative z-10">{item.label}</span>
            </span>
          </li>
        ))}
      </ul>
    </nav>
  );
}

function LearnerSessionLoadingState() {
  return (
    <div
      className="relative isolate flex h-[var(--app-viewport-height,100dvh)] flex-col overflow-hidden bg-background-light text-navy"
      role="status"
      aria-busy="true"
      aria-label="Checking your session"
    >
      <div aria-hidden="true" className="pointer-events-none absolute inset-0 overflow-hidden">
        <div className="absolute left-1/2 top-0 h-64 w-[42rem] -translate-x-1/2 rounded-full bg-primary/10 blur-3xl" />
        <div className="absolute -left-24 top-24 h-72 w-72 rounded-full bg-info/10 blur-3xl" />
        <div className="absolute bottom-0 right-0 h-72 w-72 rounded-full bg-warning/10 blur-3xl" />
      </div>
      {/* Same structure as TopNav: the inset pads the outer header, the content row keeps its own
          height, so the skeleton header is exactly as tall as the real one (no layout shift). */}
      <header className="relative z-10 shrink-0 border-b border-border bg-surface safe-area-inset-top">
        <div className="flex h-14 items-center gap-3 ps-[max(0.75rem,var(--safe-area-inset-left))] pe-[max(0.75rem,var(--safe-area-inset-right))] lg:h-24 lg:px-5">
          <div className="flex shrink-0 items-center gap-2.5">
            <div className="flex h-10 w-10 items-center justify-center rounded-full border border-black/[0.06] bg-surface shadow-[0_1px_2px_rgba(15,23,42,0.03)] dark:border-white/[0.08]">
              <Menu className="h-5 w-5 text-muted" aria-hidden="true" />
            </div>
            <Image
              src="/brand/oet-with-dr-hesham-logo.png"
              alt=""
              width={1200}
              height={600}
              unoptimized
              priority
              className="h-[3.25rem] w-auto object-contain lg:h-[5.5rem]"
            />
          </div>
          <div className="ml-auto flex items-center justify-end gap-1.5 sm:gap-2">
            <div className="h-10 w-10 rounded-full border border-black/[0.06] bg-surface shadow-[0_1px_2px_rgba(15,23,42,0.03)] dark:border-white/[0.08] lg:h-11 lg:w-11" />
            <div className="h-10 w-10 rounded-full border border-black/[0.06] bg-surface shadow-[0_1px_2px_rgba(15,23,42,0.03)] dark:border-white/[0.08] lg:h-11 lg:w-11" />
            <div className="h-10 w-10 rounded-full border border-black/[0.06] bg-primary/10 shadow-[0_1px_2px_rgba(15,23,42,0.03)] dark:border-white/[0.08] lg:h-11 lg:w-11" />
          </div>
        </div>
      </header>
      <div className="relative z-10 flex min-h-0 flex-1">
        <aside aria-hidden="true" className="hidden w-[104px] shrink-0 border-r border-black/[0.06] bg-surface lg:block" />
        <main className="min-w-0 flex-1 overflow-x-hidden overflow-y-auto overscroll-contain py-4 pb-[calc(var(--bottom-nav-height)+var(--safe-area-inset-bottom)+1rem)] lg:py-6 lg:pb-6">
          <div className="mx-auto w-full max-w-[1200px] ps-[max(1rem,var(--safe-area-inset-left))] pe-[max(1rem,var(--safe-area-inset-right))] sm:px-6 lg:px-8">
            <div className="space-y-6">
              <LearnerPageHero
                eyebrow="Current Focus"
                icon={Sparkles}
                title="Keep today&apos;s priorities and exam signals in view"
                description="Decide your next action, check your readiness, and move forward with confidence."
                highlights={[
                  { icon: Calendar, label: 'Exam target', value: 'Loading…' },
                  { icon: Star, label: 'Pending reviews', value: 'Loading…' },
                  { icon: CheckCircle2, label: "Today's plan", value: 'Loading…' },
                ]}
                footer={<div aria-hidden="true" className="min-h-[104px]" />}
              />
              <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
                <LearnerDashboardLoadingCard />
              </div>
            </div>
          </div>
        </main>
      </div>
      <LearnerMobileNavigationLoadingState />
    </div>
  );
}

export function AuthGuard({ children, requiredRole }: AuthGuardProps) {
  const router = useRouter();
  const pathname = usePathname();
  const { loading, isAuthenticated, role, user, pendingMfaChallenge, pendingDeviceChallenge } = useAuth();
  const nextPath = pathname ?? '/';
  const isAuthRoute =
    nextPath === '/sign-in' ||
    nextPath === '/register' ||
    nextPath === '/register/success' ||
    nextPath === '/register/complete' ||
    nextPath === '/welcome' ||
    nextPath === '/terms' ||
    nextPath === '/privacy' ||
    nextPath === '/account-deletion' ||
    nextPath === '/support' ||
    nextPath === '/forgot-password' ||
    nextPath === '/forgot-password/verify' ||
    nextPath === '/reset-password' ||
    nextPath === '/reset-password/success' ||
    nextPath === '/verify-email' ||
    nextPath === '/mfa/challenge' ||
    nextPath === '/mfa/recovery' ||
    nextPath === '/mfa/setup' ||
    nextPath === '/device/verify' ||
    nextPath.startsWith('/auth/callback/');

  // Read from GET /v1/auth/me (refresh and sign-in responses never carry it). Unknown counts as not pending.
  const setupPending = useAccountSetupPending(!isAuthRoute && isAuthenticated && role === 'learner', user) === true;
  const examDateGateEnabled =
    !isAuthRoute &&
    isAuthenticated &&
    role === 'learner' &&
    // A setup-pending ads account answers these questions on /complete-registration; it is never sent to /welcome or /goals first.
    !setupPending &&
    !EXAM_DATE_EXEMPT_PATHS.some((path) => nextPath === path || nextPath.startsWith(`${path}/`));
  const accountSetupRedirect =
    !isAuthRoute &&
    isAuthenticated &&
    role === 'learner' &&
    setupPending &&
    !ACCOUNT_SETUP_EXEMPT_PATHS.some((path) => nextPath === path || nextPath.startsWith(`${path}/`));
  const examDateRequired = useExamDateGate(examDateGateEnabled);
  const welcomeRequired = useWelcomeGate(examDateGateEnabled);

  useEffect(() => {
    if (isAuthRoute) {
      return;
    }

    if (loading) {
      return;
    }

    // `pathname` drops the query string, so a package chosen on the pricing page (`/subscriptions?package=<slug>`) was lost
    // on the way through the Welcome and goals gates. The destination keeps its query; normalising it flattens any nested
    // `next` and refuses an unsafe value, falling back to the bare path.
    const returnPath = normalizeAuthNextPath(`${nextPath}${window.location.search}`) ?? nextPath;

    if (pendingMfaChallenge) {
      router.replace(`/mfa/challenge?next=${encodeURIComponent(returnPath)}`);
      return;
    }

    if (pendingDeviceChallenge) {
      router.replace(`/device/verify?next=${encodeURIComponent(returnPath)}`);
      return;
    }

    if (!isAuthenticated) {
      const isPlacementEntry = PLACEMENT_SIGNUP_PATHS.some(
        (path) => nextPath === path || nextPath.startsWith(`${path}/`),
      );
      // The placement entry keeps its query string (utm_*, referral) inside `next`,
      // so the register page can still attribute the visit; `pathname` alone drops it.
      const placementNext = typeof window === 'undefined' ? nextPath : `${nextPath}${window.location.search}`;
      const registerHref = isPlacementEntry
        ? `/register?purpose=placement&next=${encodeURIComponent(placementNext)}`
        : `/sign-in?next=${encodeURIComponent(returnPath)}`;
      router.replace(registerHref);
      return;
    }

    if (requiredRole && !roleSatisfiesRequired(role, requiredRole)) {
      router.replace(role ? defaultRouteForRole(role) : '/');
      return;
    }

    if (accountSetupRedirect) {
      router.replace('/complete-registration');
      return;
    }

    // Shown once, only to an account from the one-page signup. The server says so; a legacy member can never reach this.
    if (examDateGateEnabled && welcomeRequired) {
      router.replace(`/welcome?next=${encodeURIComponent(returnPath)}`);
      return;
    }

    if (examDateGateEnabled && examDateRequired) {
      // Keep the page the learner was heading to; /goals returns there after saving.
      router.replace(`/goals?required=examDate&next=${encodeURIComponent(returnPath)}`);
    }
  }, [isAuthenticated, isAuthRoute, loading, nextPath, pendingMfaChallenge, pendingDeviceChallenge, requiredRole, role, router, examDateGateEnabled, examDateRequired, welcomeRequired, accountSetupRedirect]);

  if (isAuthRoute) {
    return <>{children}</>;
  }

  const blockedOnExamDate = accountSetupRedirect || (examDateGateEnabled && (examDateRequired === true || welcomeRequired === true));

  if (loading || pendingMfaChallenge || pendingDeviceChallenge || !isAuthenticated || (requiredRole && !roleSatisfiesRequired(role, requiredRole)) || blockedOnExamDate) {
    if (requiredRole === 'learner' && !pendingMfaChallenge && !pendingDeviceChallenge && !blockedOnExamDate) {
      return <LearnerSessionLoadingState />;
    }

    return (
      <div className="flex min-h-[var(--app-viewport-height,100dvh)] w-full items-center justify-center bg-background-light px-6 pt-[var(--safe-area-inset-top)] pb-[var(--safe-area-inset-bottom)]">
        <div className="flex flex-col items-center gap-4 text-center text-muted">
          <div className="flex h-14 w-14 items-center justify-center rounded-2xl bg-primary/10 text-primary">
            <Lock className="h-6 w-6 animate-pulse" />
          </div>
          <div className="space-y-1">
            <p className="text-sm font-semibold text-navy">Checking your session</p>
            <p className="text-xs text-muted">We&apos;re routing you to the correct workspace.</p>
          </div>
        </div>
      </div>
    );
  }

  return <>{children}</>;
}
