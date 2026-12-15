'use client';

import { PrivilegedMfaBanner } from '@/components/auth/privileged-mfa-banner';
import { AdminDashboardShell, type MobileMenuSection } from '@/components/layout';
import type { NavGroup, NavItem } from '@/components/layout/sidebar';
import { AdminVisiblePagesProvider } from '@/components/admin/admin-nav-context';
import { SectionTabs } from '@/components/admin/section-tabs';
import { getAdminPageTitle } from '@/lib/admin-navigation';
import {
  ADMIN_SECTIONS,
  adminSectionLanding,
  resolveAdminPage,
  visibleAdminPages,
} from '@/lib/admin/registry';
import { AdminPermission, canAccessAdminRoute, getAdminRoutePermissions } from '@/lib/admin-permissions';
import { useAuth } from '@/contexts/auth-context';
import { useAdminAlerts } from '@/hooks/use-admin-alerts';
import { useQaCount } from '@/lib/api/owner-qa';
import { useIsOwnerAgentOwner } from '@/lib/owner-agent/owner-flag';
import { Children, isValidElement, cloneElement, useMemo } from 'react';
import { ShieldCheck } from 'lucide-react';
import { usePathname, useSearchParams } from 'next/navigation';

function AdminPermissionDenied({ required }: { required: string[] }) {
  return (
    <section className="mx-auto flex min-h-[50vh] w-full max-w-2xl items-center justify-center px-4 py-12">
      <div className="rounded-admin-lg border border-[var(--admin-danger-tint-strong)] bg-admin-bg-surface p-8 text-center shadow-sm">
        <ShieldCheck className="mx-auto h-10 w-10 text-[var(--admin-danger)]" aria-hidden="true" />
        <h1 className="mt-4 text-xl font-semibold text-admin-fg-strong">Admin permission required</h1>
        <p className="mt-2 text-sm text-admin-fg-muted">
          Your admin role does not include the permission needed to view this workspace.
        </p>
        {required.length > 0 ? (
          <p className="mt-4 rounded-admin-md bg-[var(--admin-danger-tint)] px-4 py-3 text-xs font-medium text-admin-fg-strong">
            Required: {required.join(' or ')}
          </p>
        ) : null}
      </div>
    </section>
  );
}

function AdminPermissionChecking() {
  return (
    <section className="mx-auto flex min-h-[50vh] w-full max-w-sm items-center justify-center px-4 py-12">
      <div className="rounded-admin-lg border border-border bg-surface p-8 text-center shadow-sm">
        <div className="mx-auto h-8 w-8 animate-spin rounded-full border-2 border-primary border-t-transparent" aria-hidden="true" />
        <p className="mt-4 text-sm font-semibold text-navy">Checking admin permissions</p>
      </div>
    </section>
  );
}

function AdminLayoutContent({ children }: { children: React.ReactNode }) {
  const pathname = usePathname();
  const searchParams = useSearchParams();
  const { loading, user } = useAuth();
  const perms = user?.adminPermissions;
  // Backend-computed count of paid orders awaiting manual fulfilment + proofs
  // pending review (GET /v1/admin/alerts via the shared ref-counted store).
  const { totalAlertCount } = useAdminAlerts();
  // Only system_admin accounts can be the owner; ask /v1/owner-agent/me once per
  // page session (memory cache) so the owner-only Agent Console entry can show.
  const isOwner = useIsOwnerAgentOwner(
    user?.userId,
    !loading && user?.role === 'admin' && (perms ?? []).includes(AdminPermission.SystemAdmin),
  );

  const routePath = useMemo(() => {
    const query = searchParams?.toString();
    return query ? `${pathname ?? '/admin'}?${query}` : pathname;
  }, [pathname, searchParams]);

  // One registry feeds the menu, the tab strip, the section overviews and search.
  const visiblePages = useMemo(() => visibleAdminPages(perms, isOwner), [perms, isOwner]);
  const currentSection = resolveAdminPage(pathname)?.section;

  const pendingQa = useQaCount(isOwner);
  // The fulfilment-alert count rides on People & Billing (that is where Orders live).
  const menuItems = useMemo<NavItem[]>(
    () =>
      ADMIN_SECTIONS.flatMap((section) => {
        const hasPages =
          section.id === 'home' || visiblePages.some((page) => page.section === section.id && page.kind !== 'overview');
        if (!hasPages) return [];
        return [
          {
            href: adminSectionLanding(section, visiblePages) ?? section.href,
            label: section.label,
            mobileLabel: section.mobileLabel,
            icon: section.icon,
            active: currentSection === section.id,
            badge: section.id === 'qa' && pendingQa ? pendingQa :
              section.id === 'people' && totalAlertCount > 0 ? Math.min(totalAlertCount, 99) : undefined,
          },
        ];
      }),
    [visiblePages, currentSection, totalAlertCount, pendingQa],
  );
  const navGroups = useMemo<NavGroup[]>(() => [{ label: '', items: menuItems }], [menuItems]);

  // Phone drawer: every section with its tab and "More" pages.
  const mobileMenuSections = useMemo<MobileMenuSection[]>(
    () =>
      ADMIN_SECTIONS.map((section) => ({
        label: section.label,
        items: visiblePages
          .filter((page) => page.section === section.id && (page.kind === 'tab' || page.kind === 'more' || section.id === 'qa'))
          .map((page) => ({ href: page.href, label: page.tab ?? page.label, sidebarLabel: page.label, icon: section.icon })),
      })).filter((section) => section.items.length > 0),
    [visiblePages],
  );

  // Ctrl/⌘K searches every page the viewer may open (the menu itself only has six).
  const searchNav = useMemo<NavGroup[]>(
    () =>
      ADMIN_SECTIONS.map((section) => ({
        label: section.label,
        items: visiblePages
          .filter((page) => page.section === section.id)
          .map((page) => ({ href: page.href, label: page.label, keywords: page.keywords, icon: section.icon })),
      })).filter((group) => group.items.length > 0),
    [visiblePages],
  );

  const pageTitle = getAdminPageTitle(pathname);
  const requiredRoutePermissions = useMemo(() => getAdminRoutePermissions(routePath), [routePath]);
  const canAccessRoute = useMemo(() => canAccessAdminRoute(perms, routePath), [perms, routePath]);

  return (
    <AdminVisiblePagesProvider value={visiblePages}>
      <AdminDashboardShell
        pageTitle={pageTitle}
        navItems={menuItems}
        navGroups={navGroups}
        mobileNavItems={menuItems}
        mobileMenuSections={mobileMenuSections}
        searchNav={searchNav}
        requiredRole="admin"
      >
        <PrivilegedMfaBanner key="privileged-mfa-banner" />
        {loading ? (
          <AdminPermissionChecking />
        ) : canAccessRoute ? (
          <>
            {currentSection !== 'qa' && <SectionTabs />}
            {Children.map(children, (child, index) =>
              isValidElement(child) ? cloneElement(child, { key: child.key ?? `admin-children-${index}` }) : child,
            )}
          </>
        ) : (
          <AdminPermissionDenied required={requiredRoutePermissions} />
        )}
      </AdminDashboardShell>
    </AdminVisiblePagesProvider>
  );
}

export default function AdminLayout({ children }: { children: React.ReactNode }) {
  return (
    <div className="admin-compact-theme text-sm leading-snug">
      <AdminLayoutContent>{children}</AdminLayoutContent>
    </div>
  );
}
