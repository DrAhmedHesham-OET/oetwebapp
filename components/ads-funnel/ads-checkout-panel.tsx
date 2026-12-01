'use client';

import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { useRouter } from 'next/navigation';
import { AlertTriangle, MailCheck, Pencil } from 'lucide-react';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { OtpCodeInput } from '@/components/auth/otp-code-input';
import { Input } from '@/components/ui/form-controls';
import { Modal } from '@/components/ui/modal';
import { useAuth } from '@/contexts/auth-context';
import { isApiError } from '@/lib/api/client';
import {
  fetchAdsFormToken,
  resendAdsCheckoutCode,
  sendAdsCheckoutCode,
  verifyAdsCheckoutCode,
  type AdsAttribution,
  type AdsCodeChallenge,
} from '@/lib/api/ads-funnel';
import type { AdsCard } from '@/lib/ads-funnel/cards';
import { adoptAdsSession } from '@/lib/ads-funnel/session';
import { adsCheckoutHref } from '@/lib/ads-funnel/state';
import { trackAdsEvent } from '@/lib/marketing/tags';

const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/;
const DEFAULT_COOLDOWN = 60;

/** Recoverable, plain-language errors. None of them says whether an account exists for the email. */
function messageFor(error: unknown): string {
  if (isApiError(error)) {
    switch (error.code) {
      case 'invalid_email': return 'Enter a valid email address.';
      case 'invalid_name': return 'Enter your full name (first and last name).';
      case 'bot_check_failed': return 'Please wait a moment, then try again. If this keeps happening, reload the page.';
      case 'otp_send_cooldown':
      case 'rate_limited': return 'A code was sent a moment ago. Please wait before asking for another one.';
      case 'invalid_otp_code': return 'That code is not right. Check the latest email we sent and try again.';
      case 'expired_otp_code': return 'This code has expired. Send a new code and use the latest one.';
      case 'otp_attempts_exceeded': return 'Too many incorrect attempts. Send a new code to try again.';
      case 'otp_send_failed': return "We couldn't send the code. Please try again.";
      case 'otp_send_limit': return 'We have sent the most codes we can for now. Please start again later, or use another email address.';
      case 'challenge_not_found': return 'This code is no longer valid. Please send a new code.';
      case 'ads_page_disabled': return 'This offer page is not available right now.';
      default: return error.userMessage || 'Something went wrong. Please try again.';
    }
  }
  return 'Something went wrong. Please check your connection and try again.';
}

export interface AdsCheckoutSelection {
  card: AdsCard;
  professionId: string | null;
  examFormat: string | null;
  country: string | null;
  displayCurrency: string | null;
  attribution: AdsAttribution;
}

/**
 * Fast checkout (owner spec v1.2 page 11): full name + email, prove the email with a 6-digit code, then the
 * existing checkout review page. No password or profile fields before payment.
 */
export function AdsCheckoutPanel({
  selection,
  onClose,
  onBeforeCheckout,
}: {
  selection: AdsCheckoutSelection | null;
  onClose: () => void;
  /** Saves the page state the checkout returns to (selections, attribution, currency). */
  onBeforeCheckout: (selection: AdsCheckoutSelection) => void;
}) {
  const router = useRouter();
  const { refreshSession } = useAuth();
  const [formToken, setFormToken] = useState('');
  const [fullName, setFullName] = useState('');
  const [email, setEmail] = useState('');
  const [website, setWebsite] = useState('');
  const [challenge, setChallenge] = useState<AdsCodeChallenge | null>(null);
  const [code, setCode] = useState('');
  const [cooldown, setCooldown] = useState(0);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [fieldErrors, setFieldErrors] = useState<{ name?: string; email?: string }>({});
  const open = selection !== null;

  const loadToken = useCallback(() => {
    fetchAdsFormToken().then(setFormToken).catch(() => setFormToken(''));
  }, []);

  useEffect(() => {
    if (open) loadToken();
  }, [open, loadToken]);

  useEffect(() => {
    if (cooldown <= 0) return undefined;
    const timer = window.setTimeout(() => setCooldown((value) => Math.max(0, value - 1)), 1000);
    return () => window.clearTimeout(timer);
  }, [cooldown]);

  const close = () => {
    setChallenge(null);
    setCode('');
    setError(null);
    onClose();
  };

  if (!selection) return null;
  const { card } = selection;
  const checkoutHref = adsCheckoutHref(card.code, card.kind);

  const sendCode = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setError(null);
    const name = fullName.trim().replace(/\s+/g, ' ');
    const address = email.trim();
    const nextErrors: { name?: string; email?: string } = {};
    if (name.length < 2) nextErrors.name = 'Enter your full name.';
    if (!EMAIL.test(address)) nextErrors.email = 'Enter a valid email address.';
    setFieldErrors(nextErrors);
    if (nextErrors.name || nextErrors.email) return;

    setBusy(true);
    try {
      const result = await sendAdsCheckoutCode({
        fullName: name,
        email: address,
        formToken,
        website,
        context: {
          professionId: selection.professionId,
          examFormat: selection.examFormat,
          productCode: card.code,
          productKind: card.kind,
          country: selection.country,
          displayCurrency: selection.displayCurrency,
          attribution: selection.attribution,
        },
      });
      setChallenge(result);
      setCode('');
      setCooldown(Math.max(0, Math.round(result.retryAfterSeconds || DEFAULT_COOLDOWN)));
      trackAdsEvent('begin_checkout', {
        itemId: card.code,
        value: card.product.displayPrice,
        currency: card.product.displayCurrency,
      });
    } catch (err) {
      if (isApiError(err) && err.code === 'otp_send_cooldown') setCooldown(DEFAULT_COOLDOWN);
      if (isApiError(err) && err.code === 'bot_check_failed') loadToken();
      setError(messageFor(err));
    } finally {
      setBusy(false);
    }
  };

  const resend = async () => {
    if (!challenge || cooldown > 0) return;
    setError(null);
    setBusy(true);
    try {
      const result = await resendAdsCheckoutCode(challenge.challengeId);
      setChallenge(result);
      setCode('');
      setCooldown(Math.max(0, Math.round(result.retryAfterSeconds || DEFAULT_COOLDOWN)));
    } catch (err) {
      if (isApiError(err) && err.code === 'otp_send_cooldown') setCooldown(DEFAULT_COOLDOWN);
      if (isApiError(err) && err.code === 'challenge_not_found') {
        setChallenge(null);
        setCode('');
      }
      setError(messageFor(err));
    } finally {
      setBusy(false);
    }
  };

  const verify = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!challenge) return;
    if (!/^\d{6}$/.test(code)) {
      setError('Enter the 6-digit code from the email.');
      return;
    }
    setError(null);
    setBusy(true);
    try {
      const result = await verifyAdsCheckoutCode(challenge.challengeId, code);
      onBeforeCheckout(selection);
      if (result.status === 'signed_in') {
        adoptAdsSession(result.session);
        trackAdsEvent('email_verified', { itemId: card.code });
        await refreshSession().catch(() => null);
        router.push(checkoutHref);
        return;
      }
      // An account that must sign in normally (MFA, staff) continues to the same checkout after sign-in.
      const params = new URLSearchParams();
      params.set('next', checkoutHref);
      params.set('email', result.email || email.trim());
      router.push(`/sign-in?${params.toString()}`);
    } catch (err) {
      // A rare race answers 409 `requires_sign_in` instead of the status object: same path as the status.
      if (isApiError(err) && err.code === 'requires_sign_in') {
        const params = new URLSearchParams();
        params.set('next', checkoutHref);
        params.set('email', email.trim());
        router.push(`/sign-in?${params.toString()}`);
        return;
      }
      if (isApiError(err) && err.code === 'challenge_not_found') {
        setChallenge(null);
        setCode('');
      }
      setError(messageFor(err));
      setBusy(false);
    }
  };

  return (
    <Modal open={open} onClose={close} title="Complete your enrolment" size="md">
      <div className="space-y-4 text-left">
        <div className="rounded-xl border border-border bg-background-light p-4">
          <p className="text-2xs font-bold uppercase tracking-[0.16em] text-muted">Selected package</p>
          <p className="mt-1 text-base font-bold text-navy">{card.name}</p>
          <p className="mt-0.5 text-sm text-navy">
            <span className="font-semibold tabular-nums">{card.price}</span>
            {card.access ? <span className="text-muted"> | {card.access}</span> : null}
          </p>
        </div>

        {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

        {!challenge ? (
          <form onSubmit={sendCode} noValidate className="space-y-4">
            <Input
              id="ads-full-name"
              label="Full name"
              placeholder="Enter your full name"
              autoComplete="name"
              value={fullName}
              onChange={(event) => setFullName(event.target.value)}
              error={fieldErrors.name}
              required
            />
            <div className="space-y-2">
              <Input
                id="ads-email"
                type="email"
                label="Email address"
                placeholder="you@example.com"
                autoComplete="email"
                inputMode="email"
                spellCheck={false}
                value={email}
                onChange={(event) => setEmail(event.target.value)}
                error={fieldErrors.email}
                aria-describedby={fieldErrors.email ? 'ads-email-error ads-email-warning' : 'ads-email-warning'}
                required
              />
              {/* Owner wording (2 Dec 2026): prominent and red, directly below the email field. */}
              <p
                id="ads-email-warning"
                role="note"
                className="flex gap-2.5 rounded-xl border border-danger/40 bg-danger/10 p-3 text-sm font-semibold leading-snug text-danger-strong"
              >
                <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
                <span>
                  Please ensure that you have access to this email address, as your verification code and important account
                  information will be sent to it.
                </span>
              </p>
            </div>
            {/* Honeypot: hidden from people and assistive technology; a bot that fills it is refused on the server. */}
            <div aria-hidden="true" className="absolute -left-[9999px] h-px w-px overflow-hidden">
              <label htmlFor="ads-website">Website</label>
              <input id="ads-website" tabIndex={-1} autoComplete="off" value={website} onChange={(event) => setWebsite(event.target.value)} />
            </div>
            <Button type="submit" fullWidth loading={busy}>
              Send verification code
            </Button>
          </form>
        ) : (
          <form onSubmit={verify} noValidate className="space-y-4">
            <div className="flex items-start gap-3 rounded-xl border border-success/30 bg-success/10 p-3.5 text-sm text-navy">
              <MailCheck className="mt-0.5 h-5 w-5 shrink-0 text-success-strong" aria-hidden="true" />
              <p>
                We sent a 6-digit code to <span className="font-semibold">{challenge.destinationHint || email.trim()}</span>. It
                may take a minute to arrive; check spam too.
              </p>
            </div>
            <fieldset
              className="space-y-2 [--auth-input-bg:var(--color-surface)] [--auth-input-border:var(--color-border)] [--auth-text:var(--color-navy)]"
              disabled={busy}
            >
              <legend className="mb-2 text-sm font-semibold text-navy">Enter the 6-digit verification code</legend>
              <OtpCodeInput id="Verification code" value={code} onChange={(next) => setCode(next.slice(0, 6))} autoFocus />
            </fieldset>
            <Button type="submit" fullWidth loading={busy} disabled={code.length !== 6}>
              Verify &amp; continue to payment
            </Button>
            <div className="flex flex-wrap items-center justify-between gap-2 text-sm">
              <button
                type="button"
                className="inline-flex items-center gap-1 font-semibold text-primary underline-offset-4 hover:underline"
                onClick={() => {
                  setChallenge(null);
                  setCode('');
                  setError(null);
                }}
              >
                <Pencil className="h-3.5 w-3.5" aria-hidden="true" /> Edit email
              </button>
              <button
                type="button"
                className="font-semibold text-primary underline-offset-4 hover:underline disabled:cursor-not-allowed disabled:text-muted disabled:no-underline"
                disabled={cooldown > 0 || busy}
                onClick={() => void resend()}
              >
                {cooldown > 0 ? `Resend code in ${cooldown}s` : 'Resend code'}
              </button>
            </div>
          </form>
        )}
      </div>
    </Modal>
  );
}
