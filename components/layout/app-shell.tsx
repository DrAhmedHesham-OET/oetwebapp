'use client';

import { Suspense, type ReactNode, useContext, useEffect, useState } from 'react';
import { motion } from 'motion/react';
import { AuthGuard } from '@/components/auth/auth-guard';
import { EmailVerificationBanner } from '@/components/domain/email-verification-banner';
import { OfflineBanner } from '@/components/layout/offline-banner';
import { AuthContext, AuthProvider } from '@/contexts/auth-context';
import type { UserRole } from '@/lib/types/auth';
import { cn } from '@/lib/utils';
import { usePathname } from 'next/navigation';
import { type NavGroup, type NavItem, type ShellUserSummary, Sidebar, getWorkspaceHomeHref } from './sidebar';
import { BottomNav } from './bottom-nav';
import { FocusExitControl, FocusExitProvider } from './focus-exit';
import { GlobalSearch } from './global-search';
import { isExamOrLiveRoute } from './learner-dashboard-route-policy';
import { TopNav, type MobileMenuSection } from './top-nav';
import { TourAutoTrigger } from '@/components/onboarding/tour-auto-trigger';

/** Scrolls the main content area to top on every mount (triggered by route change via key={pathname}). */
function ScrollReset() {
  useEffect(() => {
    const el = document.getElementById('main-content');
    if (el) el.scrollTop = 0;
  }, []);
  return null;
}

export interface AppShellProps {
  children: ReactNode;
  pageTitle?: string;
  subtitle?: string;
  backHref?: string;
  distractionFree?: boolean;
  navActions?: ReactNode;
  className?: string;
  navItems?: NavItem[];
  navGroups?: NavGroup[];
  mobileNavItems?: NavItem[];
  mobileMenuSections?: MobileMenuSection[];
  /** Palette rows when they should be wider than the visible nav (admin searches every page, not just its 6 menu items). */
  searchNav?: NavGroup[];
  userSummary?: ShellUserSummary;
  requireAuth?: boolean;
  requiredRole?: UserRole;
  workspaceRole?: UserRole;
}

function ShellFallback() {
  return (
    <div className="flex min-h-[var(--app-viewport-height,100dvh)] items-center justify-center px-6 pt-[var(--safe-area-inset-top)] pb-[var(--safe-area-inset-bottom)]">
      <div className="page-surface w-full max-w-sm rounded-surface px-6 py-8 text-center shadow-lg" role="status" aria-live="polite">
        <div className="mx-auto mb-4 h-8 w-8 rounded-full border-2 border-primary/30 border-t-primary animate-spin" aria-hidden="true" />
        <p className="text-sm font-semibold text-navy">Loading workspace...</p>
      </div>
    </div>
  );
}

export function AppShell({
  children,
  pageTitle,
  distractionFree = false,
  navActions,
  className,
  navItems,
  navGroups,
  mobileNavItems,
  mobileMenuSections,
  searchNav,
  userSummary,
  requireAuth = true,
  requiredRole,
  workspaceRole,
}: AppShellProps) {
  const authContext = useContext(AuthContext);
  const hasAuthProvider = authContext !== null;
  // Staff shells pass userSummary explicitly; the learner shell historically did
  // not, so the header/sidebar fell back to a generic "User". Derive it from the
  // auth session whenever the caller omitted it.
  const effectiveUserSummary: ShellUserSummary | undefined = userSummary ?? (authContext?.user
    ? { displayName: authContext.user.displayName ?? null, email: authContext.user.email ?? null }
    : undefined);
  const pathname = usePathname() ?? 'root';
  // Route entrance only after a client navigation, never on first paint
  // (adjust-state-on-prop-change; false on server and client, so no hydration diff).
  const [firstPath] = useState(pathname);
  const [navigated, setNavigated] = useState(false);
  if (!navigated && pathname !== firstPath) setNavigated(true);
  const isAdminWorkspace = workspaceRole === 'admin' || requiredRole === 'admin';
  const isLearnerWorkspace = (workspaceRole ?? requiredRole) === 'learner' && !isAdminWorkspace;
  const [sidebarCollapsed, setSidebarCollapsed] = useState(false);

  // Most signed-in pages set no metadata title, so name the tab after the page heading.
  // Restore on leave only if nothing else (route metadata) has replaced the title since.
  useEffect(() => {
    if (!pageTitle) return;
    const previous = document.title;
    const next = `${pageTitle} | OET with Dr Ahmed Hesham`;
    document.title = next;
    return () => {
      if (document.title === next) document.title = previous;
    };
  }, [pageTitle]);

  // Ctrl/⌘K palette: one per shell (staff shells render two TopNavs), signed-in
  // only (public pages render this shell too), never on exam/live routes.
  const searchRole = workspaceRole ?? requiredRole;
  const searchEnabled = Boolean(authContext?.isAuthenticated)
    && Boolean(searchRole)
    && !distractionFree
    && !isExamOrLiveRoute(pathname);
  const [searchOpen, setSearchOpen] = useState(false);
  // Close it when the route changes under a shell that stays mounted.
  const [searchPath, setSearchPath] = useState(pathname);
  if (searchPath !== pathname) {
    setSearchPath(pathname);
    setSearchOpen(false);
  }
  const openSearch = searchEnabled ? () => setSearchOpen(true) : undefined;
  const searchSections = searchNav?.length ? searchNav : navGroups?.length ? navGroups : mobileMenuSections?.length ? mobileMenuSections : [{ label: 'Go to', items: navItems ?? [] }];

  const shellBackdrop = isAdminWorkspace ? null : (
    <div aria-hidden="true" className="pointer-events-none absolute inset-0 overflow-hidden">
      <div className="absolute left-1/2 top-0 h-64 w-[42rem] -translate-x-1/2 rounded-full bg-primary/10 blur-3xl" />
      <div className="absolute -left-24 top-24 h-72 w-72 rounded-full bg-info/10 blur-3xl" />
      <div className="absolute bottom-0 right-0 h-72 w-72 rounded-full bg-warning/10 blur-3xl" />
    </div>
  );

  const shell = distractionFree ? (
    // Focus chrome has no brand, sidebar or bottom nav, so the header owns the
    // only way out: `FocusExitControl` (Back + Dashboard) with a confirmation
    // for a page whose attempt is live. The provider must wrap the header and
    // the page alike, since the page registers the guard.
    <FocusExitProvider homeHref={getWorkspaceHomeHref(workspaceRole ?? requiredRole)}>
      <div className="relative isolate flex h-[var(--app-viewport-height,100dvh)] flex-col overflow-hidden bg-background-light text-navy">
        {shellBackdrop}
        <a
          href="#main-content"
          className="sr-only focus:not-sr-only focus:fixed focus:left-4 focus:top-4 focus:z-[100] focus:rounded-2xl focus:bg-primary focus:px-4 focus:py-2 focus:text-white focus:shadow-lg dark:focus:bg-primary-700"
        >
          Skip to content
        </a>
        <TopNav
          pageTitle={pageTitle}
          actions={navActions}
          items={mobileNavItems ?? navItems}
          sectionedItems={mobileMenuSections}
          userSummary={effectiveUserSummary}
          workspaceRole={workspaceRole}
          exitControl={<FocusExitControl />}
        />
        {/* No route animation here: exam players and focus workspaces (DESIGN.md §5). */}
        <motion.main
          id="main-content"
          tabIndex={-1}
          key={pathname}
          layout="position"
          // Focus chrome has no bottom nav, so the content clears the home indicator itself.
          className={cn('relative z-10 flex flex-1 min-h-0 flex-col overflow-x-hidden overflow-y-auto overscroll-contain pt-4 pb-[max(1rem,var(--safe-area-inset-bottom))] lg:py-6', className)}
        >
          <ScrollReset />
          {children}
        </motion.main>
      </div>
    </FocusExitProvider>
  ) : isLearnerWorkspace ? (
    // Learner workspace: one full-width header across the top, sidebar beneath
    // it. Admin/expert keep the original sidebar-beside-header arrangement.
    <div className="relative isolate flex h-[var(--app-viewport-height,100dvh)] flex-col overflow-hidden bg-background-light text-navy">
      {shellBackdrop}
      <a
        href="#main-content"
        className="sr-only focus:not-sr-only focus:fixed focus:left-4 focus:top-4 focus:z-[100] focus:rounded-2xl focus:bg-primary focus:px-4 focus:py-2 focus:text-white focus:shadow-lg dark:focus:bg-primary-700"
      >
        Skip to content
      </a>
      <TopNav
        showBrand
        pageTitle={pageTitle}
        actions={navActions}
        items={mobileNavItems ?? navItems}
        sectionedItems={mobileMenuSections}
        userSummary={effectiveUserSummary}
        workspaceRole={workspaceRole}
        onOpenSearch={openSearch}
        onToggleSidebar={() => setSidebarCollapsed((current) => !current)}
        sidebarCollapsed={sidebarCollapsed}
      />
      <div className="relative z-10 flex min-h-0 flex-1">
        <Sidebar
          hideBrand
          className={cn(sidebarCollapsed && 'lg:hidden')}
          items={navItems}
          groups={navGroups}
          userSummary={effectiveUserSummary}
          workspaceRole={workspaceRole}
        />
        <div className="flex min-w-0 flex-1 min-h-0 flex-col">
          {/* The bottom padding / scroll-padding clear the fixed bottom nav by 1rem, so
              the last content and scrolled-to controls are never under it
              (globals.css adds the AI-assistant launcher's height when it shows).
              Same enter-only contract as the staff shell: client navigations only
              (a hard load never animates, protecting LCP), never on exam/live routes. */}
          <motion.main
            id="main-content"
            tabIndex={-1}
            key={pathname}
            layout="position"
            className={cn(
              'relative flex-1 min-h-0 overflow-x-hidden overflow-y-auto overscroll-contain py-4 pb-[calc(var(--bottom-nav-height)+var(--safe-area-inset-bottom)+1rem)] scroll-pb-[calc(var(--bottom-nav-height)+var(--safe-area-inset-bottom)+1rem)] lg:py-6 lg:pb-6 lg:scroll-pb-6',
              navigated && !isExamOrLiveRoute(pathname) && 'page-enter',
              className,
            )}
          >
            <ScrollReset />
            <EmailVerificationBanner />
            <OfflineBanner />
            {children}
          </motion.main>
        </div>
      </div>
      <BottomNav items={mobileNavItems} />
    </div>
  ) : (
    <div className="relative isolate flex h-[var(--app-viewport-height,100dvh)] flex-col overflow-hidden bg-background-light text-navy lg:flex-row">
      {shellBackdrop}
      <a
        href="#main-content"
        className="sr-only focus:not-sr-only focus:fixed focus:left-4 focus:top-4 focus:z-[100] focus:rounded-2xl focus:bg-primary focus:px-4 focus:py-2 focus:text-white focus:shadow-lg dark:focus:bg-primary-700"
      >
        Skip to content
      </a>
      <TopNav
        className="lg:hidden"
        pageTitle={pageTitle}
        actions={navActions}
        items={mobileNavItems ?? navItems}
        sectionedItems={mobileMenuSections}
        userSummary={effectiveUserSummary}
        workspaceRole={workspaceRole}
        onOpenSearch={openSearch}
      />
      <Sidebar items={navItems} groups={navGroups} userSummary={effectiveUserSummary} workspaceRole={workspaceRole} />
      <div className="relative z-10 flex min-w-0 flex-1 min-h-0 flex-col">
        <TopNav
          className="hidden lg:flex"
          pageTitle={pageTitle}
          actions={navActions}
          items={navItems}
          userSummary={effectiveUserSummary}
          workspaceRole={workspaceRole}
          onOpenSearch={openSearch}
        />
        {/* Enter-only CSS entrance; never an exit animation, which kept the old
            <main> mounted against the new route and rendered the page twice. */}
        <motion.main
          id="main-content"
          tabIndex={-1}
          key={pathname}
          layout="position"
          className={cn(
            'relative flex-1 min-h-0 overflow-x-hidden overflow-y-auto overscroll-contain py-4 pb-[calc(var(--bottom-nav-height)+var(--safe-area-inset-bottom)+1rem)] scroll-pb-[calc(var(--bottom-nav-height)+var(--safe-area-inset-bottom)+1rem)] lg:py-6 lg:pb-6 lg:scroll-pb-6',
            navigated && !isExamOrLiveRoute(pathname) && 'page-enter',
            className,
          )}
        >
          <ScrollReset />
          <EmailVerificationBanner />
          {children}
        </motion.main>
      </div>
      <BottomNav items={mobileNavItems} />
    </div>
  );

  const shellWithTour = (
    <>
      {shell}
      {searchEnabled && searchRole ? (
        <GlobalSearch open={searchOpen} onOpenChange={setSearchOpen} sections={searchSections} workspaceRole={searchRole} />
      ) : null}
      {requireAuth ? <TourAutoTrigger workspaceRole={workspaceRole} /> : null}
    </>
  );

  const content = requireAuth ? (
    <Suspense fallback={<ShellFallback />}>
      <AuthGuard requiredRole={requiredRole}>{shellWithTour}</AuthGuard>
    </Suspense>
  ) : shellWithTour;

  return requireAuth && !hasAuthProvider ? <AuthProvider>{content}</AuthProvider> : content;
}
