import type {NextConfig} from 'next';
import createNextIntlPlugin from 'next-intl/plugin';

// Wraps the Next config so server components can call `useTranslations` / `getTranslations`.
// `i18n.ts` at the repo root resolves the active locale from the `lang` cookie or
// `Accept-Language` header per request. The wrapper does not introduce locale-prefixed
// URLs — i18n here is content-only so existing routes stay untouched.
const withNextIntl = createNextIntlPlugin('./i18n.ts');

// NOTE: Content-Security-Policy is emitted by proxy.ts on a per-request basis
// so each response carries a unique nonce. Do NOT add a CSP here — a static CSP
// would either override the nonced one (bad) or be overridden by it (dead code).
// API-origin resolution likewise moved to proxy.ts to co-locate with connect-src.

const readNextBuildWorkers = () => {
  const rawValue = process.env.NEXT_BUILD_WORKERS;
  if (!rawValue) return undefined;

  const parsedValue = Number.parseInt(rawValue, 10);
  return Number.isFinite(parsedValue) && parsedValue > 0 ? parsedValue : undefined;
};

const nextBuildWorkers = readNextBuildWorkers();

const nextConfig: NextConfig = {
  // Build provenance stamp surfaced by the on-device runtime diagnostics
  // overlay (components/mobile/runtime-diagnostics.tsx): answers "which deploy
  // is this shell actually executing" when a device reports a bug the current
  // bundle should have fixed. GITHUB_SHA is set by every GitHub Actions build;
  // local builds fall back to 'dev'.
  env: {
    NEXT_PUBLIC_DEPLOY_SHA: process.env.GITHUB_SHA ?? 'dev',
  },
  experimental: {
    turbopackFileSystemCacheForBuild: true,
    // FE-038: rewrite barrel imports (lucide-react is imported by ~250 files,
    // plus tabler/recharts/motion) to deep imports so unused members tree-shake
    // out of each route bundle.
    optimizePackageImports: ['lucide-react', 'recharts', 'motion'],
    ...(nextBuildWorkers ? { cpus: nextBuildWorkers } : {}),
  },
  reactStrictMode: true,
  typescript: { ignoreBuildErrors: true },
  images: {
    remotePatterns: [],
  },
  output: 'standalone',
  // next-intl bundles live under messages/ and are dynamically imported in
  // i18n.ts. Next.js' file-tracing misses them in standalone builds (the
  // bundler resolves the dynamic specifier statically but the JSON
  // assets are not copied into .next/standalone). Force-include them so
  // every server-rendered page in the container can resolve translations.
  outputFileTracingIncludes: {
    '/**': ['./messages/**/*.json', './i18n.ts'],
  },
  async redirects() {
    // Phase 2 of the Content Hub consolidation: every legacy /admin/<area>
    // route now lives under /admin/content/<area>. Permanent redirects keep
    // bookmarks, audit-trail URLs, emails, and tests working.
    const moves: Array<[string, string]> = [
      ['/admin/content-papers', '/admin/content/papers'],
      ['/admin/content-hierarchy', '/admin/content/hierarchy'],
      ['/admin/content-import', '/admin/content/import'],
      ['/admin/content-generation', '/admin/content/generation'],
      ['/admin/content-analytics', '/admin/content/analytics'],
      ['/admin/content-quality', '/admin/content/quality'],
      ['/admin/grammar', '/admin/content/grammar'],
      ['/admin/pronunciation', '/admin/content/pronunciation'],
      ['/admin/strategies', '/admin/content/strategies'],
      ['/admin/media', '/admin/content/media'],
      ['/admin/dedup', '/admin/content/dedup'],
      ['/admin/publish-requests', '/admin/content/publish-requests'],
    ];
    return moves.flatMap(([source, destination]) => [
      { source, destination, permanent: true },
      { source: `${source}/:path*`, destination: `${destination}/:path*`, permanent: true },
    ]).concat([
      // Legacy Video Lessons → Video Library. Old /lessons/{id} ids don't
      // exist in the new library, so deep links land on the library home.
      // Kept temporary (307) until the legacy tables are dropped.
      { source: '/lessons', destination: '/videos', permanent: false },
      { source: '/lessons/:path*', destination: '/videos', permanent: false },
      // Recalls consolidation — see docs/RECALLS-MODULE-PLAN.md.
      // Only the bare landing routes redirect; deeper /vocabulary/* tooling
      // pages remain accessible until their feature parity ships under /recalls.
      { source: '/vocabulary', destination: '/recalls/words', permanent: true },
      { source: '/vocabulary/browse', destination: '/recalls/words', permanent: true },
      { source: '/vocabulary/flashcards', destination: '/recalls/words', permanent: true },
      { source: '/vocabulary/quiz', destination: '/recalls/words', permanent: true },
      { source: '/review', destination: '/recalls/words', permanent: true },
      // Convenience redirects for common shorthand URLs
      { source: '/goal', destination: '/goals', permanent: true },
      { source: '/boost', destination: '/#boost', permanent: false },
      // Writing "Revise & Resubmit" is retired: old bookmarks and in-flight links
      // to the revise page land on that letter's result instead of a 404.
      { source: '/writing/submissions/:id/revise', destination: '/writing/submissions/:id/results', permanent: false },
      // Admin Billing consolidation: catalog editors live as tabs of Pricing, payment setup on one
      // Payments page, orders + refunds on one Orders page. Temporary (307) while the layout settles;
      // the query string (?code=, ?tab=fulfilment ...) is carried over, and backend alert links
      // (AdminAlertService) keep working. The coupon detail page /coupons/:code is not moved.
      { source: '/admin/billing/storefront', destination: '/admin/billing/pricing?tab=storefront', permanent: false },
      { source: '/admin/billing/subscriptions-packages', destination: '/admin/billing/pricing?tab=packages', permanent: false },
      { source: '/admin/billing/coupons', destination: '/admin/billing/pricing?tab=coupons', permanent: false },
      { source: '/admin/billing/payment-gateways', destination: '/admin/billing/payments?view=gateways', permanent: false },
      { source: '/admin/billing/payment-methods', destination: '/admin/billing/payments?view=methods', permanent: false },
      { source: '/admin/billing/stripe-accounts', destination: '/admin/billing/payments?view=stripe', permanent: false },
      { source: '/admin/billing/bank-accounts', destination: '/admin/billing/payments?view=bank', permanent: false },
      { source: '/admin/billing/gateway-routes', destination: '/admin/billing/payments?view=routes', permanent: false },
      { source: '/admin/billing/manual-payments', destination: '/admin/billing/orders?view=orders', permanent: false },
      { source: '/admin/billing/refunds', destination: '/admin/billing/orders?view=refunds', permanent: false },
      // Admin AI consolidation: every Sami page is a tab of /admin/ai/sami; feature routes, UBAG and
      // evaluation config are tabs of /admin/ai/routing. Exact paths only, so the thread detail page
      // /admin/ai-assistant/threads/:id is not moved.
      { source: '/admin/ai-assistant', destination: '/admin/ai/sami?view=overview', permanent: false },
      { source: '/admin/ai-assistant/threads', destination: '/admin/ai/sami?view=threads', permanent: false },
      { source: '/admin/ai-assistant/config', destination: '/admin/ai/sami?view=model', permanent: false },
      { source: '/admin/ai-assistant/analytics', destination: '/admin/ai/sami?view=usage', permanent: false },
      { source: '/admin/ai-assistant/sami-live-run', destination: '/admin/ai/sami?view=live', permanent: false },
      { source: '/admin/companion/access', destination: '/admin/ai/sami?view=access', permanent: false },
      { source: '/admin/companion/quality', destination: '/admin/ai/sami?view=quality', permanent: false },
      { source: '/admin/companion/content-gaps', destination: '/admin/ai/sami?view=gaps', permanent: false },
      { source: '/admin/companion/teaching-gaps', destination: '/admin/ai/sami?view=gaps', permanent: false },
      { source: '/admin/companion/navigation', destination: '/admin/ai/sami?view=navigation', permanent: false },
      { source: '/admin/companion/sources', destination: '/admin/ai/sami?view=sources', permanent: false },
      { source: '/admin/ai-config', destination: '/admin/ai/routing?view=eval', permanent: false },
      { source: '/admin/ai-providers/ubag', destination: '/admin/ai/routing?view=ubag', permanent: false },
      // Admin Review consolidation: every calibration view is a tab of /admin/review/calibration; quality
      // analytics, Reading reviews/cohort and placement are tabs of /admin/review/quality. Exact paths
      // only, so grader-calibration detail/run pages and Reading attempt/paper pages are not moved.
      { source: '/admin/calibration/speaking', destination: '/admin/review/calibration?view=speaking', permanent: false },
      { source: '/admin/speaking/grader-calibration', destination: '/admin/review/calibration?view=graders', permanent: false },
      { source: '/admin/speaking/grader-calibration/runs', destination: '/admin/review/calibration?view=runs', permanent: false },
      { source: '/admin/private-speaking/calibration', destination: '/admin/review/calibration?view=private', permanent: false },
      { source: '/admin/writing/calibration', destination: '/admin/review/calibration?view=writing', permanent: false },
      { source: '/admin/analytics/quality', destination: '/admin/review/quality?view=quality', permanent: false },
      { source: '/admin/reading/assignments', destination: '/admin/review/quality?view=reading', permanent: false },
      { source: '/admin/reading/cohort', destination: '/admin/review/quality?view=cohort', permanent: false },
      { source: '/admin/placement', destination: '/admin/review/quality?view=placement', permanent: false },
      // Admin Content consolidation: every import is a tab of /admin/content/import and every AI draft
      // generator a tab of /admin/content/ai-draft (the two Writing draft pages were the same generator).
      { source: '/admin/content/papers/import', destination: '/admin/content/import?view=papers', permanent: false },
      { source: '/admin/content/imports/real-content-folder', destination: '/admin/content/import?view=folder', permanent: false },
      { source: '/admin/content/vocabulary/import', destination: '/admin/content/import?view=vocabulary', permanent: false },
      { source: '/admin/content/speaking/role-play-cards/import', destination: '/admin/content/import?view=cards', permanent: false },
      { source: '/admin/writing/ai-draft', destination: '/admin/content/ai-draft?view=writing', permanent: false },
      { source: '/admin/content/writing/ai-draft', destination: '/admin/content/ai-draft?view=writing', permanent: false },
      { source: '/admin/content/vocabulary/ai-draft', destination: '/admin/content/ai-draft?view=vocabulary', permanent: false },
      { source: '/admin/content/grammar/ai-draft', destination: '/admin/content/ai-draft?view=grammar', permanent: false },
      { source: '/admin/content/pronunciation/ai-draft', destination: '/admin/content/ai-draft?view=pronunciation', permanent: false },
      { source: '/admin/content/speaking/drills/ai-draft', destination: '/admin/content/ai-draft?view=drills', permanent: false },
      { source: '/admin/content/speaking/role-play-cards/ai-draft', destination: '/admin/content/ai-draft?view=cards', permanent: false },
      // Admin People + System consolidation: Health (alerts, launch, ultimate readiness), learning analytics,
      // revenue, sponsors and notification templates are hub tabs. Exact paths only, so the Listening
      // question deep-dive pages are not moved.
      { source: '/admin/alerts', destination: '/admin/system/health?view=alerts', permanent: false },
      { source: '/admin/launch-readiness', destination: '/admin/system/health?view=launch', permanent: false },
      { source: '/admin/ultimate-readiness', destination: '/admin/system/health?view=ultimate', permanent: false },
      { source: '/admin/business-intelligence', destination: '/admin/review/analytics?view=overview', permanent: false },
      { source: '/admin/analytics/cohort', destination: '/admin/review/analytics?view=cohort', permanent: false },
      { source: '/admin/analytics/content-effectiveness', destination: '/admin/review/analytics?view=content', permanent: false },
      { source: '/admin/analytics/expert-efficiency', destination: '/admin/review/analytics?view=tutors', permanent: false },
      { source: '/admin/analytics/listening', destination: '/admin/review/analytics?view=listening', permanent: false },
      { source: '/admin/analytics/reading', destination: '/admin/review/analytics?view=reading', permanent: false },
      { source: '/admin/analytics/speaking', destination: '/admin/review/analytics?view=speaking', permanent: false },
      { source: '/admin/analytics/mocks', destination: '/admin/review/analytics?view=mocks', permanent: false },
      { source: '/admin/billing/analytics', destination: '/admin/billing/revenue?view=analytics', permanent: false },
      { source: '/admin/billing/metrics', destination: '/admin/billing/revenue?view=metrics', permanent: false },
      { source: '/admin/analytics/subscription-health', destination: '/admin/billing/revenue?view=subscriptions', permanent: false },
      { source: '/admin/billing/contribution', destination: '/admin/billing/revenue?view=contribution', permanent: false },
      { source: '/admin/institutions', destination: '/admin/people/sponsors?view=institutions', permanent: false },
      { source: '/admin/enterprise', destination: '/admin/people/sponsors?view=enterprise', permanent: false },
      { source: '/admin/billing/notification-templates', destination: '/admin/notifications/templates?view=billing', permanent: false },
      // Admin cleanup: pages that only redirected are now plain config redirects.
      { source: '/admin/analytics', destination: '/admin/review/quality', permanent: false },
      { source: '/admin/calibration', destination: '/admin/review/calibration', permanent: false },
      { source: '/admin/recalls', destination: '/admin/content/import?view=vocabulary', permanent: false },
      { source: '/admin/recalls/bulk-upload', destination: '/admin/content/import?view=vocabulary', permanent: false },
      { source: '/admin/billing/wallet-tiers', destination: '/admin/billing/pricing?tab=wallet', permanent: false },
      { source: '/admin/experts', destination: '/admin/users?tab=tutors', permanent: false },
      { source: '/admin/learners', destination: '/admin/users?tab=learners', permanent: false },
      { source: '/admin/permissions', destination: '/admin/users?tab=admins', permanent: false },
      { source: '/admin/roles', destination: '/admin/users?tab=admins', permanent: false },
      { source: '/admin/onboarding', destination: '/admin/onboarding/interlocutor', permanent: false },
      { source: '/admin/taxonomy', destination: '/admin/signup-catalog?tab=professions', permanent: false },
      { source: '/admin/content/speaking/mock-sets', destination: '/admin/speaking', permanent: false },
      { source: '/admin/content/speaking/shared-resources', destination: '/admin/speaking', permanent: false },
      // The old role-play card editor is retired: cards open in the Speaking wizard (same cards, same API),
      // which now also has Archive, Duplicate and Preview. Static siblings above (ai-draft, import) match first.
      { source: '/admin/content/speaking/role-play-cards', destination: '/admin/speaking', permanent: false },
      { source: '/admin/content/speaking/role-play-cards/new', destination: '/admin/speaking/cards/new', permanent: false },
      { source: '/admin/content/speaking/role-play-cards/:id/preview', destination: '/admin/speaking/card-preview/:id', permanent: false },
      { source: '/admin/content/speaking/role-play-cards/:id/interlocutor', destination: '/admin/speaking/cards/:id/interlocutor', permanent: false },
      { source: '/admin/content/speaking/role-play-cards/:id', destination: '/admin/speaking/cards/:id', permanent: false },
      // One paper Preview: the Reading and Listening preview pages were merged into the papers preview,
      // which picks the view from the paper's subtest.
      { source: '/admin/content/reading/:paperId/preview', destination: '/admin/content/papers/:paperId/preview', permanent: false },
      { source: '/admin/content/listening/:paperId/preview', destination: '/admin/content/papers/:paperId/preview', permanent: false },
    ]);
  },
  async headers() {
    return [
      {
        source: '/(.*)',
        headers: [
          { key: 'X-Content-Type-Options', value: 'nosniff' },
          { key: 'X-Frame-Options', value: 'DENY' },
          { key: 'Referrer-Policy', value: 'strict-origin-when-cross-origin' },
          { key: 'Permissions-Policy', value: 'camera=(self), microphone=(self), geolocation=()' },
          // Content-Security-Policy is set dynamically by proxy.ts (nonce-based).
        ],
      },
    ];
  },
  serverExternalPackages: ['wavesurfer.js'],
};

export default withNextIntl(nextConfig);
