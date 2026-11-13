'use client';

import { useEffect, useState } from 'react';
import { MessageCircle } from 'lucide-react';

import { useAuth } from '@/contexts/auth-context';
import {
  buildSupportHelpWhatsAppLink,
  buildWhatsAppUrl,
  displayWhatsAppNumber,
  fetchSupportWhatsApp,
  type SupportHelpDetails,
  type SupportWhatsAppSettings,
} from '@/lib/billing/whatsapp';
import { cn } from '@/lib/utils';

/**
 * Two WhatsApp CTAs, deliberately separate (owner brief 13 Nov 2026, PAY-03):
 *
 *  - {@link SendProofOnWhatsAppButton} forwards the payment-proof message of a submission that ALREADY EXISTS.
 *    The text is built by the server from the locked checkout order (every item, total, method, proof id,
 *    order id), so this button renders nothing until it is given one. It can never produce a payment claim
 *    on its own.
 *  - {@link ContactSupportWhatsAppButton} is a neutral "I need help" message. It never says a payment or a
 *    proof was sent.
 */

function useSupportSettings(): SupportWhatsAppSettings | null {
  const [settings, setSettings] = useState<SupportWhatsAppSettings | null>(null);

  useEffect(() => {
    let cancelled = false;
    void fetchSupportWhatsApp().then((value) => {
      if (!cancelled) setSettings(value);
    });
    return () => {
      cancelled = true;
    };
  }, []);

  return settings;
}

function ctaClassName(variant: 'solid' | 'outline', className?: string) {
  return cn(
    'inline-flex min-h-11 items-center justify-center gap-2 rounded-xl px-5 py-2.5 text-sm font-semibold transition',
    variant === 'solid'
      ? 'bg-[#25D366] text-white hover:brightness-95'
      : 'border border-[#25D366]/40 bg-[#25D366]/10 text-[#128C7E] hover:bg-[#25D366]/20',
    className,
  );
}

export interface SendProofOnWhatsAppButtonProps {
  /** `whatsAppUrl` of a submitted proof row (server-built). Preferred. */
  whatsAppUrl?: string | null;
  /** `shareMessage` of a submitted proof row; used with the support number when no `whatsAppUrl` is present. */
  shareMessage?: string | null;
  label?: string;
  className?: string;
  /** `solid` is the WhatsApp-green CTA; `outline` sits next to a primary action. */
  variant?: 'solid' | 'outline';
}

export function SendProofOnWhatsAppButton({
  whatsAppUrl,
  shareMessage,
  label = 'Send on WhatsApp',
  className,
  variant = 'solid',
}: SendProofOnWhatsAppButtonProps) {
  const settings = useSupportSettings();

  const message = shareMessage?.trim() ?? '';
  const href = whatsAppUrl?.trim()
    || (message ? buildWhatsAppUrl(settings?.whatsAppNumber, message) : '');
  // No submission behind it -> no button. A payment claim must never be offered without a stored proof.
  if (!href) return null;

  return (
    <a
      href={href}
      target="_blank"
      rel="noopener noreferrer"
      className={ctaClassName(variant, className)}
    >
      <MessageCircle className="h-4 w-4" aria-hidden="true" /> {label}
    </a>
  );
}

export interface ContactSupportWhatsAppButtonProps {
  /** The order the learner is asking about, when one is known. Every item is listed. */
  help?: SupportHelpDetails;
  label?: string;
  className?: string;
  variant?: 'solid' | 'outline';
}

export function ContactSupportWhatsAppButton({
  help,
  label,
  className,
  variant = 'outline',
}: ContactSupportWhatsAppButtonProps) {
  const { user } = useAuth();
  const settings = useSupportSettings();

  const href = buildSupportHelpWhatsAppLink(
    {
      ...help,
      name: help?.name ?? user?.displayName?.trim() ?? undefined,
      email: help?.email ?? user?.email ?? undefined,
    },
    { number: settings?.whatsAppNumber },
  );
  const resolvedLabel = label ?? `WhatsApp ${displayWhatsAppNumber(settings?.whatsAppNumber)}`;

  return (
    <a
      href={href}
      target="_blank"
      rel="noopener noreferrer"
      className={ctaClassName(variant, className)}
    >
      <MessageCircle className="h-4 w-4" aria-hidden="true" /> {resolvedLabel}
    </a>
  );
}
