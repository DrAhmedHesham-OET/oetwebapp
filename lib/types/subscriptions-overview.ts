// ── Settings > My Subscriptions & Packages ─────────────────────────────────────────────────────────
// Shape of GET /v1/me/subscriptions/overview (owner handover 2 Nov 2026). All dates are UTC instants; the page shows
// them in the candidate's saved time zone (`timeZone`). While a freeze runs, a paused item has no expiry date and its
// `remainingSeconds` is the exact validity saved for it.

import type { LearnerFreezeStatus } from './freeze';

export type OverviewPackageStatus = 'active' | 'frozen' | 'expired' | 'pending' | 'cancelled' | string;

export interface OverviewPackage {
  id: string;
  planCode: string;
  /** The exact purchased name. */
  name: string;
  profession: string;
  category?: string | null;
  status: OverviewPackageStatus;
  /** The original activation date. */
  activatedAt: string | null;
  expiresAt: string | null;
  /** True when the package has no end date. */
  unlimited: boolean;
  remainingSeconds: number | null;
  frozenSince?: string | null;
  entitlements: {
    writingAssessmentsRemaining: number;
    speakingSessionsRemaining: number;
    tutorBook: boolean;
    basicEnglish: boolean;
  };
}

export interface OverviewAddOn {
  id: string;
  code: string;
  name: string;
  quantity: number;
  startsAt: string | null;
  endsAt: string | null;
  frozen: boolean;
  remainingSeconds: number | null;
}

export interface OverviewCreditLot {
  id: string;
  name: string;
  sharedCredits: number;
  flexibleCredits: number;
  writingCredits: number;
  speakingCredits: number;
  /** null = unlimited */
  listeningTests: number | null;
  readingTests: number | null;
  listeningUnlimited: boolean;
  readingUnlimited: boolean;
  mockExams: number;
  startsAt: string | null;
  expiresAt: string | null;
  frozen: boolean;
  remainingSeconds: number | null;
}

export interface OverviewPurchase {
  id: string;
  number?: number | null;
  description: string;
  issuedAt: string;
  amount: number;
  currency: string;
}

export interface SubscriptionsOverview {
  serverNow: string;
  timeZone: string;
  freeze: LearnerFreezeStatus;
  packages: OverviewPackage[];
  addOns: OverviewAddOn[];
  credits: OverviewCreditLot[];
  purchases: OverviewPurchase[];
  supportPath: string;
}
