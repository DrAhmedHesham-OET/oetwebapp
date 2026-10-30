/**
 * Full Course and Crash Course bundles (docs/FULL-CRASH-BUNDLES-2026-10-29.md section 6). Re-exported from
 * `lib/api.ts`, so `@/lib/api` imports keep working.
 */
import { apiRequest } from './client';
import type {
  BundleExamFormat,
  BundleUpgradeOption,
  CatalogBundle,
  CatalogBundleFamily,
  CatalogBundlesResponse,
} from '../types/catalog-bundles';

const EXAM_FORMATS: readonly BundleExamFormat[] = ['computer', 'paper'];

function normalizeFormats(value: unknown): BundleExamFormat[] {
  if (!Array.isArray(value)) return [...EXAM_FORMATS];
  const formats = value.filter((item): item is BundleExamFormat => EXAM_FORMATS.includes(item as BundleExamFormat));
  return formats.length > 0 ? formats : [...EXAM_FORMATS];
}

function normalizeBundle(raw: CatalogBundle): CatalogBundle {
  return {
    ...raw,
    badge: raw.badge ?? null,
    description: raw.description ?? '',
    recommended: raw.recommended === true,
    tutorBookPermanent: raw.tutorBookPermanent === true,
    included: (raw.included ?? []).map((item) => ({
      ...item,
      detail: item.detail ?? null,
      value: item.value ?? null,
      formats: normalizeFormats(item.formats),
    })),
    upgrades: raw.upgrades ?? [],
    addOnLinks: {
      writing: raw.addOnLinks?.writing || '/ai-packages?tab=separate&skill=writing',
      speaking: raw.addOnLinks?.speaking || '/ai-packages?tab=separate&skill=speaking',
    },
  };
}

/** A billing plan code as the bundles list carries it: lower-case, without the `plan_` prefix some snapshots add. */
export function normalizeBundlePlanCode(code: string | null | undefined): string {
  const value = (code ?? '').trim().toLowerCase();
  return value.startsWith('plan_') ? value.slice(5) : value;
}

/**
 * Cheap pre-check (no request) for "might this held plan be a Full / Crash bundle that can be upgraded?", so the
 * dashboard only asks for the bundles list when it matters. The Ultimate plans are the top tier and never upgrade.
 */
export function isUpgradeableBundleCode(code: string | null | undefined): boolean {
  const value = normalizeBundlePlanCode(code);
  return (
    value.startsWith('full-practice-') ||
    value.startsWith('full-tutorbook-') ||
    value === 'crash-essential' ||
    value === 'crash-letters' ||
    CLASSIC_UPGRADE_SOURCES.has(value)
  );
}

/** The Classic courses that can pay the difference to the Full OET Course + Website Practice or the Nursing Premium Bundle. */
const CLASSIC_UPGRADE_SOURCES: ReadonlySet<string> = new Set([
  'full-condensed-medicine',
  'full-pharmacy',
  'full-physiotherapy',
  'full-allied-health',
  'full-nursing',
]);

/** The pay-the-difference options for a held Classic course, from the server's price gap (nothing is computed here). */
export function classicUpgradeOptions(
  response: CatalogBundlesResponse | null | undefined,
  code: string | null | undefined,
): BundleUpgradeOption[] {
  const held = normalizeBundlePlanCode(code);
  if (!response || !held) return [];
  return response.classicUpgrades
    .filter((upgrade) => upgrade.fromCode.toLowerCase() === held)
    .map((upgrade) => ({ toCode: upgrade.toCode, toName: upgrade.toName, difference: upgrade.difference }));
}

const FULL_CRASH_BUNDLE_CODE =
  /^(?:(?:full-practice|full-tutorbook|ultimate)-(?:medicine|nursing|pharmacy|physiotherapy|allied-health)|crash-essential|crash-letters|crash-complete)$/;

/**
 * The bundle SKUs the Full / Crash section lists: Full Course + Practice, Full Course + TutorBook, the Ultimate OET Course
 * (tier 3 of the Full ladder) and Crash Essential / + 5 Letters / + TutorBook. The older package lists leave them out
 * instead of showing each twice. Every legacy plan is not matched here and stays where it was.
 */
export function isFullCrashBundleCode(code: string | null | undefined): boolean {
  return FULL_CRASH_BUNDLE_CODE.test(normalizeBundlePlanCode(code));
}

/** The older Crash offers (60 / 70 / 80) stay on sale next to the new Crash tiers, marked as the previous offer. */
export const PREVIOUS_OFFER_BADGE = 'Previous offer';
const LEGACY_CRASH_CODES: ReadonlySet<string> = new Set(['crash-course', 'crash-3letters', 'crash-5letters']);

export function isLegacyCrashCode(code: string | null | undefined): boolean {
  return LEGACY_CRASH_CODES.has(normalizeBundlePlanCode(code));
}

export function findCatalogBundle(
  response: CatalogBundlesResponse | null | undefined,
  code: string | null | undefined,
): CatalogBundle | null {
  const wanted = normalizeBundlePlanCode(code);
  if (!response || !wanted) return null;
  for (const family of response.families) {
    const match = family.bundles.find((bundle) => bundle.code.toLowerCase() === wanted);
    if (match) return match;
  }
  return null;
}

/**
 * The existing quote flow for an upgrade: `/checkout/review` asks the server for a `plan_upgrade` quote to
 * `toCode`, and the server prices the difference (docs/FULL-CRASH-BUNDLES-2026-10-29.md section 4).
 */
export function bundleUpgradeCheckoutHref(toCode: string): string {
  return `/checkout/review?productType=plan_upgrade&priceId=${encodeURIComponent(toCode)}&quantity=1`;
}

/**
 * Always fetched fresh (`no-store`; the API also answers `Cache-Control: private, no-store` and the service worker
 * bypasses the route): a stale price must never be shown as current. Missing arrays are normalised to empty so a
 * partial reply degrades to an empty section instead of throwing in a render.
 */
export async function fetchCatalogBundles(): Promise<CatalogBundlesResponse> {
  const response = await apiRequest<CatalogBundlesResponse>('/v1/catalog/bundles', { cache: 'no-store' });
  return {
    catalogVersion: response.catalogVersion ?? '',
    currency: response.currency || 'GBP',
    professions: response.professions ?? [],
    formats: response.formats ?? [],
    families: (response.families ?? []).map(
      (family): CatalogBundleFamily => ({
        ...family,
        bundles: (family.bundles ?? []).map(normalizeBundle),
      }),
    ),
    classicUpgrades: response.classicUpgrades ?? [],
    addOns: {
      writing: response.addOns?.writing ?? [],
      speaking: response.addOns?.speaking ?? [],
    },
  };
}
