/**
 * Tutor Book "Digital edition coming soon" offer (owner brief v1.2, 8 Dec 2026, sections 04-05). Mirrors
 * GET /v1/tutor-book/offer and GET /v1/admin/tutor-book/digital-reservations in
 * backend/src/OetLearner.Api/Endpoints/TutorBookEndpoints.cs (service: Services/TutorBook/TutorBookDigitalOffer.cs).
 */
import { apiRequest } from './client';

export const TUTOR_BOOK_OFFER_CODE = 'tutorbook-digital';
export const TUTOR_BOOK_PLAN_CODE = 'tutor-book';
export const TUTOR_BOOK_PACKAGE_SLUG = 'tutorbook-first-edition-2026';
export const TUTOR_BOOK_DEFAULT_HEADLINE = 'Discover our 2026 Tutor Book';

/** The promotion's button: the existing Subscriptions & Packages page with the £45 package selected. */
export const TUTOR_BOOK_OFFER_PACKAGES_HREF = `/subscriptions?package=${TUTOR_BOOK_PACKAGE_SLUG}&offer=${TUTOR_BOOK_OFFER_CODE}`;

/** Checkout of the £45 Tutor Book PACKAGE (never the subscriber add-on) tagged with the offer. */
export const TUTOR_BOOK_OFFER_CHECKOUT_HREF =
  `/checkout/review?productType=plan_purchase&priceId=${TUTOR_BOOK_PLAN_CODE}&quantity=1&offer=${TUTOR_BOOK_OFFER_CODE}`;

export interface TutorBookOfferStatus {
  offerCode: string;
  planCode: string;
  packageSlug: string;
  headline: string;
  planName: string | null;
  price: number | null;
  currency: string | null;
  offerOpen: boolean;
  released: boolean;
  digitalReserved: boolean;
  reservedAt: string | null;
  ownsTutorBook: boolean;
  canBuy: boolean;
}

export interface TutorBookDigitalReservationRow {
  id: string;
  userId: string;
  learnerName: string | null;
  learnerEmail: string | null;
  quoteId: string;
  subscriptionId: string | null;
  planCode: string;
  amountPaid: number;
  currency: string;
  status: string;
  createdAt: string;
}

export interface TutorBookDigitalReservations {
  total: number;
  released: boolean;
  offerOpen: boolean;
  items: TutorBookDigitalReservationRow[];
}

export const fetchTutorBookOffer = () => apiRequest<TutorBookOfferStatus>('/v1/tutor-book/offer');
export const fetchTutorBookDigitalReservations = () =>
  apiRequest<TutorBookDigitalReservations>('/v1/admin/tutor-book/digital-reservations');
