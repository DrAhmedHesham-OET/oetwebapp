'use client';

import { getMotionDelay, getMotionPresenceMode, getSurfaceMotion, prefersReducedMotion } from '@/lib/motion';
import { cn } from '@/lib/utils';
import { buildSupportMailto } from '@/lib/auth/support';
import { AuthContext } from '@/contexts/auth-context';
import { collectFeatureFlagKeys, isFeatureFlaggedItemVisible, useFeatureFlagMap } from '@/hooks/use-feature-flag-map';
import { PLACEMENT_NAV_HREF, usePlacementAccess } from '@/hooks/use-placement-access';
import type { UserRole } from '@/lib/types/auth';
import { ArrowDownToLine, HelpCircle, LogOut, Menu, RefreshCw, Settings, X } from 'lucide-react';
import dynamic from 'next/dynamic';
import Image from 'next/image';
import Link from 'next/link';
import { type ReactNode, useContext, useMemo, useRef, useState } from 'react';
import { SearchTrigger } from './global-search';
import { HEADER_CHIP, HEADER_CHIP_HOVER } from './header-chrome';
import { getWorkspaceSettingsHref, mainNavItems, NavStatusPill, type NavItem, type ShellUserSummary } from './sidebar';
import { usePathname, useRouter } from 'next/navigation';
import { NotificationCenter } from './notification-center';
import { LearnerStreakBadges } from './learner-streak-badges';
import { ProfileMenu } from './profile-menu';
import { AnimatePresence, motion, useReducedMotionConfig } from 'motion/react';
import { triggerImpactHaptic } from '@/lib/mobile/haptics';
import { getSurfaceTransition } from '@/lib/motion';
import { ThemeToggle } from '@/components/ui/theme-toggle';
import { useOverlayLifecycle } from '@/components/ui/modal';
import { TourLauncher } from '@/components/onboarding/tour-launcher';
import { getAppRuntimeKind } from '@/lib/runtime-signals';
import { hardReload } from '@/lib/shell/hard-reload';
import { useAppVersionGate } from '@/app/providers/AppVersionGateProvider';

// Shell-only, so it stays out of the web bundle (as in runtime-shell-bridges).
const UpdateDialog = dynamic(
  () => import('@/components/shell/UpdateDialog').then((module) => module.UpdateDialog),
  { ssr: false },
);

export interface MobileMenuSection {
  label: string;
  items: NavItem[];
}

interface TopNavProps {
  pageTitle?: string;
  className?: string;
  actions?: ReactNode;
  items?: NavItem[];
  sectionedItems?: MobileMenuSection[];
  userSummary?: ShellUserSummary;
  workspaceRole?: UserRole;
  /** Renders the brand lockup. Set when the header spans the full viewport
   *  width (learner workspace) rather than sitting beside the sidebar, which
   *  owns the logo in the other workspaces. */
  showBrand?: boolean;
  /** Opens the Ctrl/⌘K palette AppShell mounts. Search triggers render only
   *  when set (signed in, not distraction-free, not an exam/live route). */
  onOpenSearch?: () => void;
  /** Exit affordance for distraction-free headers, which have no brand, no
   *  sidebar and no bottom nav. Supplied by AppShell's `distractionFree`
   *  branch so every focus screen keeps a way back to the workspace. */
  exitControl?: ReactNode;
  /** Desktop sidebar collapse. Supplying this reveals the menu button at lg+,
   *  where it would otherwise be a mobile-only control. */
  onToggleSidebar?: () => void;
  sidebarCollapsed?: boolean;
}

/** Bordered circular icon button used by the bell and theme toggle.
 *  40px on mobile so the header reads like a native app bar, with a 44px tap
 *  area (touch-expand); full-size (44px) from lg up. */
const ICON_BUTTON_CLASS = cn(
  'touch-expand h-10 w-10 lg:h-11 lg:w-11 !rounded-full p-0 text-muted hover:bg-surface hover:text-navy',
  '[&_svg]:h-[18px] [&_svg]:w-[18px] lg:[&_svg]:h-5 lg:[&_svg]:w-5',
  HEADER_CHIP,
  HEADER_CHIP_HOVER,
);

const ROLE_LABEL: Record<string, string> = {
  learner: 'Learner',
  expert: 'Tutor',
  admin: 'Admin',
};

function matchesPathPrefix(pathname: string, prefix: string): boolean {
  const normalizedPrefix = prefix !== '/' && prefix.endsWith('/') ? prefix.slice(0, -1) : prefix;
  return pathname === normalizedPrefix || pathname.startsWith(`${normalizedPrefix}/`);
}

function getActiveMatchLength(pathname: string, item: NavItem): number {
  if (item.exact) return pathname === item.href ? Number.MAX_SAFE_INTEGER : -1;
  if (item.href === '/') return pathname === '/' ? 1 : -1;

  const prefix = item.matchPrefix ?? item.href;
  return matchesPathPrefix(pathname, prefix) ? prefix.length : -1;
}

function getActiveHref(pathname: string, items: NavItem[]): string | null {
  let activeHref: string | null = null;
  let activeLength = -1;

  for (const item of items) {
    const matchLength = getActiveMatchLength(pathname, item);
    if (matchLength > activeLength) {
      activeHref = item.href;
      activeLength = matchLength;
    }
  }

  return activeHref;
}

export function TopNav({
  pageTitle,
  className,
  actions,
  items = mainNavItems,
  sectionedItems,
  userSummary,
  workspaceRole,
  showBrand = false,
  exitControl,
  onToggleSidebar,
  sidebarCollapsed = false,
  onOpenSearch,
}: TopNavProps) {
  const [mobileMenuOpen, setMobileMenuOpen] = useState(false);
  const [updateOpen, setUpdateOpen] = useState(false);
  const { blocked: appVersionBlocked } = useAppVersionGate();
  const pathname = usePathname() ?? '/';
  // Close the menu when the route changes under a shell that stays mounted
  // (admin/expert today; the Android back button only calls history.back()).
  // Adjusted during render rather than in an effect.
  const [openedAt, setOpenedAt] = useState(pathname);
  if (openedAt !== pathname) {
    setOpenedAt(pathname);
    setMobileMenuOpen(false);
  }
  const router = useRouter();
  const reducedMotion = prefersReducedMotion(useReducedMotionConfig());
  const displayName = userSummary?.displayName?.trim() || 'User';
  const initials = displayName.split(' ').map((part) => part[0]).join('').slice(0, 2).toUpperCase();
  const authContext = useContext(AuthContext);
  const signOut = authContext?.signOut;
  const shouldFilterFeatures = workspaceRole === 'learner';
  const sectionFeatureKeys = useMemo(
    () => collectFeatureFlagKeys(sectionedItems?.flatMap((section) => section.items) ?? []),
    [sectionedItems],
  );
  const learnerFeatureFlags = useFeatureFlagMap(sectionFeatureKeys, shouldFilterFeatures && Boolean(sectionedItems?.length));
  const placementAccess = usePlacementAccess(shouldFilterFeatures && Boolean(sectionedItems?.length));
  const visibleSectionedItems = useMemo(
    () =>
      sectionedItems
        ?.map((section) => ({
          ...section,
          items: section.items.filter(
            (item) =>
              isFeatureFlaggedItemVisible(item, learnerFeatureFlags, shouldFilterFeatures)
              && (item.href !== PLACEMENT_NAV_HREF || !shouldFilterFeatures || placementAccess),
          ),
        }))
        .filter((section) => section.items.length > 0),
    [learnerFeatureFlags, placementAccess, sectionedItems, shouldFilterFeatures],
  );
  const sectionedActiveHref = useMemo(
    () => getActiveHref(pathname, visibleSectionedItems?.flatMap((section) => section.items) ?? []),
    [pathname, visibleSectionedItems],
  );
  const flatActiveHref = useMemo(() => getActiveHref(pathname, items), [items, pathname]);
  const hasSectionedMenu = Boolean(sectionedItems?.length);
  const pathnameLower = pathname.toLowerCase();
  const isPrivilegedPath = pathnameLower.startsWith('/expert') || pathnameLower.startsWith('/admin');
  const showStreakBadges = workspaceRole === 'learner' && !isPrivilegedPath;

  const menuMotionProps = reducedMotion
    ? {
        initial: false,
        animate: { opacity: 1 },
        exit: { opacity: 0 },
        transition: getSurfaceTransition('state', true),
      }
    : {
        initial: { opacity: 0, x: -20, scale: 0.99 },
        animate: { opacity: 1, x: 0, scale: 1 },
        exit: { opacity: 0, x: -20, scale: 0.99 },
        transition: getSurfaceTransition('overlay', false),
      };
  const overlayMotionProps = reducedMotion
    ? { initial: false, animate: { opacity: 1 }, exit: { opacity: 0 }, transition: getSurfaceTransition('state', true) }
    : { initial: { opacity: 0 }, animate: { opacity: 1 }, exit: { opacity: 0 }, transition: getSurfaceTransition('state', false) };
  const itemMotionProps = getSurfaceMotion('item', reducedMotion);
  const presenceMode = getMotionPresenceMode(reducedMotion);

  const closeMobileMenu = () => {
    setMobileMenuOpen(false);
  };
  // Same dialog behaviour as Modal/Drawer: Escape closes, Tab stays inside, focus moves
  // in on open and back to the menu button after it closes.
  const mobileMenuRef = useRef<HTMLDivElement>(null);
  const handleMobileMenuExitComplete = useOverlayLifecycle(mobileMenuOpen, closeMobileMenu, mobileMenuRef);

  const handleMobileItemClick = () => {
    void triggerImpactHaptic('LIGHT');
    closeMobileMenu();
  };

  const handleSignOut = async () => {
    if (!signOut) {
      closeMobileMenu();
      return;
    }

    void triggerImpactHaptic('MEDIUM');

    try {
      await signOut();
      closeMobileMenu();
      router.push('/sign-in');
    } catch {
      closeMobileMenu();
    }
  };

  return (
    <>
      <motion.header
        className={cn(
          // Safe-area padding lives ONLY on this outer element, which has no
          // fixed height — it grows to fit (inset + content row) instead of a
          // fixed height that the inset would eat into. That's what previously
          // squeezed/misaligned the icon row whenever the inset was non-zero:
          // a fixed h-14/h-11 combined with padding-top from the same box.
          // The surface/border/background stay here so the header's color
          // still extends up behind the status bar on edge-to-edge devices.
          'sticky top-0 z-30 shrink-0 border-b bg-surface safe-area-inset-top',
          showBrand ? 'border-border' : 'glass-panel border-border/60',
          className,
        )}
        layout={!reducedMotion}
        transition={reducedMotion ? { duration: 0 } : { type: 'spring', stiffness: 380, damping: 32, mass: 0.9 }}
      >
        {/* Content row: fixed height, always fully available for centering the
            hamburger/logo/actions/avatar on the same vertical centerline,
            regardless of how tall the safe-area padding above it is. */}
        <div
          className={cn(
            'flex items-center gap-3 ps-[max(0.75rem,var(--safe-area-inset-left))] pe-[max(0.75rem,var(--safe-area-inset-right))] lg:px-5',
            showBrand ? 'h-14 lg:h-24' : 'h-11 justify-between lg:h-12 lg:px-6',
          )}
        >
          <div className={cn('flex items-center gap-2.5', showBrand && 'shrink-0')}>
            <button
              className={cn('pressable -ml-1 inline-flex items-center justify-center lg:hidden', ICON_BUTTON_CLASS)}
              onClick={() => {
                void triggerImpactHaptic('LIGHT');
                setMobileMenuOpen((current) => !current);
              }}
              aria-label={mobileMenuOpen ? 'Close menu' : 'Open menu'}
              aria-expanded={mobileMenuOpen}
              aria-controls="mobile-menu"
            >
              {mobileMenuOpen ? <X className="w-5 h-5" aria-hidden="true" /> : <Menu className="w-5 h-5" aria-hidden="true" />}
            </button>

            {onToggleSidebar ? (
              <button
                type="button"
                className="pressable -ml-1 hidden rounded-xl p-2 text-muted transition-colors hover:bg-background-light hover:text-navy lg:inline-flex"
                onClick={() => {
                  void triggerImpactHaptic('LIGHT');
                  onToggleSidebar();
                }}
                aria-label={sidebarCollapsed ? 'Show navigation' : 'Hide navigation'}
                aria-expanded={!sidebarCollapsed}
              >
                <Menu className="h-6 w-6" aria-hidden="true" />
              </button>
            ) : null}

            {exitControl}

            {showBrand ? (
              <Link
                href="/"
                prefetch={false}
                className="flex items-center transition-opacity hover:opacity-90"
                aria-label="OET with Dr Ahmed Hesham home"
                onClick={() => { void triggerImpactHaptic('LIGHT'); }}
              >
                <Image
                  src="/brand/oet-with-dr-hesham-logo.png"
                  alt="OET with Dr Ahmed Hesham"
                  width={1200}
                  height={600}
                  unoptimized
                  priority
                  className="h-[3.25rem] w-auto object-contain lg:h-[5.5rem]"
                />
              </Link>
            ) : null}

            <AnimatePresence mode="wait" initial={false}>
              {pageTitle && !showBrand && (
                <motion.div
                  key={pageTitle}
                  className="hidden items-center gap-2 sm:flex"
                  {...getSurfaceMotion('state', reducedMotion)}
                >
                  <span className="text-muted/40" aria-hidden="true">/</span>
                  <span className="text-sm font-semibold text-navy">{pageTitle}</span>
                </motion.div>
              )}
            </AnimatePresence>
          </div>

          {showBrand && onOpenSearch ? (
            <div className="hidden min-w-0 flex-1 justify-center px-4 md:flex lg:px-8">
              <SearchTrigger className="max-w-2xl" onClick={onOpenSearch} />
            </div>
          ) : null}

          <motion.div
            className={cn('ml-auto flex items-center justify-end gap-1.5 sm:gap-2', showBrand ? 'shrink-0' : 'flex-wrap gap-1')}
            layout={!reducedMotion}
          >
            {actions}
            {showStreakBadges && <LearnerStreakBadges className="hidden sm:flex" />}
            {showBrand ? (
              <>
                {/* Bell then theme, matching the reference header order. The tour
                    launcher moves into the account menu to keep the bar clean. */}
                <NotificationCenter triggerClassName={ICON_BUTTON_CLASS} />
                <ThemeToggle className={ICON_BUTTON_CLASS} />
                <ProfileMenu
                  displayName={displayName}
                  avatarUrl={authContext?.user?.avatarUrl}
                  email={userSummary?.email ?? ''}
                  roleLabel={ROLE_LABEL[workspaceRole ?? 'learner'] ?? 'Learner'}
                  settingsHref={getWorkspaceSettingsHref(workspaceRole)}
                  onSignOut={signOut ? () => { void handleSignOut(); } : undefined}
                  workspaceRole={workspaceRole}
                />
              </>
            ) : (
              <>
                {onOpenSearch ? <SearchTrigger variant="icon" onClick={onOpenSearch} /> : null}
                <TourLauncher workspaceRole={workspaceRole} />
                <ThemeToggle />
                <NotificationCenter />
                <div className="flex h-7 w-7 items-center justify-center rounded-full bg-primary/10 text-2xs font-bold text-primary ring-1 ring-primary/10 lg:h-9 lg:w-9 lg:text-sm">
                  {initials}
                </div>
              </>
            )}
          </motion.div>
        </div>
      </motion.header>

      <AnimatePresence mode={presenceMode} onExitComplete={handleMobileMenuExitComplete}>
        {mobileMenuOpen && (
          // Drawer layer: above the bottom nav and the Sami launcher (both z-40), so the open menu
          // is never cut off or covered by them.
          <div ref={mobileMenuRef} className="lg:hidden fixed inset-0 z-[var(--z-drawer)]" role="dialog" aria-modal="true" aria-label="Menu">
            {/* Pointer-only backdrop: keyboard and screen-reader users close with Escape or the Close button. */}
            <motion.button
              type="button"
              tabIndex={-1}
              aria-hidden="true"
              className="absolute inset-0 bg-black/40"
              onClick={() => {
                void triggerImpactHaptic('LIGHT');
                closeMobileMenu();
              }}
              {...overlayMotionProps}
            />
            <motion.nav
              id="mobile-menu"
              aria-label="Mobile menu"
              className={cn(
                // Starts 0.5rem below the real header row (3.5rem learner / 2.75rem staff) + the status-bar inset,
                // and stops 0.5rem above the home indicator.
                'bottom-bar-surface absolute left-[max(0.75rem,var(--safe-area-inset-left))] right-[max(0.75rem,var(--safe-area-inset-right))] overflow-hidden rounded-surface border border-border/60 shadow-lg',
                showBrand
                  ? 'top-[calc(4rem+var(--safe-area-inset-top))] max-h-[calc(var(--app-viewport-height,100dvh)-4.5rem-var(--safe-area-inset-top)-var(--safe-area-inset-bottom))]'
                  : 'top-[calc(3.25rem+var(--safe-area-inset-top))] max-h-[calc(var(--app-viewport-height,100dvh)-3.75rem-var(--safe-area-inset-top)-var(--safe-area-inset-bottom))]',
              )}
              {...menuMotionProps}
            >
              <div className="flex max-h-[inherit] flex-col">
                <div className="flex items-center justify-between border-b border-border/60 py-2 pe-2 ps-4">
                  <p className="eyebrow text-muted">Navigation</p>
                  <button
                    type="button"
                    onClick={handleMobileItemClick}
                    className="touch-target inline-flex items-center justify-center rounded-xl text-muted transition-colors hover:bg-background-light hover:text-navy focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
                    aria-label="Close menu"
                  >
                    <X className="h-5 w-5" aria-hidden="true" />
                  </button>
                </div>

                <div className="flex-1 overflow-y-auto px-3 py-3">
                  {/* Below md the learner header has no room for a search control
                      (360px with a page action is already full), so it lives here. */}
                  {showBrand && onOpenSearch ? (
                    <SearchTrigger
                      className="mb-3 md:hidden"
                      onClick={() => {
                        closeMobileMenu();
                        onOpenSearch();
                      }}
                    />
                  ) : null}
                  {hasSectionedMenu ? (
                    <div className="space-y-4">
                      {visibleSectionedItems?.map((section) => (
                        <div key={section.label}>
                          <div className="mb-2 px-2 eyebrow text-muted">{section.label}</div>
                          <ul className="flex flex-col gap-1">
                            {section.items.map((item, itemIndex) => {
                              const active = sectionedActiveHref === item.href;
                              return (
                                <motion.li
                                  key={`${section.label}:${item.href}`}
                                  {...itemMotionProps}
                                  transition={{
                                    ...itemMotionProps.transition,
                                    delay: getMotionDelay(itemIndex, reducedMotion),
                                  }}
                                >
                                  <Link
                                    href={item.href}
                                    prefetch={false}
                                    onClick={handleMobileItemClick}
                                    className={cn(
                                      'pressable flex items-center gap-2.5 rounded-xl px-3 py-2.5 text-sm font-semibold',
                                      active ? 'bg-primary/12 text-primary-dark ring-1 ring-primary/15 dark:text-primary' : 'text-muted hover-primary',
                                    )}
                                    aria-current={active ? 'page' : undefined}
                                  >
                                    {item.icon}
                                    {item.sidebarLabel ?? item.label}
                                    {item.statusLabel ? <NavStatusPill label={item.statusLabel} className="ml-auto" /> : null}
                                  </Link>
                                </motion.li>
                              );
                            })}
                          </ul>
                        </div>
                      ))}

                      <div className="border-t border-border/60 pt-4">
                        <div className="mb-2 px-2 eyebrow text-muted">Quick links</div>
                        <div className="grid grid-cols-2 gap-2">
                          <Link
                            href={getWorkspaceSettingsHref(workspaceRole)}
                            prefetch={false}
                            onClick={handleMobileItemClick}
                            className="pressable flex items-center gap-2 rounded-xl border border-border/60 bg-surface/95 px-3 py-2 text-sm font-semibold text-navy shadow-sm hover-primary"
                          >
                            <Settings className="h-4 w-4" aria-hidden="true" />
                            Settings
                          </Link>
                          <a
                            href={buildSupportMailto(userSummary?.email ?? undefined)}
                            onClick={handleMobileItemClick}
                            className="pressable flex items-center gap-2 rounded-xl border border-border/60 bg-surface/95 px-3 py-2 text-sm font-semibold text-navy shadow-sm hover-primary"
                          >
                            <HelpCircle className="h-4 w-4" aria-hidden="true" />
                            Help & Support
                          </a>
                        </div>
                      </div>
                    </div>
                  ) : (
                    <ul className="flex flex-col gap-1">
                      {items.map((item, index) => {
                        const active = flatActiveHref === item.href;
                        return (
                          <motion.li
                            key={`${index}:${item.href}`}
                            {...itemMotionProps}
                            transition={{
                              ...itemMotionProps.transition,
                              delay: getMotionDelay(index, reducedMotion),
                            }}
                          >
                            <Link
                              href={item.href}
                              prefetch={false}
                              onClick={handleMobileItemClick}
                              className={cn(
                                'pressable flex items-center gap-2.5 rounded-xl px-3 py-2.5 text-sm font-semibold',
                                active ? 'bg-primary/12 text-primary-dark ring-1 ring-primary/15 dark:text-primary' : 'text-muted hover-primary',
                              )}
                              aria-current={active ? 'page' : undefined}
                            >
                              {item.icon}
                              {item.label}
                              {item.statusLabel ? <NavStatusPill label={item.statusLabel} className="ml-auto" /> : null}
                            </Link>
                          </motion.li>
                        );
                      })}
                    </ul>
                  )}

                  {/* Below lg the native shells' floating quick-access handle is
                      hidden (it covered page content), so its actions live here. */}
                  {getAppRuntimeKind() !== 'web' && !appVersionBlocked ? (
                    <div className="mt-4 grid grid-cols-2 gap-2 border-t border-border/60 pt-4">
                      <button
                        type="button"
                        data-testid="mobile-menu-reload-app"
                        onClick={() => {
                          closeMobileMenu();
                          void hardReload();
                        }}
                        className="pressable flex items-center gap-2 rounded-xl border border-border/60 bg-surface/95 px-3 py-2 text-sm font-semibold text-navy shadow-sm hover-primary"
                      >
                        <RefreshCw className="h-4 w-4" aria-hidden="true" />
                        Reload app
                      </button>
                      <button
                        type="button"
                        data-testid="mobile-menu-check-updates"
                        onClick={() => {
                          closeMobileMenu();
                          setUpdateOpen(true);
                        }}
                        className="pressable flex items-center gap-2 rounded-xl border border-border/60 bg-surface/95 px-3 py-2 text-sm font-semibold text-navy shadow-sm hover-primary"
                      >
                        <ArrowDownToLine className="h-4 w-4" aria-hidden="true" />
                        Check for updates
                      </button>
                    </div>
                  ) : null}

                  {signOut && (
                    <div className={cn('pt-4', hasSectionedMenu && 'mt-4 border-t border-border/60')}>
                      <button
                        type="button"
                        onClick={() => {
                          void handleSignOut();
                        }}
                        className="pressable flex w-full items-center justify-center gap-2 rounded-xl border border-border/60 bg-surface/95 px-3 py-2 text-sm font-semibold text-navy shadow-sm hover-primary"
                      >
                        <LogOut className="h-4 w-4" aria-hidden="true" />
                        Sign out
                      </button>
                    </div>
                  )}
                </div>
              </div>
            </motion.nav>
          </div>
        )}
      </AnimatePresence>

      {updateOpen ? <UpdateDialog open onClose={() => setUpdateOpen(false)} /> : null}
    </>
  );
}
