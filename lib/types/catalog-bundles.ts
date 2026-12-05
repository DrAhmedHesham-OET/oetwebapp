/**
 * Wire contract of `GET /v1/catalog/bundles` (docs/FULL-CRASH-BUNDLES-2026-10-29.md section 6): the Full OET Courses
 * and Full Crash Courses, one source for the web app, the public website and the native shells. Built by the API from
 * the live BillingPlan rows plus the admin package overlay, so a price shown here is the price the server charges
 * (checkout re-prices on the server regardless).
 */
import type { CourseCategoryId } from '../billing/course-category';

/** The learner's exam format: price is identical, entitlement differs (Paper has no website Listening/Reading exams). */
export type BundleExamFormat = 'computer' | 'paper';

export type BundleFamilyId = 'full' | 'crash';

/** Item keys in display order. */
export type BundleItemKey =
  | 'course'
  | 'personal_letters'
  | 'private_session'
  | 'website_writing'
  | 'website_speaking'
  | 'website_listening'
  | 'website_reading'
  | 'paper_resources'
  | 'handwritten_upload'
  | 'tutorbook'
  | 'basic_english'
  | 'sami';

export interface BundleIncludedItem {
  key: BundleItemKey | string;
  label: string;
  /** Small secondary line ("Corrected by Dr Ahmed Hesham", "Computer-Based" ...). */
  detail: string | null;
  /** A count, or the literal `"unlimited"`; null for a line that carries no number. */
  value: number | 'unlimited' | null;
  /** The exam formats in which the line is shown. A `["computer"]` line is hidden for Paper and vice versa. */
  formats: BundleExamFormat[];
}

export interface BundleUpgradeOption {
  toCode: string;
  toName: string;
  /** What the learner pays to move from this bundle to `toCode`, in the bundle currency. */
  difference: number;
}

export interface BundleAddOnLinks {
  writing: string;
  speaking: string;
}

export interface CatalogBundle {
  code: string;
  family: BundleFamilyId;
  tier: number;
  /** A course category, or `all` for the Crash family. */
  profession: CourseCategoryId | 'all';
  name: string;
  price: number;
  currency: string;
  accessMonths: number;
  recommended: boolean;
  badge: string | null;
  description: string;
  /** One-line "Best for" (card simplification, 1 Dec 2026); absent from an older API build. */
  bestFor?: string | null;
  tutorBookPermanent: boolean;
  included: BundleIncludedItem[];
  upgrades: BundleUpgradeOption[];
  addOnLinks: BundleAddOnLinks;
}

export interface CatalogBundleFamily {
  id: BundleFamilyId;
  title: string;
  bundles: CatalogBundle[];
}

export interface CatalogBundleAddOn {
  code: string;
  name: string;
  quantity: number;
  price: number;
}

export interface CatalogBundleProfession {
  id: CourseCategoryId;
  label: string;
  /**
   * The exam formats this profession is offered (product rule 5 Dec 2026): `["computer","paper"]` for Medicine and Nursing,
   * `["computer"]` for every other profession. Absent from an older API build, where the web app derives the same table
   * from `isPaperEligibleProfession`.
   */
  formats?: BundleExamFormat[];
}

export interface CatalogBundleFormat {
  id: BundleExamFormat;
  label: string;
}

/** Pay-the-difference move from a Classic course to its upgrade (Final Master brief, 30 Oct 2026). */
export interface CatalogClassicUpgrade {
  fromCode: string;
  toCode: string;
  toName: string;
  difference: number;
}

export interface CatalogBundlesResponse {
  catalogVersion: string;
  currency: string;
  professions: CatalogBundleProfession[];
  formats: CatalogBundleFormat[];
  families: CatalogBundleFamily[];
  classicUpgrades: CatalogClassicUpgrade[];
  addOns: {
    writing: CatalogBundleAddOn[];
    speaking: CatalogBundleAddOn[];
  };
}
