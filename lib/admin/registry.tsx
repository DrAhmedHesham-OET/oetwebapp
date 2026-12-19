import type { ReactNode } from 'react';
import { ClipboardCheck, Cog, LayoutDashboard, Library, Sparkles, Users, ListChecks } from 'lucide-react';
import { getAdminRoutePermissions, hasPermission } from '@/lib/admin-permissions';

/**
 * One list of every admin page: the 6-item menu, the section tab strip, the section
 * overview cards and the Ctrl/⌘K palette all read it. Permissions are NOT stored here —
 * they come from the existing gate (`adminRoutePermissionMap` / the old nav item), so
 * moving a page between sections can never loosen who may open it.
 *
 * Every static `app/admin/**\/page.tsx` needs an entry; `scripts/admin/verify-admin-registry.mjs`
 * (run by ship:gate) fails the push otherwise. Dynamic pages resolve to their parent by prefix.
 */

export type AdminSectionId = 'home' | 'review' | 'content' | 'people' | 'ai' | 'system' | 'qa';

/**
 * overview — the section landing, shown as an icon-only first tab.
 * tab      — a labelled tab in the strip (keep ≤6 per section).
 * more     — listed in the strip's "More" menu (keep it short and curated).
 * page     — reachable from the section overview and search only.
 * hidden   — redirect stub or dynamic-route parent; never listed.
 */
export type AdminPageKind = 'overview' | 'tab' | 'more' | 'page' | 'hidden';

export interface AdminPage {
  href: string;
  section: AdminSectionId;
  kind: AdminPageKind;
  /** Full name, shown in search and on overview cards. */
  label: string;
  /** Short tab text. */
  tab?: string;
  /** Extra palette search words; never rendered. */
  keywords?: string;
  ownerOnly?: boolean;
}

export interface AdminSection {
  id: AdminSectionId;
  label: string;
  /** Bottom-nav label, 6 characters or fewer. */
  mobileLabel: string;
  /** Section landing page. */
  href: string;
  icon: ReactNode;
}

const iconClassName = 'w-5 h-5';

export const ADMIN_SECTIONS: readonly AdminSection[] = [
  { id: 'home', label: 'Home', mobileLabel: 'Home', href: '/admin', icon: <LayoutDashboard className={iconClassName} /> },
  { id: 'review', label: 'Review', mobileLabel: 'Review', href: '/admin/review', icon: <ClipboardCheck className={iconClassName} /> },
  { id: 'content', label: 'Content', mobileLabel: 'Content', href: '/admin/content', icon: <Library className={iconClassName} /> },
  { id: 'people', label: 'People & Billing', mobileLabel: 'People', href: '/admin/people', icon: <Users className={iconClassName} /> },
  { id: 'ai', label: 'AI', mobileLabel: 'AI', href: '/admin/ai', icon: <Sparkles className={iconClassName} /> },
  { id: 'system', label: 'System', mobileLabel: 'System', href: '/admin/system', icon: <Cog className={iconClassName} /> },
  { id: 'qa', label: 'QA', mobileLabel: 'QA', href: '/admin/qa', icon: <ListChecks className={iconClassName} /> },
];

type S = AdminSectionId;
const ov = (section: S, href: string, label: string): AdminPage => ({ section, href, kind: 'overview', label });
const tab = (section: S, href: string, tabLabel: string, label: string, keywords?: string): AdminPage => ({
  section, href, kind: 'tab', tab: tabLabel, label, keywords,
});
const more = (section: S, href: string, label: string, keywords?: string): AdminPage => ({ section, href, kind: 'more', label, keywords });
const page = (section: S, href: string, label: string, keywords?: string): AdminPage => ({ section, href, kind: 'page', label, keywords });
const hid = (section: S, href: string): AdminPage => ({ section, href, kind: 'hidden', label: href });

export const ADMIN_PAGES: readonly AdminPage[] = [
  // Home
  tab('home', '/admin', 'Home', 'Operations', 'dashboard overview attention today'),

  // Review
  ov('review', '/admin/review', 'Review overview'),
  tab('review', '/admin/review-ops', 'Queue', 'Review queue', 'review operations backlog overdue grading writing speaking'),
  tab('review', '/admin/escalations', 'Escalations', 'Escalations', 'ai human divergence score disagreement'),
  tab('review', '/admin/review/calibration', 'Calibration', 'Calibration', 'speaking tutor drift gold samples grader runs private writing letters'),
  tab('review', '/admin/review/quality', 'Quality', 'Quality', 'analytics risk cases agreement confidence reading reviews cohort placement'),
  tab('review', '/admin/review/analytics', 'Analytics', 'Analytics', 'business intelligence cohorts content effectiveness tutor efficiency listening reading speaking mocks'),
  tab('review', '/admin/private-speaking', 'Private', 'Private speaking', 'sessions tutors bookings'),
  more('review', '/admin/sla-health', 'SLA health', 'review sla compliance capacity'),
  more('review', '/admin/onboarding/interlocutor', 'Interlocutor onboarding'),
  // Deep links into the Calibration and Quality tabs: searchable and listed on the overview, never in the strip.
  page('review', '/admin/review/calibration?view=speaking', 'Speaking calibration', 'tutor drift gold samples'),
  page('review', '/admin/review/calibration?view=graders', 'Grader calibration', 'ai grader gold marks'),
  page('review', '/admin/review/calibration?view=runs', 'Grader calibration runs', 'comparison ai results'),
  page('review', '/admin/review/calibration?view=private', 'Private speaking calibration', 'tutor drift'),
  page('review', '/admin/review/calibration?view=writing', 'Writing calibration', 'letters'),
  page('review', '/admin/review/quality?view=quality', 'Quality analytics', 'risk cases agreement confidence'),
  page('review', '/admin/review/quality?view=reading', 'Reading reviews', 'tutor review assignments'),
  page('review', '/admin/review/quality?view=cohort', 'Reading cohort'),
  page('review', '/admin/review/quality?view=placement', 'Placement responses', 'placement audio re-rate review'),
  page('review', '/admin/review/analytics?view=overview', 'Business intelligence', 'bi overview'),
  page('review', '/admin/review/analytics?view=cohort', 'Cohort analytics', 'learner cohorts'),
  page('review', '/admin/review/analytics?view=content', 'Content effectiveness'),
  page('review', '/admin/review/analytics?view=tutors', 'Expert efficiency', 'tutor throughput'),
  page('review', '/admin/review/analytics?view=listening', 'Listening analytics'),
  page('review', '/admin/review/analytics?view=reading', 'Reading analytics'),
  page('review', '/admin/review/analytics?view=speaking', 'Speaking analytics'),
  page('review', '/admin/review/analytics?view=mocks', 'Mocks analytics'),
  page('review', '/admin/speaking/recordings/audit', 'Recordings audit'),
  page('review', '/admin/onboarding/interlocutor/modules', 'Interlocutor modules'),
  // Deep links into the Review queue and Private speaking tabs.
  page('review', '/admin/review-ops?tab=failed', 'Failed reviews', 'recovery reopen'),
  page('review', '/admin/review-ops?tab=stuck', 'Stuck reviews', 'intervention cancel'),
  page('review', '/admin/review-ops?tab=jobs', 'Failed review jobs', 'background pipeline'),
  page('review', '/admin/private-speaking?tab=config', 'Private speaking settings', 'price slot reminders reschedule'),
  page('review', '/admin/private-speaking?tab=tutors', 'Private speaking tutors', 'availability profiles'),
  page('review', '/admin/private-speaking?tab=bookings', 'Private speaking bookings', 'refund reschedule export no-show'),
  page('review', '/admin/private-speaking?tab=audit', 'Private speaking audit', 'logs'),
  // Prefixes kept so the dynamic detail pages stay inside Review.
  hid('review', '/admin/speaking/grader-calibration'),
  hid('review', '/admin/analytics/listening'),
  hid('review', '/admin/reading/papers'),
  hid('review', '/admin/reading/attempts'),

  // Content
  ov('content', '/admin/content', 'Content home'),
  tab('content', '/admin/content/reading', 'Reading', 'Reading papers', 'reading parts questions'),
  tab('content', '/admin/content/listening', 'Listening', 'Listening papers', 'listening audio parts'),
  tab('content', '/admin/writing', 'Writing', 'Writing', 'writing tasks letters model answers'),
  tab('content', '/admin/speaking', 'Speaking', 'Speaking', 'role play cards mock sets'),
  tab('content', '/admin/content/mocks', 'Mocks', 'Mock tests', 'mock bundles bookings'),
  tab('content', '/admin/content/videos', 'Videos', 'Video library', 'videos bunny collections'),
  more('content', '/admin/content/materials', 'Materials'),
  more('content', '/admin/content/answer-reports', 'Answer reports'),
  more('content', '/admin/content/papers', 'All papers', 'papers library'),
  more('content', '/admin/content/vocabulary', 'Vocabulary', 'recalls words'),
  more('content', '/admin/content/grammar', 'Grammar'),
  more('content', '/admin/content/pronunciation', 'Pronunciation'),
  more('content', '/admin/content/conversation', 'Conversation'),
  more('content', '/admin/content/strategies', 'Strategy guides'),
  more('content', '/admin/content/import', 'Import', 'upload csv zip bulk papers vocabulary role-play cards real content folder'),
  more('content', '/admin/content/ai-draft', 'AI draft', 'generate writing vocabulary grammar pronunciation drills role-play cards'),
  more('content', '/admin/criteria', 'Rubrics & criteria'),
  more('content', '/admin/rulebooks', 'Rulebooks'),
  more('content', '/admin/study-plan-templates', 'Study plan templates'),
  more('content', '/admin/signup-catalog', 'Exam types & professions', 'signup catalog'),
  // Deep links into the Materials tabs: searchable and listed on the overview, never in the strip.
  page('content', '/admin/content/materials?tab=course', 'Course materials', 'profession map general english listening reading writing speaking'),
  page('content', '/admin/content/materials?tab=folders', 'Material folders', 'folder tree files publish audience advanced'),
  // Deep links into the Import and AI draft tabs: searchable and listed on the overview, never in the strip.
  page('content', '/admin/content/import?view=papers', 'Import papers', 'paper zip chunked upload'),
  page('content', '/admin/content/import?view=vocabulary', 'Import vocabulary', 'recalls csv'),
  page('content', '/admin/content/import?view=cards', 'Import role-play cards'),
  page('content', '/admin/content/import?view=folder', 'Import real content folder'),
  page('content', '/admin/content/ai-draft?view=writing', 'Writing AI draft', 'case notes model letter'),
  page('content', '/admin/content/ai-draft?view=vocabulary', 'Vocabulary AI draft'),
  page('content', '/admin/content/ai-draft?view=grammar', 'Grammar AI draft'),
  page('content', '/admin/content/ai-draft?view=pronunciation', 'Pronunciation AI draft'),
  page('content', '/admin/content/ai-draft?view=drills', 'Speaking drill AI draft'),
  page('content', '/admin/content/ai-draft?view=cards', 'Role-play card AI draft'),
  page('content', '/admin/content/analytics', 'Content analytics'),
  page('content', '/admin/content/bulk-operations', 'Bulk content actions'),
  page('content', '/admin/content/conversation/new', 'New conversation'),
  page('content', '/admin/content/conversation/sessions', 'Conversation sessions'),
  page('content', '/admin/content/conversation/settings', 'Conversation settings', 'asr tts whisper deepgram'),
  page('content', '/admin/content/dedup', 'Deduplication'),
  page('content', '/admin/content/generation', 'AI generation'),
  page('content', '/admin/content/grammar/lessons/new', 'New grammar lesson'),
  page('content', '/admin/content/grammar/topics', 'Grammar topics'),
  page('content', '/admin/content/hierarchy', 'Programs & packages'),
  page('content', '/admin/content/library', 'Content library'),
  page('content', '/admin/content/listening/policy', 'Listening policy'),
  page('content', '/admin/content/media', 'Media assets'),
  page('content', '/admin/content/mocks/bookings', 'Mock bookings'),
  page('content', '/admin/content/mocks/item-analysis', 'Mock item analysis'),
  page('content', '/admin/content/mocks/leak-reports', 'Mock leak reports'),
  page('content', '/admin/content/mocks/operations', 'Mock operations'),
  page('content', '/admin/content/mocks/wizard', 'New mock'),
  page('content', '/admin/content/new', 'New content item'),
  page('content', '/admin/content/pronunciation/new', 'New pronunciation drill'),
  page('content', '/admin/content/publish-requests', 'Publish requests'),
  page('content', '/admin/content/quality', 'Content quality'),
  page('content', '/admin/content/reading/new', 'New reading paper'),
  page('content', '/admin/content/result-templates', 'Result templates'),
  page('content', '/admin/content/scoring-system', 'Scoring system'),
  page('content', '/admin/content/speaking/card-types', 'Speaking card types'),
  page('content', '/admin/content/speaking/drills', 'Speaking drills'),
  page('content', '/admin/content/strategies/new', 'New strategy guide'),
  page('content', '/admin/content/tutor-book', 'Tutor book'),
  page('content', '/admin/content/videos/analytics', 'Video analytics'),
  page('content', '/admin/content/videos/categories', 'Video categories'),
  page('content', '/admin/content/videos/collections', 'Video collections'),
  page('content', '/admin/content/videos/libraries', 'Independent video libraries', 'physiotherapy library copy medicine videos materials folders full_physiotherapy scope add remove'),
  page('content', '/admin/content/videos/new', 'New video'),
  page('content', '/admin/content/vocabulary/new', 'New vocabulary'),
  page('content', '/admin/content/vocabulary/recall-set-tags', 'Recall set tags'),
  page('content', '/admin/content/vocabulary/recall-increment', 'Add new recall occurrences', 'recalls increment frequency csv upload new words october november update'),
  page('content', '/admin/content/vocabulary/recall-audit', 'Recall spelling audit', 'british spelling duplicates merge frequency beta-blockers canonical singular plural headache recall counts'),
  page('content', '/admin/content/writing', 'Writing papers'),
  page('content', '/admin/conformance', 'Rulebook conformance'),
  page('content', '/admin/marketplace-review', 'Marketplace review'),
  page('content', '/admin/speaking/cards/new', 'New role-play card'),
  page('content', '/admin/speaking/mock-sets/new', 'New speaking mock set'),
  page('content', '/admin/speaking/result-visibility', 'Speaking result visibility'),
  page('content', '/admin/speaking/simulation-v1.1', 'Speaking simulation'),
  page('content', '/admin/study-plan-templates/new', 'New study plan template'),
  page('content', '/admin/signup-catalog?tab=professions', 'Professions', 'taxonomy profession registry signup'),
  page('content', '/admin/writing/analytics', 'Writing analytics'),
  page('content', '/admin/writing/analytics/rule-violations', 'Writing rule violations'),
  page('content', '/admin/writing/audit', 'Writing audit'),
  page('content', '/admin/writing/canon', 'Writing canon'),
  page('content', '/admin/writing/drills', 'Writing drills'),
  page('content', '/admin/writing/lessons', 'Writing lessons'),
  page('content', '/admin/writing/mistakes', 'Writing mistakes'),
  page('content', '/admin/writing/options', 'Writing AI options', 'kill switch coach'),
  page('content', '/admin/writing/paper', 'Paper-based writing', 'handwriting ocr'),
  page('content', '/admin/writing/paper/word-review', 'Handwriting word review', 'handwriting word review owner crop'),
  page('content', '/admin/writing/result-visibility', 'Writing result visibility'),
  page('content', '/admin/writing/scenarios', 'Writing scenarios'),
  page('content', '/admin/writing/tasks', 'Writing tasks'),
  page('content', '/admin/writing/tasks/case-note-audit', 'Case note audit'),
  page('content', '/admin/writing/tasks/new', 'New writing task'),
  hid('content', '/admin/speaking/cards'),
  hid('content', '/admin/speaking/mock-sets'),

  // People & Billing
  ov('people', '/admin/people', 'People overview'),
  tab('people', '/admin/users', 'Users', 'Users', 'learners tutors admins accounts permissions roles invite candidates candidate database export online now live activity saved views sign-in providers google apple'),
  tab('people', '/admin/readiness', 'Readiness', 'Learner readiness', 'risk learners'),
  tab('people', '/admin/billing', 'Billing', 'Billing operations', 'subscriptions refunds invoices entitlements diagnostics'),
  tab('people', '/admin/billing/pricing', 'Pricing', 'Pricing', 'plans add-ons ai packages subscriptions packages storefront wallet tiers coupons promo copy'),
  tab('people', '/admin/billing/orders', 'Orders', 'Orders & refunds', 'manual payment proofs fulfilment refunds paid access check'),
  tab('people', '/admin/billing/payments', 'Payments', 'Payments', 'gateways methods stripe bank accounts routes credentials paypal whop fawaterak'),
  more('people', '/admin/freeze', 'Freeze', 'subscription freezes'),
  more('people', '/admin/people/sponsors', 'Sponsors', 'institutions enterprise employer sponsor accounts'),
  more('people', '/admin/billing/revenue', 'Revenue', 'analytics metrics churn subscription health contribution mrr'),
  more('people', '/admin/marketing-analytics', 'Marketing analytics', 'meta facebook instagram ads ga4 utm campaign attribution funnel conversion exports agency reports sales'),
  page('people', '/admin/marketing-analytics?view=ads-funnel', 'Marketing: Ads funnel report', 'ads page funnel go campaign source utm orders purchases receipts uploaded verified paid registration activation revenue currency agency'),
  more('people', '/admin/marketing/discount-codes', 'Marketing: Discount codes', 'coupon coupons promo promotional code codes black friday campaign sale percent off final price schedule uk time redemptions report export pause stop duplicate'),
  more('people', '/admin/marketing/email-campaigns', 'Marketing: Email campaigns', 'email campaign newsletter announcement promotion offer invitation poster preview test send rounds next 100 200 300 history recipients unsubscribe brevo smtp sender allowance spf dkim dmarc template'),
  more('people', '/admin/marketing/free-practice', 'Marketing: Free practice (trial and campaigns)', 'black friday free practice campaign promotion promo pause resume end schedule audience new registrations existing learners both wave activation cooldown allowance credits weighted ledger account audit export listening reading writing speaking one-time free trial 600 credits wallet review queue vpn duplicate approve deny link catalogue new year offer'),
  more('people', '/admin/marketing/ads-landing', 'Marketing: Ads landing page', 'ads landing page go subdomain facebook meta tiktok google campaign funnel featured packages order labels recommended ultimate currency usd local mock exams coming soon'),
  more('people', '/admin/community', 'Community'),
  more('people', '/admin/live-classes', 'Live classes'),
  more('people', '/admin/webinars', 'Webinars', 'webinar webinars zoom meeting registration register registrants attendance attended no-show unverified invitation reminder publish reschedule cancel export csv report'),
  more('people', '/admin/mock-exams', 'Mock Examination Centre', 'mock exam exams examination centre full mock sittings assessments mentors speaking booking calendar zoom content sets products grants entitlements release invalidate'),
  page('people', '/admin/billing/affiliates', 'Affiliates'),
  page('people', '/admin/billing/catalog', 'Catalog seeder'),
  page('people', '/admin/billing/dunning', 'Dunning'),
  page('people', '/admin/billing/eligibility', 'Eligibility'),
  page('people', '/admin/billing/products', 'Products'),
  page('people', '/admin/billing/region-pricing', 'Region pricing'),
  page('people', '/admin/billing/sami-pricing', 'Sami pricing'),
  page('people', '/admin/billing/scholarships', 'Scholarships'),
  page('people', '/admin/credit-lifecycle', 'Credit lifecycle'),
  page('people', '/admin/experts/specialties', 'Expert specialties'),
  page('people', '/admin/free-tier', 'Free tier'),
  page('people', '/admin/free-tier?tab=flags', 'Free tier flags', 'feature flags rollout tier limits'),
  page('people', '/admin/freeze?tab=manual', 'Manual freeze', 'create subscription freeze for a learner'),
  page('people', '/admin/freeze?tab=policy', 'Freeze policy', 'subscription freeze eligibility settings'),
  page('people', '/admin/fx-rates', 'FX rates'),
  page('people', '/admin/pricing-experiments', 'Pricing experiments'),
  page('people', '/admin/policies/reading', 'Reading policy'),
  page('people', '/admin/policies/reading/users', 'Reading overrides'),
  page('people', '/admin/policies/reading?tab=grading', 'Reading grading policy', 'marking short answer normalisation ai extraction'),
  page('people', '/admin/policies/reading?tab=learners', 'Reading learner policy', 'review explanations accessibility practice'),
  page('people', '/admin/policies/reading?tab=security', 'Reading security policy', 'rate limits fresh auth tabs'),
  page('people', '/admin/readiness/metrics', 'Readiness metrics'),
  page('people', '/admin/score-guarantee-claims', 'Score guarantee claims'),
  page('people', '/admin/users/import', 'Import users'),
  page('people', '/admin/live-classes/new', 'New live class'),
  page('people', '/admin/people/sponsors?view=institutions', 'Institutions', 'sponsors employer'),
  page('people', '/admin/people/sponsors?view=enterprise', 'Enterprise sponsors', 'cohort management'),
  page('people', '/admin/billing/revenue?view=analytics', 'Billing analytics', 'revenue'),
  page('people', '/admin/billing/revenue?view=metrics', 'Billing metrics', 'mrr churn'),
  page('people', '/admin/billing/revenue?view=subscriptions', 'Subscription health', 'churn'),
  page('people', '/admin/billing/revenue?view=contribution', 'Contribution', 'revenue ai cost'),
  page('people', '/admin/billing/pricing?tab=packages', 'Subscriptions & packages', 'overlay website packages copy price'),
  page('people', '/admin/billing/pricing?tab=storefront', 'Catalog storefront'),
  page('people', '/admin/billing/pricing?tab=coupons', 'Coupons', 'promo codes'),
  page('people', '/admin/billing/pricing?tab=wallet', 'Wallet tiers', 'top-up'),
  page('people', '/admin/billing/payments?view=gateways', 'Payment gateways', 'stripe paypal whop fawaterak credentials'),
  page('people', '/admin/billing/payments?view=methods', 'Payment methods'),
  page('people', '/admin/billing/payments?view=stripe', 'Stripe accounts'),
  page('people', '/admin/billing/payments?view=bank', 'Bank accounts'),
  page('people', '/admin/billing/payments?view=routes', 'Gateway routes'),
  page('people', '/admin/billing/orders?view=refunds', 'Refunds'),
  page('people', '/admin/billing/orders?view=access', 'Paid access check', 'audit paid package content hidden module switches repair reconcile libraries empty'),
  page('people', '/admin/billing?tab=subscriptions', 'Billing subscriptions', 'learner subscription freeze extend cancel reactivate status entitlements'),
  page('people', '/admin/billing?tab=invoices', 'Billing invoices', 'invoice pdf evidence download'),
  page('people', '/admin/billing?tab=transactions', 'Payment transactions', 'payments checkout wallet top-up gateway'),
  page('people', '/admin/billing?tab=signals', 'Provider signals', 'webhook lifecycle dispute refund cancellation'),
  page('people', '/admin/billing?tab=redemptions', 'Coupon redemptions', 'coupon discount used'),
  page('people', '/admin/billing?tab=diagnostics', 'Entitlement diagnostics', 'warnings ai quota mapping legacy'),
  // The coupon list is now a Pricing tab; this prefix keeps /admin/billing/coupons/:code in People & Billing.
  hid('people', '/admin/billing/coupons'),
  hid('people', '/admin/learners'),

  // AI
  ov('ai', '/admin/ai', 'AI overview'),
  tab('ai', '/admin/ai-usage', 'Usage', 'AI usage & cost', 'spend budget kill switch quota anomalies'),
  tab('ai', '/admin/ai-providers', 'Providers', 'AI providers', 'keys models test connection'),
  tab('ai', '/admin/ai/routing', 'Routing', 'AI routing', 'feature routes ubag evaluation eval config auto selection tool grants who serves which feature'),
  tab('ai', '/admin/ai-pipelines', 'Pipelines', 'AI pipelines', 'order grading fallback claude max codex gemini'),
  more('ai', '/admin/ai-pipelines/openai-pool', 'OpenAI funding pool', 'openai credits grants codex seats paid fallback alerts'),
  tab('ai', '/admin/ai/sami', 'Sami', 'Sami', 'assistant chatbot learning companion model provider threads access quality gaps navigation intents knowledge sources live response run'),
  tab('ai', '/admin/voice-design', 'Voice', 'Voice design'),
  more('ai', '/admin/ai-providers/typesafe', 'TypeSafe / Jev'),
  more('ai', '/admin/ai-command-centre', 'AI Command Centre', 'content factory agents release bundles staging production rollback review approval publish library jobs usage ledger audit reading listening writing speaking planned'),
  // Deep links into the AI Command Centre hub: searchable, never in the strip.
  page('ai', '/admin/ai-command-centre?view=agents', 'Command Centre agents and bundles', 'promote rollback pointer draft staging production prompt model'),
  page('ai', '/admin/ai-command-centre?view=library', 'Command Centre library and publishing', 'assets versions approve override stage publish unpublish where used'),
  page('ai', '/admin/ai-command-centre?view=review', 'Command Centre review centre', 'validators independent reviewers findings adjudication quotes self-check inbox'),
  page('ai', '/admin/ai-command-centre?view=jobs', 'Command Centre jobs', 'resume retry spend cap steps'),
  page('ai', '/admin/ai-command-centre?view=ledger', 'Command Centre usage ledger', 'cost provider model reviewer calls reconcile'),
  page('ai', '/admin/ai-command-centre?view=audit', 'Command Centre audit log', 'hash chain append only super admin'),
  page('ai', '/admin/ai-command-centre?view=writing', 'Command Centre Writing Factory', 'writing letters model answers case notes generate import edit validate revalidate word count export website json'),
  page('ai', '/admin/ai-command-centre?view=speaking', 'Command Centre Speaking Factory', 'speaking scenario card interlocutor hidden facts disclosure simulation test card variants publish mock'),
  page('ai', '/admin/ai-command-centre?view=reading', 'Command Centre Reading Factory', 'reading part a commission blueprint source pack question paper tutor pack rule matrix'),
  page('ai', '/admin/ai-command-centre?view=voice', 'Command Centre Voice Studio', 'voice presets elevenlabs library licence consent preview gender age'),
  page('ai', '/admin/ai-command-centre?view=foundations', 'Command Centre Reading and Listening foundations', 'reading listening planned rulebook readiness blind solver question only evidence audio'),
  page('ai', '/admin/ai-command-centre?view=knowledge', 'Command Centre knowledge centre', 'knowledge sources documents rules rulebook import pdf docx register'),
  page('ai', '/admin/ai-command-centre?view=library-tools', 'Command Centre exports and library', 'export pdf docx json fidelity duplicate coverage currency library collections'),
  page('ai', '/admin/ai-command-centre?view=tutor-book', 'Command Centre Tutor Book builder', 'tutor book assemble sections print'),
  page('ai', '/admin/ai-command-centre?view=playground', 'Command Centre Playground', 'playground prompt compare run smart privacy scan intake governance'),
  page('ai', '/admin/ai-command-centre?view=operations', 'Command Centre Operations', 'operations spend alerts reconciliation governance data approval usage'),
  page('ai', '/admin/ai-command-centre?view=qa', 'Command Centre QA Lab', 'qa lab golden cases planted errors evaluations sampling incidents regressions disagreements escape'),
  more('ai', '/admin/writing-ai', 'Writing AI provider'),
  more('ai', '/admin/ai-analytics', 'AI analytics'),
  page('ai', '/admin/ai-analytics?tab=churn', 'Churn risk', 'learners band recompute'),
  page('ai', '/admin/ai-analytics?tab=forecast', 'Usage forecast', 'predicted cost top-up'),
  // Deep links into the Sami and Routing tabs: searchable and listed on the overview, never in the strip.
  page('ai', '/admin/ai/sami?view=model', 'Sami model & provider', 'assistant default fallback opencode'),
  page('ai', '/admin/ai/sami?view=usage', 'Sami usage', 'model comparison cost'),
  page('ai', '/admin/ai/sami?view=threads', 'Sami threads', 'conversations chats'),
  page('ai', '/admin/ai/sami?view=access', 'Sami access', 'learner companion package override'),
  page('ai', '/admin/ai/sami?view=quality', 'Sami quality', 'wrong answers wrong links reports'),
  page('ai', '/admin/ai/sami?view=gaps', 'Sami content & teaching gaps', 'no source missing content'),
  page('ai', '/admin/ai/sami?view=navigation', 'Sami navigation', 'intents routes query bank registry self-check'),
  page('ai', '/admin/ai/sami?view=sources', 'Sami knowledge sources', 'corpus register'),
  page('ai', '/admin/ai/sami?view=brand', 'Sami brand profile', 'dr ahmed hesham about us brand facts recommendation promotion free trial'),
  page('ai', '/admin/ai/sami?view=live', 'Sami live response run', '200 questions test learner'),
  page('ai', '/admin/ai/routing?view=routes', 'Feature routes', 'provider per feature auto selection tool grants'),
  page('ai', '/admin/ai/routing?view=ubag', 'UBAG toggle board'),
  page('ai', '/admin/ai/routing?view=eval', 'AI evaluation config'),
  // Deep links into the Voice design tabs: searchable and listed on the overview, never in the strip.
  page('ai', '/admin/voice-design?tab=live', 'Live patient voices', 'speaking ai patient openai gemini listening check'),
  page('ai', '/admin/voice-design?tab=voices', 'Voice browser', 'elevenlabs voices preview samples rating'),
  page('ai', '/admin/voice-design?tab=settings', 'ElevenLabs settings', 'tts model stability similarity pronunciation dictionary pls'),
  page('ai', '/admin/voice-design?tab=regenerate', 'Audio regeneration', 'bulk batches jobs recalls listening vocabulary'),
  hid('ai', '/admin/ai-assistant/threads'),

  // System
  ov('system', '/admin/system', 'System overview'),
  tab('system', '/admin/system/health', 'Health', 'Health', 'alerts launch readiness ultimate course platform ok'),
  tab('system', '/admin/audit-logs', 'Audit', 'Audit logs'),
  tab('system', '/admin/security', 'Security', 'Security', 'sessions devices events'),
  tab('system', '/admin/settings', 'Settings', 'Runtime settings', 'secrets keys environment'),
  page('system', '/admin/settings?tab=messaging', 'Email & messaging keys', 'brevo smtp twilio whatsapp push vapid apns fcm soketi support number'),
  page('system', '/admin/settings?tab=payments', 'Payment keys', 'stripe paypal checkout.com paymob easykash paytabs fx currency wallet webhook'),
  page('system', '/admin/settings?tab=media', 'Storage & media keys', 's3 bucket backup clamav upload scanner bunny stream video library pdf extraction'),
  page('system', '/admin/settings?tab=security', 'Auth & security keys', 'oauth google apple facebook linkedin password policy tokens firebase otp device session risk'),
  page('system', '/admin/settings?tab=ai', 'AI & speaking keys', 'whisper livekit gateway assistant pronunciation recording retention compliance'),
  page('system', '/admin/settings?tab=platform', 'Platform keys', 'public url sentry data retention zoom writing expert auto assignment'),
  page('system', '/admin/settings/tunables', 'All backend tunables', 'limits models effort timeouts intervals thresholds switches retry budget worker cadence rate limits defaults reset'),
  tab('system', '/admin/flags', 'Flags', 'Feature flags'),
  tab('system', '/admin/notifications', 'Notices', 'Notifications', 'email push campaigns'),
  more('system', '/admin/webhooks', 'Webhooks'),
  more('system', '/admin/documentation-center', 'Documentation center'),
  more('system', '/admin/bulk-operations', 'Bulk operations', 'learners credits'),
  more('system', '/admin/playbook', 'Playbook'),
  { section: 'qa', href: '/admin/qa', kind: 'page', label: 'QA', keywords: 'testing pending runs results', ownerOnly: true },
  { section: 'system', href: '/admin/agent-console', kind: 'more', label: 'Agent console', ownerOnly: true },
  page('system', '/admin/agent-console/history', 'Agent console history'),
  page('system', '/admin/agent-console/settings', 'Agent console settings'),
  page('system', '/admin/agent-console/settings?tab=github', 'Agent console GitHub tokens', 'agent token ship token'),
  page('system', '/admin/agent-console/settings?tab=audit', 'Agent console audit', 'hash chain audit tail'),
  page('system', '/admin/documentation-center/evidence', 'Documentation evidence'),
  page('system', '/admin/documentation-center/exports', 'Documentation exports'),
  page('system', '/admin/bulk-operations?tab=notifications', 'Bulk notifications', 'broadcast learners message'),
  page('system', '/admin/bulk-operations?tab=status', 'Bulk status change', 'suspend activate learners'),
  page('system', '/admin/system/health?view=alerts', 'Alerts', 'platform alerts monitoring'),
  page('system', '/admin/system/health?view=launch', 'Launch readiness', 'checklist'),
  page('system', '/admin/system/health?view=ultimate', 'Ultimate readiness', 'ultimate course pass fail profession'),
  page('system', '/admin/notifications/templates?view=billing', 'Billing notification templates', 'invoice dunning receipt'),
  page('system', '/admin/notifications/campaigns', 'Notification campaigns'),
  page('system', '/admin/notifications/templates', 'Notification templates'),
  page('system', '/admin/notifications?tab=policies', 'Notification policies', 'channel governance matrix email push in-app caps'),
  page('system', '/admin/notifications?tab=delivery', 'Notification delivery', 'delivery health failure queue recent deliveries'),
  page('system', '/admin/notifications?tab=email', 'Test email & mailbox', 'email preview test send transactional mailbox brevo unblock'),
  page('system', '/admin/notifications?tab=audit', 'Notification audit', 'policy change audit trail'),
  page('system', '/admin/notifications?tab=access', 'Access activations', 'access ready email candidate confirmation course package activated resend delivery'),
  page('system', '/admin/security?tab=policy', 'Device policy', 'anti-sharing account sharing devices identities replacement otp'),
  page('system', '/admin/security?tab=recording', 'Recording sessions', 'muse video guides screen recorder credentials'),
  page('system', '/admin/playbook?tab=reviews', 'Playbook: reviews', 'sla tutor calibration analytics weekly review'),
  page('system', '/admin/playbook?tab=billing', 'Playbook: billing', 'refund credits plan change proration'),
  page('system', '/admin/playbook?tab=incidents', 'Playbook: incidents', 'sla breach outage escalation'),
];

function normalizePath(pathname: string | null | undefined): string {
  if (!pathname) return '/admin';
  const bare = pathname.split('?')[0]?.split('#')[0] ?? pathname;
  return bare.length > 1 ? bare.replace(/\/+$/, '') : bare;
}

/** Longest registered prefix wins; `/admin` matches only itself. */
export function resolveAdminPage(pathname: string | null | undefined): AdminPage | undefined {
  const path = normalizePath(pathname);
  let best: AdminPage | undefined;
  for (const entry of ADMIN_PAGES) {
    const hit = entry.href === '/admin' ? path === '/admin' : path === entry.href || path.startsWith(`${entry.href}/`);
    if (hit && (!best || entry.href.length > best.href.length)) best = entry;
  }
  return best;
}

/** A page's permissions are always the route gate's (`adminRoutePermissionMap`), so the menu can never disagree with it. */
export function adminPagePermissions(entry: AdminPage): string[] {
  return getAdminRoutePermissions(entry.href);
}

export function canSeeAdminPage(entry: AdminPage, permissions: string[] | null | undefined, isOwner: boolean): boolean {
  if (entry.ownerOnly && !isOwner) return false;
  const required = adminPagePermissions(entry);
  return required.length === 0 || hasPermission(permissions, ...required);
}

/** Listed pages (everything except redirect stubs and dynamic parents) the viewer may open. */
export function visibleAdminPages(permissions: string[] | null | undefined, isOwner: boolean): AdminPage[] {
  return ADMIN_PAGES.filter((entry) => entry.kind !== 'hidden' && canSeeAdminPage(entry, permissions, isOwner));
}

/** Where a section's menu item goes for this viewer: its overview if allowed, else its first tab. */
export function adminSectionLanding(section: AdminSection, visible: readonly AdminPage[]): string | undefined {
  const inSection = visible.filter((entry) => entry.section === section.id);
  return (
    inSection.find((entry) => entry.kind === 'overview')?.href ??
    inSection.find((entry) => entry.kind === 'tab')?.href ??
    inSection[0]?.href
  );
}
