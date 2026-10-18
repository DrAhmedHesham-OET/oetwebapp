import type { MobileMenuSection, NavGroup, NavItem } from '@/components/layout';
import { AdminPermission } from '@/lib/admin-permissions';
import {
  Activity,
  Brain,
  Bell,
  Bot,
  BookOpen,
  BookOpenText,
  BrainCircuit,
  CalendarDays,
  Clapperboard,
  Cog,
  Compass,
  Cpu,
  CreditCard,
  FileCheck2,
  FileQuestion,
  Flag,
  FolderOpen,
  Gauge,
  Headphones,
  MessageSquare,
  LayoutDashboard,
  Library,
  Mic,
  Package,
  Receipt,
  Rocket,
  Scale,
  Server,
  ShieldAlert,
  ShieldCheck,
  Sparkles,
  Store,
  Target,
  TrendingUp,
  UserCog,
  Users,
  Webhook,
} from 'lucide-react';

export type AdminNavItem = NavItem & {
  requiredPermissions?: string[];
  /**
   * Visible only to the platform owner (GET /v1/owner-agent/me → isOwner).
   * Applied by app/admin/layout.tsx on top of `requiredPermissions`; the API
   * enforces the owner allow-list independently.
   */
  ownerOnly?: boolean;
};

export type AdminNavGroup = Omit<NavGroup, 'items'> & {
  items: AdminNavItem[];
};

type AdminPageTitleRule = {
  prefix: string;
  title: string;
  exact?: boolean;
};

const iconClassName = 'w-5 h-5';

export const adminNavGroups: AdminNavGroup[] = [
  {
    label: 'Command Center',
    items: [
      { href: '/admin', label: 'Operations', icon: <LayoutDashboard className={iconClassName} />, exact: true },
      {
        href: '/admin/launch-readiness',
        label: 'Launch Readiness',
        icon: <Rocket className={iconClassName} />,
        matchPrefix: '/admin/launch-readiness',
        requiredPermissions: [AdminPermission.SystemAdmin],
      },
      {
        href: '/admin/alerts',
        label: 'Alerts',
        icon: <Bell className={iconClassName} />,
        matchPrefix: '/admin/alerts',
        requiredPermissions: [AdminPermission.SystemAdmin],
      },
      {
        href: '/admin/audit-logs',
        label: 'Audit Logs',
        icon: <ShieldCheck className={iconClassName} />,
        matchPrefix: '/admin/audit-logs',
        requiredPermissions: [AdminPermission.AuditLogs],
      },
      {
        href: '/admin/documentation-center',
        label: 'Documentation Center',
        icon: <FileCheck2 className={iconClassName} />,
        matchPrefix: '/admin/documentation-center',
        requiredPermissions: [AdminPermission.SystemAdmin],
      },
      {
        href: '/admin/security',
        label: 'Security',
        icon: <ShieldAlert className={iconClassName} />,
        matchPrefix: '/admin/security',
        requiredPermissions: [AdminPermission.SecurityRead],
      },
    ],
  },
  {
    label: 'Content & Exams',
    items: [
      {
        href: '/admin/content',
        label: 'Content Home',
        icon: <Library className={iconClassName} />,
        matchPrefix: '/admin/content',
        requiredPermissions: [
          AdminPermission.ContentRead,
          AdminPermission.ContentWrite,
          AdminPermission.ContentPublish,
          AdminPermission.ContentEditorReview,
          AdminPermission.ContentPublisherApproval,
        ],
      },
      {
        href: '/admin/content/reading',
        label: 'Reading',
        icon: <BookOpen className={iconClassName} />,
        matchPrefix: '/admin/content/reading',
        requiredPermissions: [AdminPermission.ContentRead],
      },
      {
        href: '/admin/content/listening',
        label: 'Listening',
        icon: <Headphones className={iconClassName} />,
        matchPrefix: '/admin/content/listening',
        requiredPermissions: [AdminPermission.ContentRead],
      },
      {
        href: '/admin/writing',
        label: 'Writing',
        icon: <BookOpenText className={iconClassName} />,
        matchPrefix: '/admin/writing',
        requiredPermissions: [
          AdminPermission.ContentRead,
          AdminPermission.ContentWrite,
          AdminPermission.QualityAnalytics,
          AdminPermission.AiConfig,
        ],
      },
      {
        href: '/admin/speaking',
        label: 'Speaking',
        icon: <Mic className={iconClassName} />,
        matchPrefix: '/admin/speaking',
        requiredPermissions: [
          AdminPermission.ContentRead,
          AdminPermission.ContentWrite,
          AdminPermission.ReviewOps,
          AdminPermission.QualityAnalytics,
          AdminPermission.ContentPublish,
        ],
      },
      {
        href: '/admin/content/mocks',
        label: 'Mocks',
        icon: <FileQuestion className={iconClassName} />,
        matchPrefix: '/admin/content/mocks',
        requiredPermissions: [AdminPermission.ContentRead],
      },
      {
        href: '/admin/content/videos',
        label: 'Video Library',
        icon: <Clapperboard className={iconClassName} />,
        matchPrefix: '/admin/content/videos',
        requiredPermissions: [AdminPermission.ContentRead],
      },
      {
        href: '/admin/recalls',
        label: 'Recalls',
        icon: <Brain className={iconClassName} />,
        matchPrefix: '/admin/recalls',
        requiredPermissions: [AdminPermission.ContentWrite],
      },
      {
        href: '/admin/content/materials',
        label: 'Materials',
        icon: <FolderOpen className={iconClassName} />,
        matchPrefix: '/admin/content/materials',
        requiredPermissions: [AdminPermission.ContentRead],
      },
      {
        href: '/admin/content/answer-reports',
        label: 'Answer reports',
        icon: <MessageSquare className={iconClassName} />,
        matchPrefix: '/admin/content/answer-reports',
        requiredPermissions: [AdminPermission.ContentRead],
      },
    ],
  },
  {
    label: 'Quality & Analytics',
    items: [
      {
        href: '/admin/review-ops',
        label: 'Review Ops',
        icon: <Activity className={iconClassName} />,
        matchPrefix: '/admin/review-ops',
        requiredPermissions: [AdminPermission.ReviewOps],
      },
      {
        href: '/admin/analytics/quality',
        label: 'Quality Analytics',
        icon: <TrendingUp className={iconClassName} />,
        matchPrefix: '/admin/analytics',
        requiredPermissions: [AdminPermission.QualityAnalytics],
      },
      {
        href: '/admin/criteria',
        label: 'Rubrics & Criteria',
        icon: <Target className={iconClassName} />,
        matchPrefix: '/admin/criteria',
        requiredPermissions: [AdminPermission.ContentRead],
      },
      {
        href: '/admin/rulebooks',
        label: 'Rulebooks',
        icon: <BookOpenText className={iconClassName} />,
        matchPrefix: '/admin/rulebooks',
        requiredPermissions: [AdminPermission.ContentRead],
      },
      {
        href: '/admin/conformance',
        label: 'Rulebook Conformance',
        icon: <Scale className={iconClassName} />,
        matchPrefix: '/admin/conformance',
        requiredPermissions: [AdminPermission.ContentRead],
      },
      {
        href: '/admin/escalations',
        label: 'Escalations',
        icon: <Scale className={iconClassName} />,
        matchPrefix: '/admin/escalations',
        requiredPermissions: [AdminPermission.SystemAdmin],
      },
    ],
  },
  {
    label: 'People & Access',
    items: [
      {
        href: '/admin/users',
        label: 'User Management',
        icon: <Users className={iconClassName} />,
        matchPrefix: '/admin/users',
        requiredPermissions: [AdminPermission.UsersRead],
      },
      {
        href: '/admin/readiness',
        label: 'Learner Readiness',
        icon: <TrendingUp className={iconClassName} />,
        matchPrefix: '/admin/readiness',
        requiredPermissions: [AdminPermission.LearnerRead],
      },
      {
        href: '/admin/policies/reading/users',
        label: 'Reading Overrides',
        icon: <UserCog className={iconClassName} />,
        matchPrefix: '/admin/policies/reading',
        requiredPermissions: [AdminPermission.UsersWrite],
      },
      {
        href: '/admin/community',
        label: 'Community',
        icon: <Users className={iconClassName} />,
        matchPrefix: '/admin/community',
        requiredPermissions: [AdminPermission.SystemAdmin],
      },
      {
        href: '/admin/study-plan-templates',
        label: 'Study Plan Templates',
        icon: <CalendarDays className={iconClassName} />,
        matchPrefix: '/admin/study-plan-templates',
        requiredPermissions: [AdminPermission.ContentRead],
      },
    ],
  },
  {
    label: 'AI & Automation',
    items: [
      {
        href: '/admin/ai-usage',
        label: 'AI/API Usage & Billing',
        icon: <Cpu className={iconClassName} />,
        matchPrefix: '/admin/ai-usage',
        requiredPermissions: [AdminPermission.AiConfig],
      },
      {
        href: '/admin/ai-config',
        label: 'AI Eval Config',
        icon: <BrainCircuit className={iconClassName} />,
        matchPrefix: '/admin/ai-config',
        requiredPermissions: [AdminPermission.AiConfig],
      },
      {
        href: '/admin/ai-providers',
        label: 'AI Providers',
        icon: <Server className={iconClassName} />,
        matchPrefix: '/admin/ai-providers',
        requiredPermissions: [AdminPermission.AiConfig],
      },
      {
        href: '/admin/ai-providers/typesafe',
        label: 'TypeSafe / Jev',
        icon: <Activity className={iconClassName} />,
        matchPrefix: '/admin/ai-providers/typesafe',
        requiredPermissions: [AdminPermission.AiConfig],
      },
      {
        href: '/admin/ai-pipelines',
        label: 'AI Pipelines',
        icon: <Cpu className={iconClassName} />,
        matchPrefix: '/admin/ai-pipelines',
        requiredPermissions: [AdminPermission.AiConfig],
      },
      {
        href: '/admin/writing-ai',
        label: 'Writing AI Provider',
        icon: <Cpu className={iconClassName} />,
        matchPrefix: '/admin/writing-ai',
        requiredPermissions: [AdminPermission.AiConfig],
      },
      {
        href: '/admin/voice-design',
        label: 'Voice Design',
        icon: <Sparkles className={iconClassName} />,
        matchPrefix: '/admin/voice-design',
        requiredPermissions: [AdminPermission.AiConfig],
      },
      {
        href: '/admin/companion/access',
        label: 'Learning Companion',
        icon: <MessageSquare className={iconClassName} />,
        matchPrefix: '/admin/companion',
        requiredPermissions: [AdminPermission.AiConfig],
      },
      // Where the owner chooses which model/provider powers Sami (candidates, admins, tutors) and
      // reads provider usage and the model comparison. Previously reachable only by typing the URL.
      {
        href: '/admin/ai-assistant/config',
        label: 'Sami Model & Provider',
        icon: <Cpu className={iconClassName} />,
        matchPrefix: '/admin/ai-assistant/config',
        requiredPermissions: [AdminPermission.AiConfig],
      },
      {
        href: '/admin/ai-assistant/analytics',
        label: 'Sami Usage & Model Comparison',
        icon: <Gauge className={iconClassName} />,
        matchPrefix: '/admin/ai-assistant/analytics',
        requiredPermissions: [AdminPermission.AiConfig],
      },
      // SAMI §13.2 operator dashboards (F-127/F-128/F-129). Listed separately
      // rather than nested under the access page: they answer a different
      // question (what the companion got wrong, and what it had no source for)
      // from the same permission surface.
      {
        href: '/admin/companion/quality',
        label: 'Companion Quality (F-127)',
        icon: <Gauge className={iconClassName} />,
        matchPrefix: '/admin/companion/quality',
        requiredPermissions: [AdminPermission.AiConfig],
      },
      {
        href: '/admin/companion/content-gaps',
        label: 'Companion Content Gaps (F-128)',
        icon: <FileQuestion className={iconClassName} />,
        matchPrefix: '/admin/companion/content-gaps',
        requiredPermissions: [AdminPermission.AiConfig],
      },
      {
        href: '/admin/companion/teaching-gaps',
        label: 'Companion Teaching Gaps (F-129)',
        icon: <TrendingUp className={iconClassName} />,
        matchPrefix: '/admin/companion/teaching-gaps',
        requiredPermissions: [AdminPermission.AiConfig],
      },
      // Sami's canonical intent bank and resource registry: routes, unresolved questions, wrong-link
      // reports and the on-demand regression pack. Same AI-config permission as the dashboards above.
      {
        href: '/admin/companion/navigation',
        label: 'Sami Navigation',
        icon: <Compass className={iconClassName} />,
        matchPrefix: '/admin/companion/navigation',
        requiredPermissions: [AdminPermission.AiConfig],
      },
      // The corpus register plus the F-028 effective-dated override audit view:
      // which source version was live in which window, and why each approval or
      // retirement was taken. Reads the same governance acts the approval gate
      // writes.
      {
        href: '/admin/companion/sources',
        label: 'Knowledge Sources (F-028)',
        icon: <Library className={iconClassName} />,
        matchPrefix: '/admin/companion/sources',
        requiredPermissions: [AdminPermission.AiConfig],
      },
      // On-demand live run of the 200 canonical questions against production Sami (calls the paid
      // provider; explicit confirmation; never scheduled, never CI). Not the Self-check above.
      {
        href: '/admin/ai-assistant/sami-live-run',
        label: 'Sami Live Response Run',
        icon: <Activity className={iconClassName} />,
        matchPrefix: '/admin/ai-assistant/sami-live-run',
        requiredPermissions: [AdminPermission.AiConfig],
      },
      {
        href: '/admin/notifications',
        label: 'Notifications',
        icon: <Bell className={iconClassName} />,
        matchPrefix: '/admin/notifications',
        requiredPermissions: [AdminPermission.Notifications],
      },
      {
        href: '/admin/webhooks',
        label: 'Webhooks',
        icon: <Webhook className={iconClassName} />,
        matchPrefix: '/admin/webhooks',
        requiredPermissions: [AdminPermission.SystemAdmin],
      },
      {
        href: '/admin/agent-console',
        label: 'Agent Console',
        icon: <Bot className={iconClassName} />,
        matchPrefix: '/admin/agent-console',
        requiredPermissions: [AdminPermission.SystemAdmin],
        ownerOnly: true,
      },
    ],
  },
  {
    label: 'Commerce & Settings',
    items: [
      {
        href: '/admin/billing',
        label: 'Billing Ops',
        icon: <CreditCard className={iconClassName} />,
        matchPrefix: '/admin/billing',
        requiredPermissions: [AdminPermission.BillingRead],
      },
      {
        href: '/admin/billing/pricing',
        label: 'Pricing',
        icon: <CreditCard className={iconClassName} />,
        matchPrefix: '/admin/billing/pricing',
        requiredPermissions: [AdminPermission.BillingRead],
      },
      {
        href: '/admin/billing/storefront',
        label: 'Catalog Storefront',
        icon: <Store className={iconClassName} />,
        matchPrefix: '/admin/billing/storefront',
        requiredPermissions: [AdminPermission.BillingRead],
      },
      {
        href: '/admin/billing/subscriptions-packages',
        label: 'Subscriptions & Packages',
        icon: <Package className={iconClassName} />,
        matchPrefix: '/admin/billing/subscriptions-packages',
        requiredPermissions: [AdminPermission.BillingRead],
      },
      {
        href: '/admin/billing/sami-pricing',
        label: 'Sami Pricing',
        icon: <CreditCard className={iconClassName} />,
        matchPrefix: '/admin/billing/sami-pricing',
        requiredPermissions: [AdminPermission.BillingRead],
      },
      {
        href: '/admin/billing/manual-payments',
        label: 'Orders & Payments',
        icon: <Receipt className={iconClassName} />,
        matchPrefix: '/admin/billing/manual-payments',
        requiredPermissions: [AdminPermission.BillingRead],
      },
      {
        href: '/admin/billing/payment-methods',
        label: 'Payment Methods',
        icon: <CreditCard className={iconClassName} />,
        matchPrefix: '/admin/billing/payment-methods',
        requiredPermissions: [AdminPermission.BillingRead],
      },
      {
        href: '/admin/billing/payment-gateways',
        label: 'Payment Gateways',
        icon: <CreditCard className={iconClassName} />,
        matchPrefix: '/admin/billing/payment-gateways',
        requiredPermissions: [AdminPermission.BillingRead],
      },
      {
        href: '/admin/billing/stripe-accounts',
        label: 'Stripe Accounts',
        icon: <CreditCard className={iconClassName} />,
        matchPrefix: '/admin/billing/stripe-accounts',
        requiredPermissions: [AdminPermission.BillingRead],
      },
      // F-132 — revenue versus AI cost on one cash-basis window; the cost
      // legs with no backing table are reported missing, never as zero.
      {
        href: '/admin/billing/contribution',
        label: 'Contribution (F-132)',
        icon: <TrendingUp className={iconClassName} />,
        matchPrefix: '/admin/billing/contribution',
        requiredPermissions: [AdminPermission.BillingRead],
      },
      {
        href: '/admin/freeze',
        label: 'Subscription Freezes',
        icon: <CreditCard className={iconClassName} />,
        matchPrefix: '/admin/freeze',
        requiredPermissions: [
          AdminPermission.BillingRead,
          AdminPermission.BillingWrite,
          AdminPermission.UsersRead,
          AdminPermission.UsersWrite,
        ],
      },
      {
        href: '/admin/signup-catalog',
        label: 'Signup Catalog',
        icon: <Library className={iconClassName} />,
        matchPrefix: '/admin/signup-catalog',
        requiredPermissions: [AdminPermission.ContentRead],
      },
      {
        href: '/admin/flags',
        label: 'Feature Flags',
        icon: <Flag className={iconClassName} />,
        matchPrefix: '/admin/flags',
        requiredPermissions: [AdminPermission.FeatureFlags],
      },
      {
        href: '/admin/settings',
        label: 'Runtime Settings',
        icon: <Cog className={iconClassName} />,
        matchPrefix: '/admin/settings',
        requiredPermissions: [AdminPermission.SystemAdmin],
      },
    ],
  },
];

export const adminNavItems: AdminNavItem[] = adminNavGroups.flatMap((group) => group.items);

// Short bottom-nav labels: six items share a phone-width bar, so the full
// sidebar labels ("AI/API Usage & Billing") clipped and wrapped at 360px.
const ADMIN_MOBILE_NAV: ReadonlyArray<[href: string, mobileLabel: string]> = [
  ['/admin', 'Ops'],
  ['/admin/content', 'Content'],
  ['/admin/review-ops', 'Reviews'],
  ['/admin/users', 'Users'],
  ['/admin/ai-usage', 'AI usage'],
  ['/admin/billing', 'Billing'],
];

export const adminMobileNavItems: AdminNavItem[] = ADMIN_MOBILE_NAV.map(([href, mobileLabel]) => ({
  ...adminNavItems.find((item) => item.href === href)!,
  mobileLabel,
}));

export const adminMobileMenuSections: MobileMenuSection[] = adminNavGroups.map((group) => ({
  label: group.label,
  items: group.items,
}));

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
  { prefix: '/admin/content/videos/categories', title: 'Video Categories' },
  { prefix: '/admin/content/videos/analytics', title: 'Video Analytics' },
  { prefix: '/admin/content/videos', title: 'Video Library' },
  { prefix: '/admin/content/writing', title: 'Writing' },
  { prefix: '/admin/content/speaking/shared-resources', title: 'Speaking Shared Resources' },
  { prefix: '/admin/content/scoring-system', title: 'Scoring System' },
  { prefix: '/admin/content/result-templates', title: 'Result Templates' },
  { prefix: '/admin/content/vocabulary/recall-set-tags', title: 'Recall Set Tags' },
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
