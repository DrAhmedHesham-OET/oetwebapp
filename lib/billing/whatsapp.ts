/**
 * WhatsApp helpers for the billing surfaces.
 *
 * Two kinds of message exist, and they must never be confused:
 *  - the PAYMENT-PROOF message is built by the SERVER from the locked checkout order of a submission that
 *    already exists (items, total, method, proof id, order id) and arrives as `shareMessage` / `whatsAppUrl`
 *    on the submitted proof row. The browser never composes a payment claim;
 *  - the HELP message below is neutral: it asks for help and never says anything was paid or submitted.
 *
 * wa.me links can only pre-fill TEXT, so a screenshot can never be attached by a link: the proof itself is
 * uploaded to the platform first, and staff open it in the admin panel.
 */

import { apiClient } from '@/lib/api';

/**
 * Fallback support number, digits only (no '+'). The live value is admin-editable
 * via RuntimeSettings (`support.whatsAppNumber`, seeded with this same number by
 * migration 20260729092000) and read through {@link fetchSupportWhatsApp}; this
 * constant only covers the case where that read fails, so a support CTA never
 * renders as a dead link.
 */
export const PLATFORM_WHATSAPP = '447961725989';

/** `GET /v1/support/whatsapp` — anonymous; the number is printed publicly. */
export interface SupportWhatsAppSettings {
  whatsAppNumber: string | null;
  /** Admin template for the SERVER-built proof message; the browser does not render it. */
  whatsAppProofTemplate: string | null;
}

/**
 * wa.me accepts digits only — an admin pasting "+44 7961 725989" would otherwise
 * produce a dead link. The backend normalises on write; this repeats it on read so a
 * value stored before that validation landed still dials.
 */
export function normalizeWhatsAppNumber(value: string | null | undefined): string | null {
  const digits = (value ?? '').replace(/\D/g, '');
  return digits.length > 0 ? digits : null;
}

export function displayWhatsAppNumber(value: string | null | undefined): string {
  return `+${normalizeWhatsAppNumber(value) ?? PLATFORM_WHATSAPP}`;
}

let supportSettingsPromise: Promise<SupportWhatsAppSettings> | null = null;

/**
 * Reads the admin-configured support channel. Cached for the page session — the
 * number is rendered on several surfaces and changes at most a few times a year.
 * Never rejects: an unreachable settings read must not hide a support CTA.
 */
export function fetchSupportWhatsApp(): Promise<SupportWhatsAppSettings> {
  supportSettingsPromise ??= apiClient
    .get<SupportWhatsAppSettings>('/v1/support/whatsapp')
    .catch(() => {
      // A failed read answers with the built-in number now but is not remembered: the next call tries again.
      supportSettingsPromise = null;
      return { whatsAppNumber: null, whatsAppProofTemplate: null };
    });
  return supportSettingsPromise;
}

/** Drops the cached read so a settings change is picked up without a reload. */
export function clearSupportWhatsAppCache(): void {
  supportSettingsPromise = null;
}

/** `https://wa.me/<digits>?text=<encoded>`; falls back to the platform number when none is configured. */
export function buildWhatsAppUrl(number: string | null | undefined, text: string): string {
  const digits = normalizeWhatsAppNumber(number) ?? PLATFORM_WHATSAPP;
  return `https://wa.me/${digits}?text=${encodeURIComponent(text)}`;
}

export interface SupportHelpItem {
  name: string;
  quantity?: number;
  amount?: number;
}

/** What the neutral help message may mention. Every field is optional: with nothing it is a plain greeting. */
export interface SupportHelpDetails {
  name?: string;
  email?: string;
  /** Every item of the order the learner is asking about (never only the first one). */
  items?: SupportHelpItem[];
  currency?: string;
  total?: number;
  orderId?: string;
}

function money(amount: number, currency: string | undefined): string {
  return `${amount.toFixed(2)}${currency ? ` ${currency}` : ''}`;
}

/**
 * The neutral help message. It deliberately contains no statement that a payment or proof was sent:
 * a payment claim exists only after a proof submission (see the server-built `shareMessage`).
 */
export function buildSupportHelpMessage(details: SupportHelpDetails = {}): string {
  const items = (details.items ?? []).filter((item) => item.name.trim().length > 0);
  const lines: string[] = ['Hello OET team, I need help with my order.'];

  if (items.length > 0) {
    lines.push('', 'Order items');
    items.forEach((item, index) => {
      const quantity = item.quantity && item.quantity > 1 ? ` x${item.quantity}` : '';
      const amount = item.amount != null ? ` - ${money(item.amount, details.currency)}` : '';
      lines.push(`${index + 1}. ${item.name}${quantity}${amount}`);
    });
  }
  if (details.total != null) lines.push(`Order total: ${money(details.total, details.currency)}`);
  if (details.orderId) lines.push(`Order ID: ${details.orderId}`);
  if (details.name) lines.push(`Name: ${details.name}`);
  if (details.email) lines.push(`Registered email: ${details.email}`);

  return lines.join('\n');
}

export function buildSupportHelpWhatsAppLink(
  details: SupportHelpDetails = {},
  options?: { number?: string | null },
): string {
  return buildWhatsAppUrl(options?.number, buildSupportHelpMessage(details));
}
