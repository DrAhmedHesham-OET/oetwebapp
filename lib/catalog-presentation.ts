import type { ElementType } from 'react';
import {
  GraduationCap,
  BookOpen,
  Mic,
  FilePenLine,
  Sparkles,
  Layers,
  Crown,
  Package,
  Star,
  Headphones,
  Brain,
  Rocket,
  Trophy,
  Gem,
  Library,
} from 'lucide-react';
import { PROFESSION_CATALOG } from '@/lib/auth/enrollment';
import type { LearnerSurfaceAccent } from '@/lib/learner-surface';
import type { WebsiteSectionKey } from './catalog-website-packages';
import type { PublicCatalogPlanRow, PublicCatalogAddOnRow, PublicCatalogResponse } from '@/lib/types/admin';

/*
 * Catalog "storefront" presentation model.
 *
 * The catalog DATA (plans, add-ons, prices) is owned by the backend. This
 * module owns the PRESENTATION layer: hero copy, category labels/order,
 * section visibility, the add-on legend, the footer CTA, and per-package
 * marketing overlays (tagline, feature bullets, icon, featured flag, etc.).
 *
 * Presentation is resolved by deep-merging an optional presentation block
 * (returned by the backend / edited in the admin CMS) over these defaults,
 * which reproduce the historical hardcoded copy so nothing visually regresses.
 */

export interface CatalogHeroHighlightConfig {
  label: string;
  value: string;
  iconKey?: string;
}

export interface CatalogStorefrontHeroConfig {
  eyebrow: string;
  title: string;
  subtitle: string;
  accent: LearnerSurfaceAccent;
  highlights: CatalogHeroHighlightConfig[];
}

export interface CatalogCategoryConfig {
  key: string;
  label: string;
  description?: string;
  visible: boolean;
  displayOrder: number;
}

export interface CatalogLegendItem {
  key: string;
  label: string;
  description: string;
}

export interface CatalogSectionToggles {
  showFilters: boolean;
  showCompareMatrix: boolean;
  showAddOns: boolean;
  showCta: boolean;
}

export interface CatalogCtaConfig {
  title: string;
  subtitle: string;
  primaryLabel: string;
  primaryHref: string;
  secondaryLabel: string;
  secondaryHref: string;
}

export interface CatalogStorefrontConfig {
  accent: LearnerSurfaceAccent;
  hero: CatalogStorefrontHeroConfig;
  categories: CatalogCategoryConfig[];
  professionLabels: Record<string, string>;
  legend: CatalogLegendItem[];
  sections: CatalogSectionToggles;
  cta: CatalogCtaConfig;
}

export interface CatalogCardPresentation {
  tagline?: string;
  featureBullets?: string[];
  iconKey?: string;
  imageUrl?: string;
  featured?: boolean;
  badgeLabel?: string;
  accent?: LearnerSurfaceAccent;
  displayOrder?: number | null;
}

/**
 * Admin-edited copy for one package (Admin > Billing > Subscriptions & Packages),
 * shown on every learner surface that renders package text. Every key is
 * optional: an absent or blank value means "use the default"; an explicit `[]`
 * for a list means "show none". Price, currency and status are never stored
 * here: they always come from the live billing row.
 */
export interface WebsitePackageOverlay {
  name?: string;
  /** Display label only ("Package N"); never used for ordering or filtering. */
  packageNo?: number;
  category?: string;
  /** Only honoured for packages without a static definition (custom packages). */
  section?: WebsiteSectionKey;
  formatLine?: string;
  description?: string;
  metaChips?: string[];
  badges?: string[];
  features?: string[];
  bestFor?: string;
  featured?: boolean;
}

/** Heading overrides for one website package section. */
export interface WebsiteSectionOverlay {
  title?: string;
  description?: string;
}

/** Presentation overrides for the static website packages list. */
export interface WebsitePackagesPresentation {
  /** Per-package overrides keyed by billing code. */
  byCode?: Record<string, WebsitePackageOverlay>;
  /** Per-section title/description overrides keyed by section key. */
  sections?: Record<string, WebsiteSectionOverlay>;
}

/**
 * One place a package appears on the storefront: a section and its position inside it (1 = first).
 * A package can have several, one per section. A display setting only: it never changes price, status,
 * purchase eligibility or what a purchase grants.
 */
export interface PackagePlacement {
  section: WebsiteSectionKey;
  order: number;
}

export interface CatalogPresentation {
  storefront: Partial<CatalogStorefrontConfig>;
  byCode: Record<string, CatalogCardPresentation>;
  /** Admin overrides for the website packages shown on every learner surface. */
  websitePackages?: WebsitePackagesPresentation;
  /**
   * Live storefront placement (Admin > Pricing > Storefront > Placement), keyed by billing code. A code that is
   * absent keeps its factory placement, so a package nobody has placed still appears where it always did.
   */
  placements?: Record<string, PackagePlacement[]>;
}

/**
 * Optimistic-concurrency tokens, one per independently edited area
 * (GET/PUT /v1/admin/billing/catalog/*). The scopes are disjoint on purpose.
 */
export interface CatalogPresentationRevisions {
  /** Covers `storefront` + `byCode` (Catalog storefront editor). */
  storefront: string;
  /** Covers `websitePackages` (Subscriptions & Packages editor). */
  websitePackages: string;
  /** Covers `placements` (Storefront > Placement). */
  placements: string;
}

/** One dirty billing row sent with a Subscriptions & Packages save (same request, same transaction). */
export interface PackageCommercialUpdate {
  kind: 'plan' | 'addon';
  code: string;
  price?: number;
  currency?: string;
  interval?: string;
  status?: string;
  isVisible?: boolean;
  isDraft?: boolean;
}

/** Billing plan row as listed by the package editor (ALL non-deleted plans, every status). */
export interface AdminCatalogPlanSummary {
  id: string;
  code: string;
  name: string;
  description: string | null;
  price: number;
  currency: string;
  interval: string;
  status: string;
  isVisible: boolean;
  isDraft: boolean;
  productCategory: string;
  profession: string;
  displayOrder: number;
  activeSubscribers: number;
  // Read-only entitlement and quota summary of the linked billing record. Optional on read:
  // an older backend omits these, so every consumer must render defensively.
  durationMonths?: number;
  accessDurationDays?: number;
  includedCredits?: number;
  bundledWritingAssessments?: number;
  bundledSpeakingSessions?: number;
  bundledAiCredits?: number;
  bundledTutorBook?: boolean;
  bundledBasicEnglish?: boolean;
  dashboardModules?: string[];
  includedSubtests?: string[];
  // Website practice counts of a Full / Crash bundle plan: the number of website assessments / cards / exams
  // (the grant doubles Writing and Speaking into credits), not credits. Optional on read for older backends.
  websiteWritingAssessments?: number;
  websiteSpeakingCards?: number;
  websiteListeningExams?: number;
  websiteReadingExams?: number;
}

/** Billing add-on row as listed by the package editor (all statuses). */
export interface AdminCatalogAddOnSummary {
  id: string;
  code: string;
  name: string;
  description: string | null;
  price: number;
  currency: string;
  interval: string;
  status: string;
  addonKind: string;
  // Read-only summary of the linked add-on record; optional on read (older backends omit it).
  durationDays?: number;
  grantCredits?: number;
  appliesToAllPlans?: boolean;
}

/** GET /v1/catalog/pricing may include the presentation overlay. */
export interface PublicCatalogResponseWithPresentation extends PublicCatalogResponse {
  presentation?: CatalogPresentation | null;
}

const ACCENTS: readonly LearnerSurfaceAccent[] = [
  'primary', 'navy', 'amber', 'blue', 'indigo', 'purple', 'rose', 'emerald', 'slate',
];

export function normalizeAccent(value: string | null | undefined, fallback: LearnerSurfaceAccent = 'primary'): LearnerSurfaceAccent {
  return (ACCENTS as readonly string[]).includes(value ?? '') ? (value as LearnerSurfaceAccent) : fallback;
}

export const CATALOG_ICON_REGISTRY: Record<string, ElementType> = {
  course: GraduationCap,
  book: BookOpen,
  library: Library,
  speaking: Mic,
  writing: FilePenLine,
  listening: Headphones,
  recalls: Brain,
  sparkles: Sparkles,
  bundle: Layers,
  crown: Crown,
  package: Package,
  star: Star,
  rocket: Rocket,
  trophy: Trophy,
  gem: Gem,
};

export const CATALOG_ICON_KEYS = Object.keys(CATALOG_ICON_REGISTRY);

export function resolveCatalogIcon(iconKey?: string | null): ElementType | undefined {
  if (!iconKey) return undefined;
  return CATALOG_ICON_REGISTRY[iconKey];
}

/** Heuristic default icon per product category, used when admin sets none. */
export function defaultIconForCategory(category: string): ElementType {
  if (category.startsWith('writing')) return FilePenLine;
  if (category.startsWith('speaking')) return Mic;
  if (category.startsWith('combo')) return Sparkles;
  if (category.includes('bundle')) return Layers;
  if (category === 'book') return BookOpen;
  if (category === 'foundation') return Rocket;
  return GraduationCap;
}

export const DEFAULT_CATALOG_CATEGORIES: CatalogCategoryConfig[] = [
  { key: 'full_course', label: 'Full Recorded Courses', visible: true, displayOrder: 10 },
  { key: 'full_course_bundle', label: 'Full Course Bundles', visible: true, displayOrder: 20 },
  { key: 'crash_course', label: 'Crash Courses', visible: true, displayOrder: 30 },
  { key: 'crash_course_bundle', label: 'Crash Course Bundles', visible: true, displayOrder: 40 },
  { key: 'writing_crash', label: 'Writing Crash Courses', visible: true, displayOrder: 50 },
  { key: 'writing_crash_bundle', label: 'Writing Bundles', visible: true, displayOrder: 60 },
  { key: 'speaking_crash', label: 'Speaking Crash Course', visible: true, displayOrder: 70 },
  { key: 'speaking_session', label: 'Private Speaking Sessions', visible: true, displayOrder: 80 },
  { key: 'combo_double', label: 'Double Special: Writing + Speaking', visible: true, displayOrder: 90 },
  { key: 'combo_mega', label: 'Mega Special Package', visible: true, displayOrder: 100 },
  { key: 'foundation', label: 'Foundation', visible: true, displayOrder: 110 },
  { key: 'book', label: 'The Tutor Book', visible: true, displayOrder: 120 },
];

/**
 * Discipline-tab labels, keyed by `BillingPlan.Profession`.
 *
 * Derived from the canonical taxonomy (spec §3) so the storefront cannot drift
 * from what a learner can actually register as — a plan tagged with an id that
 * is absent here renders its raw id (see {@link resolveProfessionLabel}), and
 * one tagged with an id absent from the catalog can never match a buyer.
 * `all` is the catalog-wide wildcard and has no catalog row.
 */
export const DEFAULT_PROFESSION_LABELS: Record<string, string> = {
  all: 'All disciplines',
  ...Object.fromEntries(PROFESSION_CATALOG.map((item) => [item.id, item.label])),
  // Pre-migration alias: plans authored before 20260729091000_UnifyProfessionTaxonomy
  // remapped `allied_health` → `other-allied-health`. Kept so a stale row labels
  // rather than showing a raw id during a blue/green rollover.
  allied_health: 'Modified Allied Health Profession',
};

export const DEFAULT_CATALOG_STOREFRONT: CatalogStorefrontConfig = {
  accent: 'primary',
  hero: {
    eyebrow: 'OET with Dr. Ahmed Hesham · 2026 Portfolio',
    title: 'Subscriptions & Packages',
    subtitle:
      'Recorded courses, writing letter assessments, private speaking sessions and The Tutor Book — every option from the 2026 portfolio, with current and original pricing.',
    accent: 'primary',
    highlights: [
      { label: 'Recorded courses', value: 'Full & crash', iconKey: 'course' },
      { label: 'Writing & speaking', value: 'Assessed by tutors', iconKey: 'writing' },
      { label: 'The Tutor Book', value: '2026 edition', iconKey: 'book' },
    ],
  },
  categories: DEFAULT_CATALOG_CATEGORIES,
  professionLabels: DEFAULT_PROFESSION_LABELS,
  legend: [
    { key: 'W', label: 'Writing add-ons', description: 'Writing letter assessment add-ons are offered on this product.' },
    { key: 'S', label: 'Speaking add-ons', description: 'Extra private speaking sessions can be added to this product.' },
    { key: 'TB', label: 'Tutor Book discount', description: 'Discounted Tutor Book add-on is available with this product.' },
  ],
  sections: {
    showFilters: true,
    showCompareMatrix: true,
    showAddOns: true,
    showCta: true,
  },
  cta: {
    title: 'Ready to start your OET preparation?',
    subtitle: 'Choose the package that fits your exam date and unlock your dedicated dashboard.',
    primaryLabel: 'Get started',
    primaryHref: '/register',
    secondaryLabel: 'Browse the marketplace',
    secondaryHref: '/marketplace/packages',
  },
};

export function resolveStorefrontConfig(presentation?: CatalogPresentation | null): CatalogStorefrontConfig {
  const overlay = presentation?.storefront;
  if (!overlay) return DEFAULT_CATALOG_STOREFRONT;

  const categories = (overlay.categories && overlay.categories.length > 0
    ? overlay.categories
    : DEFAULT_CATALOG_STOREFRONT.categories
  )
    .filter((category) => typeof category?.key === 'string' && category.key.length > 0)
    .map((category) => ({
      key: category.key,
      label: category.label || category.key,
      description: category.description,
      visible: category.visible !== false,
      displayOrder: Number.isFinite(category.displayOrder) ? category.displayOrder : 999,
    }));

  return {
    accent: normalizeAccent(overlay.accent, DEFAULT_CATALOG_STOREFRONT.accent),
    hero: {
      eyebrow: overlay.hero?.eyebrow ?? DEFAULT_CATALOG_STOREFRONT.hero.eyebrow,
      title: overlay.hero?.title ?? DEFAULT_CATALOG_STOREFRONT.hero.title,
      subtitle: overlay.hero?.subtitle ?? DEFAULT_CATALOG_STOREFRONT.hero.subtitle,
      accent: normalizeAccent(overlay.hero?.accent, DEFAULT_CATALOG_STOREFRONT.hero.accent),
      highlights:
        overlay.hero?.highlights && overlay.hero.highlights.length > 0
          ? overlay.hero.highlights.filter((h) => h?.label && h?.value).slice(0, 6)
          : DEFAULT_CATALOG_STOREFRONT.hero.highlights,
    },
    categories,
    professionLabels: { ...DEFAULT_CATALOG_STOREFRONT.professionLabels, ...(overlay.professionLabels ?? {}) },
    legend:
      overlay.legend && overlay.legend.length > 0
        ? overlay.legend.filter((l) => l?.key && l?.label)
        : DEFAULT_CATALOG_STOREFRONT.legend,
    sections: { ...DEFAULT_CATALOG_STOREFRONT.sections, ...(overlay.sections ?? {}) },
    cta: { ...DEFAULT_CATALOG_STOREFRONT.cta, ...(overlay.cta ?? {}) },
  };
}

export function resolveCardPresentation(
  code: string,
  presentation?: CatalogPresentation | null,
): CatalogCardPresentation {
  return presentation?.byCode?.[code] ?? {};
}

export function professionLabel(config: CatalogStorefrontConfig, profession: string): string {
  return config.professionLabels[profession] ?? profession;
}

export function categoryLabel(config: CatalogStorefrontConfig, key: string): string {
  return config.categories.find((c) => c.key === key)?.label ?? key.replace(/_/g, ' ');
}

export function formatAccessDuration(days: number, planCode?: string | null): string {
  // The one exception: the Ultimate OET Course (owner brief, 15 Oct 2026) is released for 12 calendar months
  // (backend UltimateCoursePolicy). Keyed on the plan code, so a misconfigured other plan is still clamped.
  if ((planCode ?? '').trim().toLowerCase().startsWith('ultimate-') && days >= 365) return '12 months access';
  // No package grants automatic access beyond 6 months (owner directive,
  // 2026-08-31) — clamp display the same way the backend clamps the grant, so
  // a stale/misconfigured catalog value can never advertise more than what is
  // actually released.
  const capped = Math.min(days, 180);
  if (capped >= 30) return `${Math.round(capped / 30)} months access`;
  return `${capped} days access`;
}

export function formatPrice(amount: number, currency = 'GBP'): string {
  const symbol = currency === 'GBP' ? '£' : currency === 'USD' ? '$' : currency === 'EUR' ? '€' : '';
  if (symbol) return `${symbol}${Math.round(amount)}`;
  return `${Math.round(amount)} ${currency}`;
}

export function deriveDefaultBullets(plan: PublicCatalogPlanRow): string[] {
  const bullets: string[] = [];
  if (plan.bundledWritingAssessments > 0) {
    bullets.push(`${plan.bundledWritingAssessments} bundled writing assessment${plan.bundledWritingAssessments === 1 ? '' : 's'}`);
  }
  if (plan.bundledSpeakingSessions > 0) {
    bullets.push(
      `${plan.bundledSpeakingSessions} private Speaking session${plan.bundledSpeakingSessions === 1 ? '' : 's'} with a human tutor`,
    );
  }
  if (plan.bundledAiCredits > 0) {
    bullets.push(
      `${plan.bundledAiCredits} gifted Shared credit${plan.bundledAiCredits === 1 ? '' : 's'} for any subtest (Reading or Listening paper = 1 credit; Writing letter or Speaking card = 2 credits; full two-card Speaking exam = 4 credits)`,
    );
  }
  if (plan.bundledTutorBook) {
    bullets.push('The Tutor Book, First Edition 2026 (PDF + WhatsApp access: +44 7961 725989)');
  }
  if (plan.bundledBasicEnglish) {
    bullets.push('Basic English foundation course');
  }
  if (Array.isArray(plan.dashboardModules) && plan.dashboardModules.length > 0) {
    bullets.push(`Dashboard modules: ${plan.dashboardModules.join(', ')}`);
  }
  return bullets;
}

export function planFeatureBullets(plan: PublicCatalogPlanRow, presentation: CatalogCardPresentation): string[] {
  if (presentation.featureBullets && presentation.featureBullets.length > 0) {
    return presentation.featureBullets.filter((b) => typeof b === 'string' && b.trim().length > 0);
  }
  return deriveDefaultBullets(plan);
}

export function addOnEnabledFlags(plan: PublicCatalogPlanRow): Array<{ key: string; label: string }> {
  const flags: Array<{ key: string; label: string }> = [];
  if (plan.writingAddonsEnabled) flags.push({ key: 'W', label: 'Writing add-ons' });
  if (plan.speakingAddonsEnabled) flags.push({ key: 'S', label: 'Human Tutor Speaking add-ons' });
  if (plan.speakingPracticeAccessEnabled) flags.push({ key: 'SP', label: 'Speaking Practice Card Access' });
  if (plan.tutorBookDiscountEnabled) flags.push({ key: 'TB', label: 'Tutor Book discount' });
  return flags;
}

export interface ResolvedCatalogGroup {
  key: string;
  label: string;
  description?: string;
  plans: PublicCatalogPlanRow[];
}

export function groupPlansByCategory(
  plans: PublicCatalogPlanRow[],
  config: CatalogStorefrontConfig,
  presentation?: CatalogPresentation | null,
): ResolvedCatalogGroup[] {
  const byCategory = new Map<string, PublicCatalogPlanRow[]>();
  for (const plan of plans) {
    const key = plan.productCategory || 'standalone';
    const bucket = byCategory.get(key) ?? [];
    bucket.push(plan);
    byCategory.set(key, bucket);
  }

  const orderedCategories = [...config.categories].sort((a, b) => a.displayOrder - b.displayOrder);
  const groups: ResolvedCatalogGroup[] = [];

  for (const category of orderedCategories) {
    if (!category.visible) continue;
    const items = byCategory.get(category.key);
    if (!items || items.length === 0) continue;
    const sorted = [...items].sort((a, b) => {
      const aOrder = resolveCardPresentation(a.code, presentation).displayOrder ?? a.displayOrder;
      const bOrder = resolveCardPresentation(b.code, presentation).displayOrder ?? b.displayOrder;
      return (aOrder ?? 0) - (bOrder ?? 0);
    });
    groups.push({ key: category.key, label: category.label, description: category.description, plans: sorted });
    byCategory.delete(category.key);
  }

  for (const [key, items] of byCategory.entries()) {
    if (items.length === 0) continue;
    groups.push({ key, label: key.replace(/_/g, ' '), plans: [...items].sort((a, b) => a.displayOrder - b.displayOrder) });
  }

  return groups;
}

export function sortAddOns(addOns: PublicCatalogAddOnRow[]): PublicCatalogAddOnRow[] {
  return [...addOns].sort((a, b) => a.displayOrder - b.displayOrder);
}
