/**
 * OET 2026 catalog, entitlement snapshot, addon quoting — extracted from
 * `lib/api.ts`. Re-exported there, so `@/lib/api` imports keep working.
 */
import { apiRequest } from './client';
import type {
  AdminCatalogAddOnSummary,
  AdminCatalogPlanSummary,
  CatalogCardPresentation,
  CatalogPresentation,
  CatalogPresentationRevisions,
  CatalogStorefrontConfig,
  PackageCommercialUpdate,
  PackagePlacement,
  PublicCatalogResponseWithPresentation,
  WebsitePackagesPresentation,
} from '../catalog-presentation';
import type {
  AddonQuoteResponse,
  EligibilityMatrixResponse,
} from '../types/admin';

export async function fetchPublicCatalog(): Promise<PublicCatalogResponseWithPresentation> {
  return apiRequest('/v1/catalog/pricing');
}

export interface AdminCatalogPresentationResponse {
  planCodes: string[];
  addOnCodes: string[];
  presentation: CatalogPresentation | null;
  revisions: CatalogPresentationRevisions;
  plans: AdminCatalogPlanSummary[];
  addOns: AdminCatalogAddOnSummary[];
}

export async function fetchAdminCatalogPresentation(): Promise<AdminCatalogPresentationResponse> {
  return apiRequest('/v1/admin/billing/catalog/presentation');
}

export interface SaveWebsitePackagesResult {
  presentation: CatalogPresentation | null;
  revisions: CatalogPresentationRevisions;
  /** Format-valid codes the server ignored because no plan or add-on carries them. */
  droppedCodes: string[];
  plans: AdminCatalogPlanSummary[];
  addOns: AdminCatalogAddOnSummary[];
  commercial: Array<{ kind: 'plan' | 'addon'; code: string; changed: boolean }>;
  /** Overlay codes whose live billing rows (name, description, features) this save wrote or restored. */
  mirroredCodes: string[];
}

export interface SaveStorefrontResult {
  presentation: CatalogPresentation | null;
  revisions: CatalogPresentationRevisions;
  droppedCodes: string[];
}

/**
 * Saves ONLY the website-packages section (plus any dirty billing rows, in the
 * same transaction). A stale `expectedRevision` is rejected with a 409
 * `catalog_presentation_conflict`. Not retried: replaying a save whose reply
 * was lost would fail against its own new revision and look like a conflict.
 */
export async function saveAdminWebsitePackages(input: {
  expectedRevision: string;
  websitePackages: WebsitePackagesPresentation;
  commercialUpdates?: PackageCommercialUpdate[];
}): Promise<SaveWebsitePackagesResult> {
  return apiRequest(
    '/v1/admin/billing/catalog/website-packages',
    { method: 'PUT', body: JSON.stringify(input) },
    { maxRetries: 0 },
  );
}

/** Saves ONLY the storefront and per-card presentation; website packages are untouched. Not retried, like the packages save. */
export async function saveAdminStorefront(input: {
  expectedRevision: string;
  storefront: Partial<CatalogStorefrontConfig>;
  byCode: Record<string, CatalogCardPresentation>;
}): Promise<SaveStorefrontResult> {
  return apiRequest(
    '/v1/admin/billing/catalog/storefront',
    { method: 'PUT', body: JSON.stringify(input) },
    { maxRetries: 0 },
  );
}

/**
 * Saves ONLY the package placement (which sections each package appears in, and its position in each). It is a
 * live display setting: no build or deployment is needed, and no billing row, price or access grant is touched.
 * Not retried, like the other presentation saves.
 */
export async function saveAdminPlacements(input: {
  expectedRevision: string;
  placements: Record<string, PackagePlacement[]>;
}): Promise<SaveStorefrontResult> {
  return apiRequest(
    '/v1/admin/billing/catalog/placements',
    { method: 'PUT', body: JSON.stringify(input) },
    { maxRetries: 0 },
  );
}

export async function quoteAddonEligibility(addOnCode: string): Promise<AddonQuoteResponse> {
  return apiRequest('/v1/billing/quote/addon', {
    method: 'POST',
    body: JSON.stringify({ addOnCode }),
  });
}

export async function fetchEligibilityMatrix(): Promise<EligibilityMatrixResponse> {
  return apiRequest('/v1/admin/billing/eligibility/matrix');
}

export interface AddonEligibilityCheckRow {
  section: string;
  subject: string;
  expected: string;
  actual: string;
  status: 'PASS' | 'FAIL' | 'NOT_IN_CATALOGUE';
  detail?: string | null;
}

export interface AddonEligibilityReport {
  generatedAt: string;
  passed: number;
  failed: number;
  notInCatalogue: number;
  rows: AddonEligibilityCheckRow[];
}

/** Admin click only: checks the approved add-on matrix against the live catalogue. Writes nothing. */
export async function runAddonEligibilitySelfCheck(): Promise<AddonEligibilityReport> {
  return apiRequest('/v1/admin/billing/eligibility/self-check', { method: 'POST' }, { maxRetries: 0 });
}

export interface AddonEligibilityDiagnosisRow {
  subscriptionId: string;
  status: string;
  planId: string;
  planCode?: string | null;
  family?: string | null;
  startedAt: string;
  expiresAt?: string | null;
  countsAsEnrolment: boolean;
  excludedBecause?: string | null;
  unlocksWriting: boolean;
  unlocksSpeaking: boolean;
  unlocksTutorBook: boolean;
}

export interface AddonEligibilityDiagnosis {
  userId: string;
  addOnCode?: string | null;
  eligible?: boolean | null;
  reason?: string | null;
  subscriptions: AddonEligibilityDiagnosisRow[];
}

/** Admin click only: why a learner was (not) offered an add-on, subscription by subscription. */
export async function diagnoseAddonEligibility(userId: string, addOnCode?: string): Promise<AddonEligibilityDiagnosis> {
  const params = new URLSearchParams({ userId });
  if (addOnCode) params.set('addOnCode', addOnCode);
  return apiRequest(`/v1/admin/billing/eligibility/diagnose?${params.toString()}`);
}

export interface MyEntitlementSnapshot {
  hasEligibleSubscription: boolean;
  tier: string;
  planCode?: string | null;
  productCategory?: string | null;
  enabledModules: string[];
  writingAddonsEnabled: boolean;
  speakingAddonsEnabled: boolean;
  speakingPracticeAccessEnabled: boolean;
  tutorBookDiscountEnabled: boolean;
  writingAssessmentsRemaining: number;
  speakingSessionsRemaining: number;
  aiCreditsRemaining: number;
  tutorBookUnlocked: boolean;
  basicEnglishUnlocked: boolean;
  expiresAt?: string | null;
  isFrozen: boolean;
  /** True when a package the learner holds includes Sami (Full Course / Full Crash Course family). */
  includesCompanion?: boolean;
}

export async function fetchMyEntitlementSnapshot(): Promise<MyEntitlementSnapshot> {
  return apiRequest('/v1/me/entitlement-snapshot');
}

export interface Oet2026ReseedResponse {
  plansCreated: number;
  plansUpdated: number;
  addOnsCreated: number;
  addOnsUpdated: number;
  packagesCreated: number;
  packagesUpdated: number;
}

export async function reseedOet2026Catalog(): Promise<Oet2026ReseedResponse> {
  return apiRequest('/v1/admin/billing/catalog/seed-oet-2026', { method: 'POST' });
}
