'use client';

import { cn } from '@/lib/utils';
import Image from 'next/image';
import Link from 'next/link';
import { usePathname, useRouter } from 'next/navigation';
import { useAuth } from '@/contexts/auth-context';
import { triggerImpactHaptic } from '@/lib/mobile/haptics';
import { useMemo } from 'react';
import { motion, useReducedMotionConfig } from 'motion/react';
import { getSharedLayoutId, getSurfaceMotion, motionTokens, prefersReducedMotion } from '@/lib/motion';
import type { UserRole } from '@/lib/types/auth';
import { useLearnerNavVisibility } from '@/hooks/use-learner-nav-visibility';
import { PLACEMENT_NAV_HREF } from '@/hooks/use-placement-access';
import {
  ClipboardCheck,
  ClipboardList,
  LayoutDashboard,
  FilePenLine,
  Mic,
  BookOpen,
  Headphones,
  TrendingUp,
  Target,
  History,
  CreditCard,
  Settings,
  CalendarCheck,
  LogOut,
  HelpCircle,
  Brain,
  Video,
  Presentation,
  Lightbulb,
  BookMarked,
  MessageSquare,
  AlertTriangle,
  FolderOpen,
  Package,
} from 'lucide-react';

export interface NavItem {
  href: string;
  label: string;
  icon: React.ReactNode;
  matchPrefix?: string;
  exact?: boolean;
  featureFlag?: string;
  /**
   * Override shown only in the side menu (desktop sidebar + mobile hamburger
   * drawer) — e.g. "Reading Practice" instead of "Reading" — so the exam-practice
   * areas read as distinct from Course Materials without touching the bottom nav,
   * which always renders `label` and never this field.
   */
  sidebarLabel?: string;
  /** Short label for the mobile bottom nav, where ~6 items share a phone width. Falls back to `label`. */
  mobileLabel?: string;
  /**
   * Canonical PascalCase module key (see hooks/use-enabled-modules MODULE_KEYS). When set, the item
   * is hidden for learners whose plan has that admin-togglable module disabled. Fail-open otherwise.
   */
  moduleKey?: string;
  /**
   * Live operational count rendered as a pill beside the label (hidden when
   * 0/undefined). Only honoured by `NavSection` — the collapsed rail and the
   * mobile bottom nav intentionally stay badge-free.
   */
  badge?: number;
  /** When set, overrides path matching (the admin menu resolves its section once from the route registry). */
  active?: boolean;
  /** Extra words the Ctrl/⌘K palette matches on; never rendered. */
  keywords?: string;
  /**
   * Short status pill beside the label (e.g. "Coming Soon"), shown on the desktop rail, the side menu and the mobile
   * NAVIGATION sheet. The bottom nav shows a dot plus the status in the link name. The learner shell drops it once the
   * area is released.
   */
  statusLabel?: string;
}

export interface NavGroup {
  label: string;
  items: NavItem[];
}

export interface ShellUserSummary {
  displayName?: string | null;
  email?: string | null;
}

// Admins have their own settings surface (/admin/settings, "Runtime Settings")
// inside the admin shell — routing them through the learner default here would
// bounce them out of the admin panel into the student-facing /settings page.
export function getWorkspaceSettingsHref(role?: UserRole | null): string {
  if (role === 'expert') return '/expert/settings';
  if (role === 'admin') return '/admin/settings';
  return '/settings';
}

// Where an exit from a distraction-free screen lands. Learners live on `/`
// (the dashboard, also aliased at `/dashboard`), staff on their own workspace
// index — never the learner home, which would bounce a tutor out of /expert.
export function getWorkspaceHomeHref(role?: UserRole | null): string {
  if (role === 'expert') return '/expert';
  if (role === 'admin') return '/admin';
  return '/';
}

export const mainNavItems: NavItem[] = [
  { href: '/', label: 'Dashboard', icon: <LayoutDashboard className="w-5 h-5" />, matchPrefix: '/' },
  { href: '/study-plan', label: 'Study Plan', icon: <CalendarCheck className="w-5 h-5" />, matchPrefix: '/study-plan' },
  { href: '/writing', label: 'Writing', icon: <FilePenLine className="w-5 h-5" />, matchPrefix: '/writing' },
  { href: '/speaking', label: 'Speaking', icon: <Mic className="w-5 h-5" />, matchPrefix: '/speaking' },
  { href: '/reading', label: 'Reading', icon: <BookOpen className="w-5 h-5" />, matchPrefix: '/reading' },
  { href: '/listening', label: 'Listening', icon: <Headphones className="w-5 h-5" />, matchPrefix: '/listening' },
  { href: '/mock-exams', label: 'Mock Exams', mobileLabel: 'Mocks', icon: <ClipboardList className="w-5 h-5" />, matchPrefix: '/mock-exams', statusLabel: 'Coming Soon' },
  { href: '/materials', label: 'Materials', icon: <FolderOpen className="w-5 h-5" />, matchPrefix: '/materials' },
  { href: '/readiness', label: 'Readiness', icon: <Target className="w-5 h-5" />, matchPrefix: '/readiness' },
  { href: '/progress', label: 'Progress', icon: <TrendingUp className="w-5 h-5" />, matchPrefix: '/progress' },
  { href: '/subscriptions', label: 'Subscriptions & Packages', icon: <Package className="w-5 h-5" />, matchPrefix: '/subscriptions' },
  { href: '/billing', label: 'Billing', icon: <CreditCard className="w-5 h-5" />, matchPrefix: '/billing' },
  { href: '/submissions', label: 'History', icon: <History className="w-5 h-5" />, matchPrefix: '/submissions' },
  { href: '/escalations', label: 'Escalations', icon: <AlertTriangle className="w-5 h-5" />, matchPrefix: '/escalations' },
];

// Learner workspace nav keeps the core practice modules plus Recalls,
// Progress, and Billing. Speaking is surfaced here as a primary learner
// module. My Study Plan and the Free English Placement Test are in the side
// menu (owner brief 21 Oct 2026); the more operational surfaces (Readiness,
// History, Escalations) remain addressable by URL and visible to admins/tutors
// via `mainNavItems`, but stay out of the learner workspace nav.
//
// Cross-platform parity rule (13 Sep 2026 addendum): Recalls, Course
// Materials and Videos are PRIMARY learner areas — they carry no moduleKey /
// featureFlag here, so the navigation itself can never disappear because of
// entitlement hydration, a failed flag fetch, stale cache, or
// platform-specific gating. Permissions are enforced inside each area; the
// nav link always renders.
export const learnerMainNavItems: NavItem[] = [
  { href: '/', label: 'Dashboard', mobileLabel: 'Home', icon: <LayoutDashboard className="w-5 h-5" />, matchPrefix: '/' },
  // Free General English placement test, second in the side menu (owner brief 21 Oct 2026: it left the dashboard). Shown only
  // when the learner can actually open it (flag on + inside any active beta) — see usePlacementAccess. It is NOT one of the
  // bottom-nav items (learnerMobileNavItems picks its own seven).
  { href: PLACEMENT_NAV_HREF, label: 'Placement Test', sidebarLabel: 'Free English Placement Test', icon: <ClipboardCheck className="w-5 h-5" />, matchPrefix: PLACEMENT_NAV_HREF },
  { href: '/study-plan', label: 'Study Plan', sidebarLabel: 'My Study Plan', icon: <CalendarCheck className="w-5 h-5" />, matchPrefix: '/study-plan' },
  { href: '/listening', label: 'Listening', mobileLabel: 'Listen', sidebarLabel: 'Listening Practice', icon: <Headphones className="w-5 h-5" />, matchPrefix: '/listening' },
  { href: '/reading', label: 'Reading', mobileLabel: 'Read', sidebarLabel: 'Reading Practice', icon: <BookOpen className="w-5 h-5" />, matchPrefix: '/reading' },
  { href: '/writing', label: 'Writing', mobileLabel: 'Write', sidebarLabel: 'Writing Practice', icon: <FilePenLine className="w-5 h-5" />, matchPrefix: '/writing' },
  { href: '/speaking', label: 'Speaking', mobileLabel: 'Speak', sidebarLabel: 'Speaking Practice', icon: <Mic className="w-5 h-5" />, matchPrefix: '/speaking' },
  // Owner addendum v1.2 (8 Dec 2026): the legacy "Mocks" entry is gone from every learner menu (its old links still work, see
  // app/(learner)/mocks/page.tsx). Mock Exams (the Mock Examination Centre) sits after Speaking Practice and Tutor Book after
  // Recalls, both marked Coming Soon until released (useLearnerNavComingSoon drops the pill).
  { href: '/mock-exams', label: 'Mock Exams', mobileLabel: 'Mocks', icon: <ClipboardList className="w-5 h-5" />, matchPrefix: '/mock-exams', statusLabel: 'Coming Soon', keywords: 'full mock exam centre' },
  { href: '/recalls', label: 'Recalls', icon: <Brain className="w-5 h-5" />, matchPrefix: '/recalls' },
  { href: '/tutor-book', label: 'Tutor Book', icon: <BookMarked className="w-5 h-5" />, matchPrefix: '/tutor-book', statusLabel: 'Coming Soon', keywords: 'tutorbook digital edition paper book' },
  { href: '/materials', label: 'Materials', sidebarLabel: 'Course Materials', icon: <FolderOpen className="w-5 h-5" />, matchPrefix: '/materials' },
  { href: '/videos', label: 'Videos', icon: <Video className="w-5 h-5" />, matchPrefix: '/videos' },
  // Webinars (owner brief 21 Nov 2026): upcoming and past webinars plus the candidate's own registrations and Join button.
  { href: '/my-webinars', label: 'Webinars', icon: <Presentation className="w-5 h-5" />, matchPrefix: '/my-webinars' },
  { href: '/progress', label: 'Progress', icon: <TrendingUp className="w-5 h-5" />, matchPrefix: '/progress' },
  { href: '/submissions', label: 'History', icon: <History className="w-5 h-5" />, matchPrefix: '/submissions' },
  { href: '/subscriptions', label: 'Subscriptions & Packages', icon: <Package className="w-5 h-5" />, matchPrefix: '/subscriptions' },
  { href: '/billing', label: 'Billing', icon: <CreditCard className="w-5 h-5" />, matchPrefix: '/billing' },
];

export const learnNavItems: NavItem[] = [
  { href: '/grammar', label: 'Grammar', icon: <BookMarked className="w-5 h-5" />, matchPrefix: '/grammar' },
  { href: '/classes', label: 'Live Classes', icon: <CalendarCheck className="w-5 h-5" />, matchPrefix: '/classes' },
  { href: '/videos', label: 'Video Library', icon: <Video className="w-5 h-5" />, matchPrefix: '/videos', featureFlag: 'video_library' },
  { href: '/strategies', label: 'Strategies', icon: <Lightbulb className="w-5 h-5" />, matchPrefix: '/strategies', featureFlag: 'strategy_guides' },
  // Per PRD Phase 2 §2 the dedicated /pronunciation tab is removed and the
  // pronunciation engine is merged into Recalls — clicking a recall word plays
  // the audio (gated behind an active subscription server-side).
  { href: '/recalls', label: 'Recalls', icon: <Brain className="w-5 h-5" />, matchPrefix: '/recalls' },
  { href: '/conversation', label: 'AI Conversation', icon: <MessageSquare className="w-5 h-5" />, matchPrefix: '/conversation' },
];

export const mobileNavItems: NavItem[] = [
  mainNavItems[0], // Dashboard
  mainNavItems[1], // Study Plan
  mainNavItems[2], // Writing
  mainNavItems[3], // Speaking
  mainNavItems[4], // Reading
  mainNavItems[5], // Listening
  mainNavItems[6], // Mock Exams
];

// Curated 7-item learner bottom-nav (fits grid-cols-7 without overflow).
// Videos takes the 7th slot (mobile is a primary Video Library surface);
// Materials, Progress and Billing remain
// reachable via the desktop sidebar and Settings page.
// Looked up by href, not array position, so adding a sidebar item can never
// silently re-point a bottom-nav slot.
const learnerNavItemByHref = (href: string): NavItem => {
  const item = learnerMainNavItems.find((candidate) => candidate.href === href);
  if (!item) throw new Error(`learnerMainNavItems is missing ${href}`);
  return item;
};

export const learnerMobileNavItems: NavItem[] = [
  learnerNavItemByHref('/'),
  learnerNavItemByHref('/listening'),
  learnerNavItemByHref('/reading'),
  learnerNavItemByHref('/writing'),
  learnerNavItemByHref('/speaking'),
  learnerNavItemByHref('/mock-exams'),
  learnerNavItemByHref('/videos'),
];

export function isActive(pathname: string | null, item: NavItem): boolean {
  if (!pathname) return false;
  if (item.active !== undefined) return item.active;
  if (item.exact) return pathname === item.href;
  if (item.href === '/') return pathname === '/';
  return pathname.startsWith(item.matchPrefix ?? item.href);
}

function getActiveItemHref(pathname: string | null, items: NavItem[]): string | null {
  const activeItems = items.filter((item) => isActive(pathname, item));
  if (activeItems.length === 0) return null;

  return [...activeItems].sort((firstItem, secondItem) => {
    const firstPrefix = firstItem.matchPrefix ?? firstItem.href;
    const secondPrefix = secondItem.matchPrefix ?? secondItem.href;
    return secondPrefix.length - firstPrefix.length;
  })[0].href;
}

/** The "Coming Soon" style pill of a nav item that is not released yet. */
export function NavStatusPill({ label, compact = false, className }: { label: string; compact?: boolean; className?: string }) {
  return (
    <span
      className={cn(
        'inline-flex items-center rounded-full bg-primary/10 font-bold uppercase tracking-wide text-primary dark:text-violet-300',
        compact ? 'px-1.5 py-px text-3xs leading-tight' : 'px-2 py-0.5 text-3xs',
        className,
      )}
    >
      {label}
    </span>
  );
}

/**
 * Vertical icon-over-label rail used by the learner workspace. The label sits
 * under the glyph and the active item carries a right-edge marker, matching the
 * reference navigation.
 */
function NavRail({
  items,
  pathname,
  reducedMotion,
}: {
  items: NavItem[];
  pathname: string | null;
  reducedMotion: boolean;
}) {
  const activeHref = getActiveItemHref(pathname, items);

  return (
    <ul className="flex flex-col gap-0.5">
      {items.map((item, index) => {
        const active = item.href === activeHref;
        return (
          <li key={`rail:${index}:${item.href}`}>
            <Link
              href={item.href}
              prefetch={false}
              onClick={() => { void triggerImpactHaptic('LIGHT'); }}
              aria-current={active ? 'page' : undefined}
              className={cn(
                'group relative flex flex-col items-center gap-1.5 rounded-xl px-1 py-2.5 text-center',
                'focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-1',
                active
                  ? 'bg-primary/[0.08] text-primary dark:text-violet-300'
                  : 'text-muted hover:bg-background-light hover:text-navy',
              )}
            >
              {active ? (
                <span
                  aria-hidden="true"
                  className="absolute inset-y-1.5 -right-px w-[3px] rounded-full bg-primary"
                />
              ) : null}
              <span className="flex items-center justify-center [&_svg]:h-[22px] [&_svg]:w-[22px]">
                {item.icon}
              </span>
              {/* Full agreed names on the desktop rail (13 Sep 2026 addendum):
                  "Listening Practice" etc. — sidebarLabel wraps to two lines
                  here; the compact bottom nav keeps the short `label`. */}
              <span className="w-full px-0.5 text-2xs font-medium leading-tight">{item.sidebarLabel ?? item.label}</span>
              {item.statusLabel ? <NavStatusPill label={item.statusLabel} compact /> : null}
            </Link>
          </li>
        );
      })}
    </ul>
  );
}

function NavSection({
  label,
  items,
  pathname,
  reducedMotion,
}: {
  label: string;
  items: NavItem[];
  pathname: string | null;
  reducedMotion: boolean;
}) {
  const activeHref = getActiveItemHref(pathname, items);

  return (
    <motion.div className="mb-4" layout={!reducedMotion}>
      {label ? <div className="mb-2 px-2 eyebrow text-muted">{label}</div> : null}
      <motion.ul className="flex flex-col gap-1" layout={!reducedMotion}>
        {items.map((item, index) => {
          const active = item.href === activeHref;
          return (
            <motion.li key={`${label}:${index}:${item.href}`} layout={!reducedMotion}>
              <Link
                href={item.href}
                prefetch={false}
                onClick={() => {
                  void triggerImpactHaptic('LIGHT');
                }}
                className={cn(
                  'pressable group relative flex items-center gap-3 overflow-hidden rounded-2xl px-4 py-2.5 text-sm font-semibold',
                  'focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2',
                  active ? 'text-primary-dark dark:text-primary' : 'text-muted hover-primary',
                )}
                aria-current={active ? 'page' : undefined}
              >
                {active && (
                  <motion.span
                    aria-hidden="true"
                    className="absolute inset-0 rounded-2xl bg-primary/12 ring-1 ring-primary/15"
                    layoutId={reducedMotion ? undefined : getSharedLayoutId('sidebar-nav-active', 'pill')}
                    transition={reducedMotion ? { duration: motionTokens.duration.instant } : motionTokens.spring.layout}
                  />
                )}
                <span className={cn('relative z-10 flex items-center justify-center', active ? 'text-primary-dark dark:text-primary' : 'text-muted group-hover:text-primary-dark dark:group-hover:text-primary')}>
                  {item.icon}
                </span>
                <span className="relative z-10">{item.sidebarLabel ?? item.label}</span>
                {item.statusLabel ? <NavStatusPill label={item.statusLabel} className="relative z-10 ml-auto" /> : null}
                {typeof item.badge === 'number' && item.badge > 0 && (
                  <span className="relative z-10 ml-auto inline-flex min-w-[20px] items-center justify-center rounded-full bg-warning-strong px-1.5 py-0.5 text-3xs font-bold tabular-nums text-white shadow-sm dark:bg-amber-700">
                    {item.badge > 99 ? '99+' : item.badge}
                  </span>
                )}
              </Link>
            </motion.li>
          );
        })}
      </motion.ul>
    </motion.div>
  );
}

/* ─── Desktop Sidebar ─── */
export function Sidebar({
  className,
  items,
  groups,
  userSummary,
  workspaceRole,
  hideBrand = false,
}: {
  className?: string;
  items?: NavItem[];
  groups?: NavGroup[];
  userSummary?: ShellUserSummary;
  workspaceRole?: UserRole;
  /** The learner shell renders a full-width header that already carries the
   *  brand lockup, so the sidebar drops its own logo block and fills the row. */
  hideBrand?: boolean;
}) {
  const pathname = usePathname();
  const router = useRouter();
  const { user, signOut } = useAuth();
  const reducedMotion = prefersReducedMotion(useReducedMotionConfig());
  const activeWorkspaceRole = workspaceRole ?? user?.role;
  const isPrivilegedPath = pathname?.startsWith('/expert') || pathname?.startsWith('/admin');
  const isLearnerWorkspace = activeWorkspaceRole === 'learner' && !isPrivilegedPath;
  // Default the nav list based on workspace: learners get the trimmed 7-item
  // list per the 2026-05-27 OET sample-test alignment; admins/tutors keep the
  // full 12-item operational list.
  const resolvedItems = items ?? (isLearnerWorkspace ? learnerMainNavItems : mainNavItems);
  const workspaceLabel =
    activeWorkspaceRole === 'expert'
      ? 'Tutor workspace'
      : activeWorkspaceRole === 'admin'
        ? 'Admin workspace'
        : 'Learner workspace';
  const displayName = userSummary?.displayName ?? user?.displayName ?? 'User';
  const initials = displayName.split(' ').map((n) => n[0]).join('').slice(0, 2).toUpperCase();
  const email = userSummary?.email ?? user?.email ?? '';
  const isNavItemVisible = useLearnerNavVisibility([...learnNavItems, ...resolvedItems], isLearnerWorkspace);
  const visibleLearnNavItems = useMemo(() => learnNavItems.filter(isNavItemVisible), [isNavItemVisible]);
  const visibleMainItems = useMemo(() => resolvedItems.filter(isNavItemVisible), [resolvedItems, isNavItemVisible]);

  const handleSignOut = async () => {
    await signOut();
    router.push('/sign-in');
  };

  const userCardBody = (
    <>
      <div className="flex h-10 w-10 shrink-0 items-center justify-center rounded-full bg-primary/10 text-sm font-bold text-primary ring-1 ring-primary/10">
        {initials}
      </div>
      <div className="flex flex-col overflow-hidden">
        <span className="text-sm font-bold text-navy truncate">{displayName}</span>
        <span className="text-xs text-muted truncate">{email}</span>
      </div>
    </>
  );

  const sidebarMotion = getSurfaceMotion('section', reducedMotion);

  return (
    <motion.aside
      className={cn(
        'hidden shrink-0 flex-col overflow-hidden border-r border-border bg-surface lg:flex',
        hideBrand ? 'h-full w-[104px] border-black/[0.06] dark:border-white/[0.08]' : 'sticky top-0 h-screen w-72 border-border/60',
        className,
      )}
      layout={!reducedMotion}
      {...sidebarMotion}
    >
      {hideBrand ? (
        <span className="sr-only">{workspaceLabel}</span>
      ) : (
        <div className="border-b border-border/60 px-2 py-2">
          <Link
            href="/"
            prefetch={false}
            className="flex items-center justify-center text-navy transition-opacity hover:opacity-90"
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
              className="h-auto w-full max-w-[240px] object-contain"
            />
            <span className="sr-only">{workspaceLabel}</span>
          </Link>
        </div>
      )}

      {hideBrand ? (
        <nav className="flex-1 overflow-y-auto px-2 py-3" aria-label="Main navigation" data-tour="workspace-nav">
          <NavRail
            items={[
              ...visibleMainItems,
              {
                href: getWorkspaceSettingsHref(activeWorkspaceRole),
                label: 'Settings',
                icon: <Settings className="h-5 w-5" />,
              },
              {
                href: '/support',
                label: 'Help & Support',
                icon: <HelpCircle className="h-5 w-5" />,
              },
            ]}
            pathname={pathname}
            reducedMotion={reducedMotion}
          />
        </nav>
      ) : (
      <nav className="flex-1 overflow-y-auto px-4 py-5" aria-label="Main navigation" data-tour="workspace-nav">
        {groups && groups.length > 0 ? (
          groups.map((group) => (
            <NavSection
              key={group.label}
              label={group.label}
              items={group.items}
              pathname={pathname}
              reducedMotion={reducedMotion}
            />
          ))
        ) : (
          <NavSection label="Practice" items={visibleMainItems} pathname={pathname} reducedMotion={reducedMotion} />
        )}
        {/* The dedicated "Learn" group (Grammar, Live Classes, Lessons, Strategies,
            AI Conversation) is intentionally hidden from the learner workspace per the
            sample-test-alignment directive — those surfaces remain addressable by URL but
            are off the candidate's primary path. Recalls is promoted to the main Practice
            group. We keep the Learn group available to non-learner workspaces that do NOT
            provide their own custom groups (e.g. the admin panel defines its own nav). */}
        {!isLearnerWorkspace && !(groups && groups.length > 0) ? (
          <NavSection label="Learn" items={visibleLearnNavItems} pathname={pathname} reducedMotion={reducedMotion} />
        ) : null}
      </nav>
      )}

      {hideBrand ? null : (
      <div className="mt-auto border-t border-border/60 bg-white/35 p-4 dark:bg-white/5">
        <ul className="mb-4 flex flex-col gap-1.5">
          <li>
            <Link
              href={getWorkspaceSettingsHref(activeWorkspaceRole)}
              prefetch={false}
              onClick={() => { void triggerImpactHaptic('LIGHT'); }}
              className="pressable flex items-center gap-3 rounded-2xl px-4 py-3 text-sm font-semibold text-muted hover-primary"
            >
              <Settings className="h-4 w-4" aria-hidden="true" />
              Settings
            </Link>
          </li>
          <li>
            <a
              href="mailto:support@oetwithdrhesham.co.uk?subject=Need%20help%20with%20my%20OET%20account&body=Hello%20Support%20Team%2C%0AI%20need%20assistance%20with%20my%20OET%20account."
              onClick={() => { void triggerImpactHaptic('LIGHT'); }}
              className="pressable flex w-full items-center gap-3 rounded-2xl px-4 py-3 text-sm font-semibold text-muted hover-primary"
            >
              <HelpCircle className="h-4 w-4" aria-hidden="true" />
              Help & Support
            </a>
          </li>
        </ul>

        {activeWorkspaceRole === 'admin' ? (
          // Admin: the card is a plain label. A stray click on your own name must never sign you out;
          // admins sign out from the profile menu in the top bar.
          <div className="flex w-full items-center gap-3 rounded-card border border-border/60 bg-surface/90 px-3 py-3 text-left shadow-sm">
            {userCardBody}
          </div>
        ) : (
          <button
            type="button"
            className="pressable flex w-full items-center gap-3 rounded-card border border-border/60 bg-surface/90 px-3 py-3 text-left shadow-sm"
            aria-label={`Sign out (${displayName})`}
            title="Sign out"
            onClick={() => {
              void triggerImpactHaptic('MEDIUM');
              void handleSignOut();
            }}
          >
            {userCardBody}
            <LogOut className="ml-auto h-4 w-4 text-muted" aria-hidden="true" />
          </button>
        )}
      </div>
      )}
    </motion.aside>
  );
}
