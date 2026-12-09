/**
 * Top-bar page titles by route prefix. The menu, section tabs, overviews and search live in
 * lib/admin/registry.tsx; this file only names the page you are on.
 */
type AdminPageTitleRule = {
  prefix: string;
  title: string;
  exact?: boolean;
};

function normalizeAdminPath(pathname: string | null | undefined): string {
  if (!pathname) return '/admin';
  const withoutQuery = pathname.split('?')[0]?.split('#')[0] ?? pathname;
  return withoutQuery.length > 1 ? withoutQuery.replace(/\/+$/, '') : withoutQuery;
}

function matchesTitleRule(pathname: string, rule: AdminPageTitleRule): boolean {
  if (rule.exact) return pathname === rule.prefix;
  return pathname === rule.prefix || pathname.startsWith(`${rule.prefix}/`);
}

export function isContentWorkspace(pathname: string | null | undefined): boolean {
  const normalized = normalizeAdminPath(pathname);
  if (normalized === '/admin/content/new') return true;

  const hubSubRoutes = [
    'ai-draft',
    'analytics',
    'answer-reports',
    'conversation',
    'dedup',
    'generation',
    'grammar',
    'hierarchy',
    'import',
    'imports',
    'library',
    'listening',
    'materials',
    'media',
    'mocks',
    'papers',
    'pronunciation',
    'publish-requests',
    'quality',
    'reading',
    'result-templates',
    'scoring-system',
    'speaking',
    'strategies',
    'videos',
    'vocabulary',
    'writing',
  ];

  return Boolean(normalized.match(/^\/admin\/content\/[^/]+$/))
    && !hubSubRoutes.some((segment) => normalized.startsWith(`/admin/content/${segment}`));
}

const adminPageTitleRules: AdminPageTitleRule[] = [
  { prefix: '/admin', title: 'Home', exact: true },
  { prefix: '/admin/review', title: 'Review', exact: true },
  { prefix: '/admin/review/calibration', title: 'Calibration' },
  { prefix: '/admin/review/quality', title: 'Quality' },
  { prefix: '/admin/review/analytics', title: 'Analytics' },
  { prefix: '/admin/people', title: 'People & Billing', exact: true },
  { prefix: '/admin/ai', title: 'AI', exact: true },
  { prefix: '/admin/ai/sami', title: 'Sami' },
  { prefix: '/admin/ai/routing', title: 'Routing' },
  { prefix: '/admin/system/health', title: 'Health' },
  { prefix: '/admin/billing/revenue', title: 'Revenue' },
  { prefix: '/admin/people/sponsors', title: 'Sponsors' },
  { prefix: '/admin/system', title: 'System', exact: true },
  { prefix: '/admin/content/reading', title: 'Reading' },
  { prefix: '/admin/content/listening', title: 'Listening' },
  { prefix: '/admin/content/mocks', title: 'Mocks' },
  // Video Library — most-specific first so categories/analytics win the prefix scan.
  { prefix: '/admin/content/videos/libraries', title: 'Video Libraries' },
  { prefix: '/admin/content/videos/categories', title: 'Video Categories' },
  { prefix: '/admin/content/videos/analytics', title: 'Video Analytics' },
  { prefix: '/admin/content/videos', title: 'Video Library' },
  { prefix: '/admin/content/writing', title: 'Writing' },
  { prefix: '/admin/content/speaking/shared-resources', title: 'Speaking Shared Resources' },
  { prefix: '/admin/content/scoring-system', title: 'Scoring System' },
  { prefix: '/admin/content/result-templates', title: 'Result Templates' },
  { prefix: '/admin/content/vocabulary/recall-set-tags', title: 'Recall Set Tags' },
  { prefix: '/admin/content/vocabulary/recall-audit', title: 'Recall Spelling Audit' },
  { prefix: '/admin/content/vocabulary', title: 'Vocabulary CMS' },
  { prefix: '/admin/content/conversation', title: 'Conversation CMS' },
  { prefix: '/admin/content/library', title: 'Content Library' },
  { prefix: '/admin/content/analytics', title: 'Content Analytics' },
  { prefix: '/admin/content/quality', title: 'Content Quality' },
  { prefix: '/admin/content/papers', title: 'Content Papers' },
  { prefix: '/admin/content/imports/real-content-folder', title: 'Real Content Import' },
  { prefix: '/admin/content/import', title: 'Import' },
  { prefix: '/admin/content/ai-draft', title: 'AI Draft' },
  { prefix: '/admin/content/generation', title: 'Content Generation' },
  { prefix: '/admin/content/hierarchy', title: 'Content Hierarchy' },
  { prefix: '/admin/content/answer-reports', title: 'Answer reports' },
  { prefix: '/admin/content/materials', title: 'Materials Library' },
  { prefix: '/admin/content/media', title: 'Media Assets' },
  { prefix: '/admin/content/dedup', title: 'Deduplication' },
  { prefix: '/admin/content/grammar', title: 'Grammar CMS' },
  { prefix: '/admin/content/pronunciation', title: 'Pronunciation CMS' },
  { prefix: '/admin/content/strategies', title: 'Strategy Guides' },
  { prefix: '/admin/content/publish-requests', title: 'Publish Requests' },
  { prefix: '/admin/content', title: 'Content Home' },
  { prefix: '/admin/writing/options', title: 'Writing AI Options' },
  { prefix: '/admin/writing/paper/word-review', title: 'Handwriting Word Review' },
  { prefix: '/admin/writing/paper', title: 'Paper-Based Writing' },
  { prefix: '/admin/writing/ai-draft', title: 'Writing AI Draft' },
  { prefix: '/admin/writing/analytics/rule-violations', title: 'Writing Rule Violations' },
  { prefix: '/admin/writing/analytics', title: 'Writing Analytics' },
  { prefix: '/admin/writing/calibration', title: 'Writing Calibration' },
  { prefix: '/admin/writing/audit', title: 'Writing Audit' },
  { prefix: '/admin/writing', title: 'Writing' },
  { prefix: '/admin/speaking/recordings/audit', title: 'Speaking Recording Audit' },
  { prefix: '/admin/speaking/result-visibility', title: 'Speaking Result Visibility' },
  { prefix: '/admin/speaking/grader-calibration', title: 'Speaking Grader Calibration' },
  { prefix: '/admin/speaking', title: 'Speaking' },
  { prefix: '/admin/analytics/reading', title: 'Reading Analytics' },
  { prefix: '/admin/analytics/listening', title: 'Listening Analytics' },
  { prefix: '/admin/analytics/subscription-health', title: 'Subscription Health' },
  { prefix: '/admin/analytics', title: 'Quality Analytics' },
  { prefix: '/admin/review-ops', title: 'Review Ops' },
  { prefix: '/admin/calibration/speaking', title: 'Speaking Calibration' },
  { prefix: '/admin/calibration', title: 'Calibration' },
  { prefix: '/admin/criteria', title: 'Rubrics & Criteria' },
  { prefix: '/admin/rulebooks', title: 'Rulebooks' },
  { prefix: '/admin/conformance', title: 'Rulebook Conformance' },
  { prefix: '/admin/escalations', title: 'Escalations' },
  { prefix: '/admin/marketplace-review', title: 'Marketplace Review' },
  { prefix: '/admin/live-classes', title: 'Live Classes' },
  { prefix: '/admin/webinars', title: 'Webinars' },
  { prefix: '/admin/mock-exams', title: 'Mock Examination Centre' },
  { prefix: '/admin/private-speaking', title: 'Private Speaking' },
  { prefix: '/admin/users', title: 'User Management' },
  { prefix: '/admin/experts', title: 'User Management' },
  { prefix: '/admin/permissions', title: 'User Management' },
  { prefix: '/admin/roles', title: 'User Management' },
  { prefix: '/admin/institutions', title: 'Institutions' },
  { prefix: '/admin/policies/reading', title: 'Reading Overrides' },
  { prefix: '/admin/readiness', title: 'Learner Readiness' },
  { prefix: '/admin/learners', title: 'Learners' },
  { prefix: '/admin/study-plan-templates', title: 'Study Plan Templates' },
  { prefix: '/admin/community', title: 'Community Moderation' },
  { prefix: '/admin/ai-assistant/sami-live-run', title: 'Sami Live Response Run' },
  { prefix: '/admin/ai-assistant', title: 'AI Assistant' },
  { prefix: '/admin/agent-console/settings', title: 'Agent Console Settings' },
  { prefix: '/admin/agent-console/history', title: 'Agent Console History' },
  { prefix: '/admin/agent-console', title: 'Agent Console' },
  { prefix: '/admin/companion', title: 'Learning Companion' },
  { prefix: '/admin/ai-config', title: 'AI Eval Config' },
  { prefix: '/admin/ai-providers/typesafe', title: 'TypeSafe / Jev' },
  { prefix: '/admin/ai-providers', title: 'AI Providers' },
  { prefix: '/admin/ai-usage', title: 'AI/API Usage & Billing' },
  { prefix: '/admin/ai-pipelines', title: 'AI Pipelines' },
  { prefix: '/admin/writing-ai', title: 'Writing AI Provider' },
  { prefix: '/admin/ai-analytics', title: 'AI Analytics' },
  { prefix: '/admin/voice-design', title: 'Voice Design' },
  { prefix: '/admin/notifications/templates', title: 'Notification Templates' },
  { prefix: '/admin/notifications/campaigns', title: 'Notification Campaigns' },
  { prefix: '/admin/notifications', title: 'Notifications' },
  { prefix: '/admin/webhooks', title: 'Webhooks' },
  { prefix: '/admin/billing/pricing', title: 'Pricing' },
  { prefix: '/admin/billing/payments', title: 'Payments' },
  { prefix: '/admin/billing/orders', title: 'Orders' },
  { prefix: '/admin/billing/storefront', title: 'Catalog Storefront' },
  { prefix: '/admin/billing/subscriptions-packages', title: 'Subscriptions & Packages' },
  { prefix: '/admin/billing/sami-pricing', title: 'Sami Pricing' },
  { prefix: '/admin/billing/wallet-tiers', title: 'Wallet Tiers' },
  { prefix: '/admin/billing/manual-payments', title: 'Orders & Payments' },
  { prefix: '/admin/billing/payment-methods', title: 'Payment Methods' },
  { prefix: '/admin/billing/payment-gateways', title: 'Payment Gateways' },
  { prefix: '/admin/billing/stripe-accounts', title: 'Stripe Accounts' },
  { prefix: '/admin/billing', title: 'Billing Ops' },
  { prefix: '/admin/free-tier', title: 'Free Tier' },
  { prefix: '/admin/credit-lifecycle', title: 'Credit Lifecycle' },
  { prefix: '/admin/score-guarantee-claims', title: 'Score Guarantee Claims' },
  { prefix: '/admin/fx-rates', title: 'FX Rates' },
  { prefix: '/admin/pricing-experiments', title: 'Pricing Experiments' },
  { prefix: '/admin/freeze', title: 'Subscription Freezes' },
  { prefix: '/admin/signup-catalog', title: 'Signup Catalog' },
  { prefix: '/admin/flags', title: 'Feature Flags' },
  { prefix: '/admin/settings', title: 'Runtime Settings' },
  { prefix: '/admin/audit-logs', title: 'Audit Logs' },
  { prefix: '/admin/documentation-center', title: 'Documentation Center' },
  { prefix: '/admin/launch-readiness', title: 'Launch Readiness' },
  { prefix: '/admin/alerts', title: 'Alerts' },
  { prefix: '/admin/security', title: 'Security' },
  { prefix: '/admin/business-intelligence', title: 'Business Intelligence' },
  { prefix: '/admin/bulk-operations', title: 'Bulk Operations' },
  { prefix: '/admin/enterprise', title: 'Enterprise' },
  { prefix: '/admin/playbook', title: 'Playbook' },
  { prefix: '/admin/recalls', title: 'Recalls' },
  { prefix: '/admin/sla-health', title: 'SLA Health' },
  { prefix: '/admin/taxonomy', title: 'Professions' },
];

export function getAdminPageTitle(pathname: string | null | undefined): string | undefined {
  const normalized = normalizeAdminPath(pathname);

  if (isContentWorkspace(normalized)) return 'Content Workspace';
  if (normalized.startsWith('/admin/content/') && normalized.endsWith('/revisions')) return 'Revision History';

  return adminPageTitleRules.find((rule) => matchesTitleRule(normalized, rule))?.title;
}
