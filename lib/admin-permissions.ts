/** Backend admin permission constants — must match AdminPermissions in AuthEntities.cs */
export const AdminPermission = {
  ContentRead: 'content:read',
  ContentWrite: 'content:write',
  ContentPublish: 'content:publish',
  ContentEditorReview: 'content:editor_review',
  ContentPublisherApproval: 'content:publisher_approval',
  AssessmentGovernanceRead: 'assessment:governance_read',
  AssessmentGovernanceWrite: 'assessment:governance_write',
  AssessmentGovernanceApprove: 'assessment:governance_approve',
  AssessmentGovernanceExecute: 'assessment:governance_execute',
  AssessmentResultsRead: 'assessment:results_read',
  AssessmentResultsWrite: 'assessment:results_write',
  BillingRead: 'billing:read',
  /** Legacy superset write permission. Continues to grant every billing-write surface. */
  BillingWrite: 'billing:write',
  /** Billing I-7: refund + dispute mutations only. */
  BillingRefundWrite: 'billing:refund_write',
  /** Billing I-7: catalog (plans, add-ons, coupons, wallet-tiers, free-tier, score-guarantee) mutations only. */
  BillingCatalogWrite: 'billing:catalog_write',
  /** Billing I-7: subscription lifecycle (create/change-plan/extend/cancel/reactivate/status/wallet spend) mutations only. */
  BillingSubscriptionWrite: 'billing:subscription_write',
  UsersRead: 'users:read',
  UsersWrite: 'users:write',
  LearnerRead: 'learner:read',
  LearnerWrite: 'learner:write',
  ReviewOps: 'review_ops',
  QualityAnalytics: 'quality_analytics',
  AiConfig: 'ai_config',
  FeatureFlags: 'feature_flags',
  /** Campaign + notification-rule surfaces (backend policy `AdminNotifications`). */
  Notifications: 'notifications',
  AuditLogs: 'audit_logs',
  SystemAdmin: 'system_admin',
  ManagePermissions: 'manage_permissions',
  /** Security spec §4.4: read the security-events feed, sessions, devices, alerts. */
  SecurityRead: 'security:read',
  /** Security spec §4.4: revoke a session/device or block playback for an account. */
  SecurityWrite: 'security:write',
} as const;

/**
 * Check whether the user has at least one of the required permissions.
 * `system_admin` is an implicit super-permission that satisfies any check.
 */
export function hasPermission(
  userPermissions: string[] | null | undefined,
  ...required: string[]
): boolean {
  if (!userPermissions || userPermissions.length === 0) return false;
  if (userPermissions.includes(AdminPermission.SystemAdmin)) return true;
  return required.some((p) => userPermissions.includes(p));
}

/**
 * Map from admin navigation `href` to the permission(s) required to see it.
 * Items not listed here are always visible (e.g. the dashboard).
 */
export const sidebarPermissionMap: Record<string, string[]> = {
  '/admin/alerts': [AdminPermission.SystemAdmin],
  '/admin/security': [AdminPermission.SecurityRead],
  '/admin/content': [
    AdminPermission.ContentRead,
    AdminPermission.ContentWrite,
    AdminPermission.ContentPublish,
    AdminPermission.ContentEditorReview,
    AdminPermission.ContentPublisherApproval,
  ],
  '/admin/content/library': [AdminPermission.ContentRead],
  '/admin/content/new': [AdminPermission.ContentWrite],
  '/admin/content/mocks': [AdminPermission.ContentRead],
  '/admin/content/videos': [AdminPermission.ContentRead],
  '/admin/content/videos/collections': [AdminPermission.ContentRead],
  '/admin/content/scoring-system': [AdminPermission.AssessmentGovernanceRead],
  '/admin/content/result-templates': [AdminPermission.ContentRead, AdminPermission.ContentWrite, AdminPermission.ContentPublish],
  '/admin/content/speaking/shared-resources': [AdminPermission.ContentRead, AdminPermission.ContentWrite, AdminPermission.ContentPublish],
  '/admin/content/imports/real-content-folder': [AdminPermission.ContentWrite, AdminPermission.ContentPublish],
  '/admin/content/vocabulary/recall-set-tags': [AdminPermission.ContentRead, AdminPermission.ContentWrite],
  '/admin/recalls': [AdminPermission.ContentWrite],
  '/admin/content/analytics': [AdminPermission.ContentRead],
  '/admin/content/quality': [AdminPermission.ContentRead],
  '/admin/content/papers': [AdminPermission.ContentRead],
  '/admin/content/reading': [AdminPermission.ContentRead],
  '/admin/content/listening': [AdminPermission.ContentRead],
  '/admin/content/writing': [AdminPermission.ContentRead],
  '/admin/content/writing/ai-draft': [AdminPermission.ContentWrite],
  '/admin/content/papers/import': [AdminPermission.ContentWrite],
  '/admin/content/vocabulary': [AdminPermission.ContentRead],
  '/admin/content/conversation': [AdminPermission.ContentRead],
  '/admin/content/grammar': [AdminPermission.ContentRead],
  '/admin/content/grammar/topics': [AdminPermission.ContentWrite],
  '/admin/content/grammar/ai-draft': [AdminPermission.ContentWrite],
  '/admin/content/grammar/lessons/new': [AdminPermission.ContentWrite],
  '/admin/content/pronunciation': [AdminPermission.ContentRead],
  '/admin/taxonomy': [AdminPermission.ContentRead],
  '/admin/signup-catalog': [AdminPermission.ContentRead],
  '/admin/criteria': [AdminPermission.ContentRead],
  '/admin/rulebooks': [AdminPermission.ContentRead],
  '/admin/conformance': [AdminPermission.ContentRead],
  '/admin/ai-config': [AdminPermission.AiConfig],
  '/admin/ai-providers': [AdminPermission.AiConfig],
  '/admin/ai-providers/typesafe': [AdminPermission.AiConfig],
  '/admin/ai-usage': [AdminPermission.AiConfig],
  '/admin/ai-pipelines': [AdminPermission.AiConfig],
  '/admin/writing-ai': [AdminPermission.AiConfig],
  '/admin/voice-design': [AdminPermission.AiConfig],
  '/admin/companion': [AdminPermission.AiConfig],
  '/admin/companion/access': [AdminPermission.AiConfig],
  // SAMI §13.2 operator dashboards (F-127/F-128/F-129) — same AI-config
  // permission as the companion access surface they sit beside.
  '/admin/companion/quality': [AdminPermission.AiConfig],
  '/admin/companion/content-gaps': [AdminPermission.AiConfig],
  '/admin/companion/teaching-gaps': [AdminPermission.AiConfig],
  // Sami navigation and intent registry (routes, unresolved questions, wrong-link reports).
  '/admin/companion/navigation': [AdminPermission.AiConfig],
  // Owner Agent Console — additionally owner-only (nav hidden unless
  // GET /v1/owner-agent/me says isOwner; the API enforces the allow-list).
  '/admin/agent-console': [AdminPermission.SystemAdmin],
  '/admin/launch-readiness': [AdminPermission.SystemAdmin],
  '/admin/review-ops': [AdminPermission.ReviewOps],
  '/admin/notifications': [AdminPermission.Notifications],
  '/admin/analytics/quality': [AdminPermission.QualityAnalytics],
  '/admin/users': [AdminPermission.UsersRead],
  '/admin/experts': [AdminPermission.UsersRead],
  '/admin/community': [AdminPermission.SystemAdmin],
  '/admin/billing': [AdminPermission.BillingRead],
  '/admin/billing/pricing': [AdminPermission.BillingRead],
  '/admin/billing/storefront': [AdminPermission.BillingRead],
  '/admin/billing/subscriptions-packages': [AdminPermission.BillingRead],
  '/admin/billing/wallet-tiers': [AdminPermission.BillingRead],
  '/admin/billing/manual-payments': [AdminPermission.BillingRead],
  '/admin/billing/payment-methods': [AdminPermission.BillingRead],
  '/admin/billing/payment-gateways': [AdminPermission.BillingRead],
  '/admin/billing/stripe-accounts': [AdminPermission.BillingRead],
  '/admin/billing/contribution': [AdminPermission.BillingRead],
  '/admin/flags': [AdminPermission.FeatureFlags],
  '/admin/audit-logs': [AdminPermission.AuditLogs],
  '/admin/documentation-center': [AdminPermission.SystemAdmin],
  '/admin/content/import': [AdminPermission.ContentWrite],
  '/admin/content/dedup': [AdminPermission.ContentWrite],
  '/admin/content/materials': [AdminPermission.ContentRead],
  '/admin/content/answer-reports': [AdminPermission.ContentRead],
  '/admin/content/media': [AdminPermission.ContentRead],
  '/admin/content/generation': [AdminPermission.ContentWrite],
  '/admin/content/strategies': [AdminPermission.ContentRead],
  '/admin/marketplace-review': [AdminPermission.ContentPublish],
  '/admin/freeze': [AdminPermission.BillingRead, AdminPermission.BillingWrite, AdminPermission.UsersRead, AdminPermission.UsersWrite],
  '/admin/content/hierarchy': [AdminPermission.ContentRead],
  '/admin/permissions': [AdminPermission.ManagePermissions],
  '/admin/roles': [AdminPermission.ManagePermissions],
  '/admin/content/publish-requests': [AdminPermission.ContentEditorReview, AdminPermission.ContentPublisherApproval, AdminPermission.ContentPublish],
  '/admin/pending-review': [AdminPermission.ContentEditorReview, AdminPermission.ContentPublisherApproval, AdminPermission.ContentPublish],
  '/admin/placement': [AdminPermission.ReviewOps],
  '/admin/webhooks': [AdminPermission.SystemAdmin],
  '/admin/escalations': [AdminPermission.SystemAdmin],
  '/admin/live-classes': [AdminPermission.ReviewOps],
  '/admin/private-speaking': [AdminPermission.ReviewOps],
  '/admin/speaking': [AdminPermission.ContentRead, AdminPermission.ContentWrite, AdminPermission.ReviewOps, AdminPermission.QualityAnalytics, AdminPermission.ContentPublish],
  '/admin/speaking/result-visibility': [AdminPermission.ContentWrite],
  '/admin/speaking/grader-calibration': [AdminPermission.ContentWrite],
  '/admin/recalls/bulk-upload': [AdminPermission.ContentWrite],
  '/admin/settings': [AdminPermission.SystemAdmin],
  // Phase 3 — per-user Reading policy overrides
  '/admin/policies/reading/users': [AdminPermission.UsersWrite],
  // Study Planner admin surfaces
  '/admin/study-plan-templates': [AdminPermission.ContentRead],
  '/admin/learners': [AdminPermission.UsersRead],
  '/admin/readiness': [AdminPermission.LearnerRead],
  '/admin/writing': [AdminPermission.ContentRead, AdminPermission.ContentWrite, AdminPermission.QualityAnalytics, AdminPermission.AiConfig],
  '/admin/writing/result-visibility': [AdminPermission.ContentWrite],
};

export const adminRoutePermissionMap: Record<string, string[]> = {
  '/admin': [],
  // Section overview pages: open to every admin; each card is filtered by the card's own page permission.
  '/admin/review': [],
  '/admin/people': [],
  '/admin/ai': [],
  '/admin/system': [],
  // Must be explicit: the '/admin/ai' overview key above is open to every admin and would otherwise
  // be the prefix match for these sub-routes.
  '/admin/ai/sami': [AdminPermission.AiConfig],
  '/admin/ai/routing': [AdminPermission.AiConfig],
  // Phase 5 hubs: explicit (the overview/section prefixes are broader); unions of their tab permissions.
  '/admin/system/health': [AdminPermission.SystemAdmin],
  '/admin/review/analytics': [AdminPermission.QualityAnalytics],
  '/admin/billing/revenue': [AdminPermission.BillingRead, AdminPermission.QualityAnalytics],
  '/admin/people/sponsors': [AdminPermission.UsersRead, AdminPermission.SystemAdmin],
  '/admin/notifications/templates': [AdminPermission.Notifications, AdminPermission.BillingRead],
  // Review hubs: explicit for the same prefix reason, and the union of the tab permissions (HubTabs
  // then shows each viewer only the tabs the old pages would have allowed).
  '/admin/review/calibration': [AdminPermission.ReviewOps, AdminPermission.ContentWrite, AdminPermission.QualityAnalytics],
  '/admin/review/quality': [AdminPermission.QualityAnalytics, AdminPermission.AssessmentResultsRead, AdminPermission.ReviewOps],
  '/admin/alerts': [AdminPermission.SystemAdmin],
  '/admin/analytics': [AdminPermission.QualityAnalytics],
  '/admin/ai-assistant': [AdminPermission.AiConfig],
  '/admin/ai-assistant/analytics': [AdminPermission.AiConfig],
  '/admin/ai-assistant/config': [AdminPermission.AiConfig],
  '/admin/ai-assistant/threads': [AdminPermission.AiConfig],
  '/admin/ai-assistant/threads/:param': [AdminPermission.AiConfig],
  '/admin/ai-assistant/sami-live-run': [AdminPermission.AiConfig],
  '/admin/companion': [AdminPermission.AiConfig],
  '/admin/companion/access': [AdminPermission.AiConfig],
  // SAMI §13.2 operator dashboards (F-127/F-128/F-129).
  '/admin/companion/quality': [AdminPermission.AiConfig],
  '/admin/companion/content-gaps': [AdminPermission.AiConfig],
  '/admin/companion/teaching-gaps': [AdminPermission.AiConfig],
  '/admin/companion/navigation': [AdminPermission.AiConfig],
  '/admin/ai-config': [AdminPermission.AiConfig],
  '/admin/ai-providers': [AdminPermission.AiConfig],
  '/admin/ai-providers/ubag': [AdminPermission.AiConfig],
  '/admin/ai-providers/typesafe': [AdminPermission.AiConfig],
  '/admin/ai-usage': [AdminPermission.AiConfig],
  // Owner Agent Console: system_admin here; owner allow-list + unlock cookie
  // are enforced by the API (`OwnerAgent` policy) and the console gate.
  '/admin/agent-console': [AdminPermission.SystemAdmin],
  '/admin/agent-console/settings': [AdminPermission.SystemAdmin],
  '/admin/agent-console/history': [AdminPermission.SystemAdmin],
  '/admin/agent-console/:param': [AdminPermission.SystemAdmin],
  '/admin/ai-pipelines': [AdminPermission.AiConfig],
  '/admin/writing-ai': [AdminPermission.AiConfig],
  '/admin/audit-logs': [AdminPermission.AuditLogs],
  '/admin/documentation-center': [AdminPermission.SystemAdmin],
  '/admin/documentation-center/evidence': [AdminPermission.SystemAdmin],
  '/admin/documentation-center/exports': [AdminPermission.SystemAdmin],
  '/admin/documentation-center/:param': [AdminPermission.SystemAdmin],
  '/admin/billing': [AdminPermission.BillingRead],
  '/admin/billing/pricing': [AdminPermission.BillingRead],
  '/admin/billing/payments': [AdminPermission.BillingRead],
  '/admin/billing/orders': [AdminPermission.BillingRead],
  '/admin/business-intelligence': [AdminPermission.QualityAnalytics],
  '/admin/bulk-operations': [AdminPermission.SystemAdmin],
  '/admin/calibration/speaking': [AdminPermission.ReviewOps],
  '/admin/community': [AdminPermission.SystemAdmin],
  '/admin/content': [
    AdminPermission.ContentRead,
    AdminPermission.ContentWrite,
    AdminPermission.ContentPublish,
    AdminPermission.ContentEditorReview,
    AdminPermission.ContentPublisherApproval,
  ],
  '/admin/content/dedup': [AdminPermission.ContentWrite],
  '/admin/content/generation': [AdminPermission.ContentWrite],
  '/admin/content/grammar/ai-draft': [AdminPermission.ContentWrite],
  '/admin/content/grammar/lessons/new': [AdminPermission.ContentWrite],
  '/admin/content/grammar/topics': [AdminPermission.ContentWrite],
  // Import hub: union of its tabs (the content-folder tab also allows ContentPublish); HubTabs filters per tab.
  '/admin/content/import': [AdminPermission.ContentWrite, AdminPermission.ContentPublish],
  // AI draft hub: every draft generator needed ContentWrite. Explicit, or the /admin/content prefix (read-only roles) would apply.
  '/admin/content/ai-draft': [AdminPermission.ContentWrite],
  '/admin/content/materials': [AdminPermission.ContentRead],
  '/admin/content/answer-reports': [AdminPermission.ContentRead],
  '/admin/content/media': [AdminPermission.ContentRead],
  '/admin/content/mocks': [AdminPermission.ContentRead],
  '/admin/content/mocks/wizard': [AdminPermission.ContentWrite],
  '/admin/content/mocks/wizard/:param/bundle': [AdminPermission.ContentWrite],
  '/admin/content/mocks/wizard/:param/listening': [AdminPermission.ContentWrite],
  '/admin/content/mocks/wizard/:param/reading': [AdminPermission.ContentWrite],
  '/admin/content/mocks/wizard/:param/review': [AdminPermission.ContentWrite, AdminPermission.ContentPublish],
  '/admin/content/mocks/wizard/:param/speaking': [AdminPermission.ContentWrite],
  '/admin/content/mocks/wizard/:param/writing': [AdminPermission.ContentWrite],
  '/admin/content/new': [AdminPermission.ContentWrite],
  '/admin/content/papers/import': [AdminPermission.ContentWrite],
  // Video Library (Bunny Stream catalog) — mirrors the mocks-wizard :param convention.
  '/admin/content/videos': [AdminPermission.ContentRead],
  '/admin/content/videos/new': [AdminPermission.ContentWrite],
  '/admin/content/videos/categories': [AdminPermission.ContentRead],
  '/admin/content/videos/analytics': [AdminPermission.ContentRead],
  '/admin/content/videos/:param/details': [AdminPermission.ContentWrite],
  '/admin/content/videos/:param/video': [AdminPermission.ContentWrite],
  '/admin/content/videos/:param/extras': [AdminPermission.ContentWrite],
  '/admin/content/videos/:param/access': [AdminPermission.ContentWrite],
  '/admin/content/videos/:param/review': [AdminPermission.ContentWrite, AdminPermission.ContentPublish],
  '/admin/content/videos/:param/analytics': [AdminPermission.ContentRead],
  '/admin/content/reading': [AdminPermission.ContentRead],
  '/admin/content/listening': [AdminPermission.ContentRead],
  '/admin/content/pronunciation/ai-draft': [AdminPermission.ContentWrite],
  '/admin/content/pronunciation/new': [AdminPermission.ContentWrite],
  '/admin/content/publish-requests': [
    AdminPermission.ContentEditorReview,
    AdminPermission.ContentPublisherApproval,
    AdminPermission.ContentPublish,
  ],
  '/admin/content/quality': [AdminPermission.ContentRead],
  '/admin/content/strategies/new': [AdminPermission.ContentWrite],
  '/admin/content/vocabulary/import': [AdminPermission.ContentWrite],
  '/admin/content/vocabulary/new': [AdminPermission.ContentWrite],
  '/admin/content/writing/ai-draft': [AdminPermission.ContentWrite],
  '/admin/credit-lifecycle': [AdminPermission.BillingRead],
  '/admin/criteria': [AdminPermission.ContentRead],
  '/admin/enterprise': [AdminPermission.SystemAdmin],
  '/admin/escalations': [AdminPermission.SystemAdmin],
  '/admin/experts': [AdminPermission.UsersRead],
  '/admin/flags': [AdminPermission.FeatureFlags],
  '/admin/freeze': [
    AdminPermission.BillingRead,
    AdminPermission.BillingWrite,
    AdminPermission.UsersRead,
    AdminPermission.UsersWrite,
  ],
  '/admin/free-tier': [AdminPermission.BillingRead],
  '/admin/institutions': [AdminPermission.UsersRead],
  '/admin/launch-readiness': [AdminPermission.SystemAdmin],
  '/admin/marketplace-review': [AdminPermission.ContentPublish],
  '/admin/live-classes': [AdminPermission.ReviewOps],
  '/admin/notifications': [AdminPermission.Notifications],
  '/admin/onboarding/interlocutor': [AdminPermission.ReviewOps],
  '/admin/pending-review': [
    AdminPermission.ContentEditorReview,
    AdminPermission.ContentPublisherApproval,
    AdminPermission.ContentPublish,
  ],
  '/admin/permissions': [AdminPermission.ManagePermissions],
  /** Placement review queue: candidate audio playback, re-rate, human score. */
  '/admin/placement': [AdminPermission.ReviewOps],
  '/admin/playbook': [AdminPermission.SystemAdmin],
  '/admin/private-speaking': [AdminPermission.ReviewOps],
  '/admin/recalls/bulk-upload': [AdminPermission.ContentWrite],
  '/admin/review-ops': [AdminPermission.ReviewOps],
  '/admin/roles': [AdminPermission.ManagePermissions],
  '/admin/security': [AdminPermission.SecurityRead],
  '/admin/rulebooks': [AdminPermission.ContentRead],
  '/admin/conformance': [AdminPermission.ContentRead],
  '/admin/score-guarantee-claims': [AdminPermission.BillingRead],
  '/admin/settings': [AdminPermission.SystemAdmin],
  '/admin/signup-catalog': [AdminPermission.ContentRead],
  '/admin/sla-health': [AdminPermission.SystemAdmin],
  '/admin/speaking/recordings/audit': [AdminPermission.ReviewOps],
  '/admin/speaking/simulation-v1.1': [AdminPermission.SystemAdmin],
  '/admin/speaking': [AdminPermission.ContentRead, AdminPermission.ContentWrite, AdminPermission.ReviewOps, AdminPermission.QualityAnalytics, AdminPermission.ContentPublish],
  '/admin/speaking/result-visibility': [AdminPermission.ContentWrite],
  '/admin/speaking/grader-calibration': [AdminPermission.ContentWrite],
  '/admin/taxonomy': [AdminPermission.ContentRead],
  '/admin/users/import': [AdminPermission.UsersWrite],
  '/admin/users?tab=admins': [AdminPermission.SystemAdmin],
  '/admin/users': [AdminPermission.UsersRead],
  '/admin/webhooks': [AdminPermission.SystemAdmin],
  '/admin/calibration': [AdminPermission.QualityAnalytics],
  '/admin/experts/specialties': [AdminPermission.ContentWrite],
  '/admin/onboarding': [AdminPermission.SystemAdmin],
  '/admin/recalls': [AdminPermission.ContentWrite],
  '/admin/writing': [AdminPermission.ContentRead, AdminPermission.ContentWrite, AdminPermission.QualityAnalytics, AdminPermission.AiConfig],
  '/admin/writing/ai-draft': [AdminPermission.ContentWrite],
  '/admin/writing/analytics': [AdminPermission.QualityAnalytics],
  '/admin/writing/analytics/rule-violations': [AdminPermission.QualityAnalytics],
  '/admin/writing/audit': [AdminPermission.AuditLogs],
  '/admin/writing/calibration': [AdminPermission.QualityAnalytics],
  '/admin/writing/canon': [AdminPermission.ContentRead, AdminPermission.ContentWrite],
  '/admin/writing/drills': [AdminPermission.ContentRead, AdminPermission.ContentWrite],
  '/admin/writing/lessons': [AdminPermission.ContentRead, AdminPermission.ContentWrite],
  '/admin/writing/mistakes': [AdminPermission.ContentRead, AdminPermission.ContentWrite],
  '/admin/writing/options': [AdminPermission.AiConfig],
  '/admin/writing/paper': [AdminPermission.AiConfig],
  '/admin/writing/result-visibility': [AdminPermission.ContentWrite],
  '/admin/writing/scenarios': [AdminPermission.ContentRead, AdminPermission.ContentWrite],
  '/admin/writing/tasks': [AdminPermission.ContentRead, AdminPermission.ContentWrite],
  '/admin/writing/tasks/new': [AdminPermission.ContentWrite],
  '/admin/content/scoring-system': [AdminPermission.AssessmentGovernanceRead],
  '/admin/content/result-templates': [AdminPermission.ContentRead, AdminPermission.ContentWrite, AdminPermission.ContentPublish],
  '/admin/content/speaking/shared-resources': [AdminPermission.ContentRead, AdminPermission.ContentWrite, AdminPermission.ContentPublish],
  '/admin/content/imports/real-content-folder': [AdminPermission.ContentWrite, AdminPermission.ContentPublish],
  '/admin/content/vocabulary/recall-set-tags': [AdminPermission.ContentRead, AdminPermission.ContentWrite],
  // Phase 3 — per-user Reading policy overrides
  '/admin/policies/reading/users': [AdminPermission.UsersWrite],
  // Study Planner admin surfaces
  '/admin/study-plan-templates': [AdminPermission.ContentRead],
  '/admin/study-plan-templates/:id': [AdminPermission.ContentRead],
  '/admin/study-plan-templates/:id/preview': [AdminPermission.ContentRead],
  '/admin/study-plan-templates/new': [AdminPermission.ContentWrite],
  '/admin/learners/:userId/study-plan': [AdminPermission.UsersRead],
  '/admin/learners/:param/study-plan': [AdminPermission.UsersRead],
  // Newly added admin surfaces — explicit permission mapping for route-permission test
  '/admin/ai-analytics': [AdminPermission.AiConfig],
  '/admin/fx-rates': [AdminPermission.BillingRead],
  '/admin/pricing-experiments': [AdminPermission.BillingRead],
  '/admin/readiness': [AdminPermission.LearnerRead],
  '/admin/readiness/:param': [AdminPermission.LearnerRead],
  '/admin/readiness/metrics': [AdminPermission.LearnerRead],
  '/admin/voice-design': [AdminPermission.AiConfig],
  // Added 2026-05-27 — the route-permission test walks `app/admin/**/page.tsx`
  // and these concrete pages exist on disk but were only registered in the
  // sidebar map. Mirror them here so the test passes and the routes get the
  // same explicit gating they get in the sidebar.
  '/admin/learners': [AdminPermission.UsersRead],
  '/admin/learners/:param': [AdminPermission.UsersRead],
  '/admin/policies/reading': [AdminPermission.UsersWrite],
  // Reading admin surfaces
  '/admin/reading/assignments': [AdminPermission.AssessmentResultsRead],
  '/admin/reading/attempts/:param': [AdminPermission.AssessmentResultsRead],
  '/admin/reading/cohort': [AdminPermission.QualityAnalytics],
  '/admin/reading/papers/:param': [AdminPermission.ContentRead, AdminPermission.ContentWrite],
};

function normalizeAdminPath(pathname: string | null | undefined): string {
  if (!pathname) return '/admin';
  const [pathPart, queryAndHash] = pathname.split('?');
  const withoutHash = pathPart?.split('#')[0] ?? pathname;
  const normalizedPath = withoutHash.length > 1 ? withoutHash.replace(/\/+$/, '') : withoutHash;
  const query = queryAndHash?.split('#')[0];

  if (normalizedPath === '/admin/users' && query) {
    const params = new URLSearchParams(query);
    if (params.get('tab') === 'admins') return '/admin/users?tab=admins';
  }

  return normalizedPath;
}

function routePatternMatches(route: string, pathname: string): boolean {
  if (!route.includes('/:')) return false;

  const routeSegments = route.split('/').filter(Boolean);
  const pathSegments = pathname.split('/').filter(Boolean);
  if (routeSegments.length !== pathSegments.length) return false;

  return routeSegments.every((segment, index) => segment.startsWith(':') || segment === pathSegments[index]);
}

function getDynamicRouteMatch(pathname: string): string | undefined {
  return Object.keys(adminRoutePermissionMap)
    .filter((route) => routePatternMatches(route, pathname))
    .sort((a, b) => b.length - a.length)[0];
}

export function getAdminRoutePermissions(pathname: string | null | undefined): string[] {
  const normalized = normalizeAdminPath(pathname);
  const exact = adminRoutePermissionMap[normalized];
  if (exact) return exact;

  const dynamicMatch = getDynamicRouteMatch(normalized);
  if (dynamicMatch) return adminRoutePermissionMap[dynamicMatch];

  const bestPrefix = Object.keys(adminRoutePermissionMap)
    .filter((route) => route !== '/admin' && normalized.startsWith(`${route}/`))
    .sort((a, b) => b.length - a.length)[0];

  if (bestPrefix) return adminRoutePermissionMap[bestPrefix];
  return [AdminPermission.SystemAdmin];
}

export function hasExplicitAdminRoutePermission(pathname: string | null | undefined): boolean {
  const normalized = normalizeAdminPath(pathname);
  return Boolean(adminRoutePermissionMap[normalized])
    || Boolean(getDynamicRouteMatch(normalized))
    || Object.keys(adminRoutePermissionMap).some((route) => route !== '/admin' && normalized.startsWith(`${route}/`));
}

export function canAccessAdminRoute(
  userPermissions: string[] | null | undefined,
  pathname: string | null | undefined,
): boolean {
  const required = getAdminRoutePermissions(pathname);
  return required.length === 0 || hasPermission(userPermissions, ...required);
}
