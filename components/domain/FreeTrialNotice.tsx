'use client';

import { useEffect, useId, useRef, useState } from 'react';
import Link from 'next/link';
import { usePathname, useRouter } from 'next/navigation';
import { ArrowRight, Clock, Gift, Hourglass, LifeBuoy, MailCheck, PlayCircle, ShieldAlert, Sparkles, Wallet } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Modal } from '@/components/ui/modal';
import { analytics } from '@/lib/analytics';
import { cn } from '@/lib/utils';
import { claimFreeTrial, FREE_TRIAL_UPGRADE_HREF, recordFreeTrialUpgradeClick } from '@/lib/api/free-trial';

/**
 * The one-time Free Practice Trial's candidate-facing messages (owner specification of 8 Dec 2026, section "Messages"). Every start
 * point that refuses a trial start (HTTP 402, code `free_trial_*`) shows THIS card, never "Subscription required" and never a
 * generic credits dialog. The titles equal FreeTrialMessages.Text on the server: a refusal message starts with its title, which is
 * how a message that lost its error fields is still recognised.
 */

export const FREE_TRIAL_CODE_PREFIX = 'free_trial_';
export const FREE_TRIAL_CENTRE_HREF = '/free-practice';

export type FreeTrialCode =
  | 'free_trial_email_unverified'
  | 'free_trial_vpn_detected'
  | 'free_trial_redeemed'
  | 'free_trial_under_review'
  | 'free_trial_exhausted'
  | 'free_trial_insufficient'
  | 'free_trial_active_attempt'
  | 'free_trial_disposable_email'
  | 'free_trial_no_content'
  | 'free_trial_disabled'
  | 'free_trial_shared_device'
  | 'free_trial_not_offered_active'
  | 'free_trial_not_offered_past'
  | 'free_trial_not_offered_other'
  | 'free_trial_not_available'
  | 'free_trial_paused'
  | 'free_trial_skill_paused'
  | 'free_trial_grants_paused'
  | 'free_trial_expired'
  | 'free_trial_attempt_limit'
  | 'free_trial_deferred';

const TITLE_BY_CODE: Record<FreeTrialCode, string> = {
  free_trial_email_unverified: 'Verify your email to unlock your free credits',
  free_trial_vpn_detected: 'VPN or Proxy Detected',
  free_trial_redeemed: 'Free Trial Already Redeemed',
  free_trial_under_review: 'Your Free Trial Is Under Review',
  free_trial_exhausted: 'Ready to Take Your OET Preparation Further?',
  free_trial_insufficient: 'Not enough free credits for this activity',
  free_trial_active_attempt: 'Finish your current free activity first',
  free_trial_disposable_email: 'Use a permanent email address',
  free_trial_no_content: 'Your free practice is being prepared',
  free_trial_disabled: 'Free practice is not available on your account',
  // Incident hotfix 11 Dec 2026: truthful, state-specific wording (never "redeemed" unless the history says so).
  free_trial_not_offered_active: 'Your course is active',
  free_trial_not_offered_past: 'Free offer not available',
  free_trial_not_offered_other: 'Free offer not available',
  free_trial_not_available: 'Free offer not available',
  free_trial_shared_device: 'Free Trial Already Used on This Device',
  // Switches, limits and expiry (owner directive 9 Dec 2026): temporary or configured pauses. Credits are never deducted by any of them.
  free_trial_paused: 'Free practice is paused for now',
  free_trial_skill_paused: 'This free activity is paused for now',
  free_trial_grants_paused: 'Free credits are not being issued right now',
  free_trial_expired: 'Your free practice credits have expired',
  free_trial_attempt_limit: 'You have used the free attempts for this activity',
  free_trial_deferred: 'Free practice will reopen soon',
};

/** The refusal details the server sends as field errors. */
interface FreeTrialRefusal {
  code: FreeTrialCode;
  title: string;
  body: string;
  message: string;
  upgradeUrl: string;
  supportUrl: string | null;
  cost: number | null;
  balance: number | null;
  options: string[];
  resumeUrl: string | null;
  activeUntil: string | null;
  /** When free practice for the activity opens again (a usage limit or spend cap reset). */
  resetsAt: string | null;
  promo: { title: string; text: string; endsAt: string | null } | null;
}

type ErrorLike = { code?: unknown; message?: unknown; fieldErrors?: Array<{ field?: string; message?: string }> };

export function isFreeTrialCode(code: unknown): code is FreeTrialCode {
  return typeof code === 'string' && code in TITLE_BY_CODE;
}

export function isFreeTrialError(err: unknown): boolean {
  return typeof err === 'object' && err !== null && isFreeTrialCode((err as ErrorLike).code);
}

function codeFromMessage(message: string): FreeTrialCode | null {
  for (const [code, title] of Object.entries(TITLE_BY_CODE) as Array<[FreeTrialCode, string]>) {
    if (message.startsWith(`${title}.`) || message === title) return code;
  }
  return null;
}

/** True for the message of a trial refusal. */
export function isFreeTrialMessage(message: string | null | undefined): boolean {
  return typeof message === 'string' && codeFromMessage(message) !== null;
}

function bodyOf(message: string, title: string): string {
  return message.startsWith(title) ? message.slice(title.length).replace(/^\.\s*/, '') : message;
}

let latestRefusal: FreeTrialRefusal | null = null;

/** Records a trial refusal's details (options, resume link, promo) right before the caller stores its message and shows the card. */
export function recordFreeTrialRefusal(err: unknown): void {
  if (!isFreeTrialError(err)) return;
  const e = err as ErrorLike;
  const code = e.code as FreeTrialCode;
  const find = (field: string) => e.fieldErrors?.find((entry) => entry.field === field)?.message ?? null;
  const title = find('title') ?? TITLE_BY_CODE[code];
  const message = typeof e.message === 'string' && e.message ? e.message : title;
  const number = (value: string | null) => (value !== null && Number.isFinite(Number(value)) ? Number(value) : null);
  const promoTitle = find('promoTitle');
  const promoText = find('promoText');
  latestRefusal = {
    code,
    title,
    body: bodyOf(message, title),
    message,
    upgradeUrl: find('upgradeUrl') ?? FREE_TRIAL_UPGRADE_HREF,
    supportUrl: find('supportUrl'),
    cost: number(find('cost')),
    balance: number(find('balance')),
    options: (find('options') ?? '').split('|').map((option) => option.trim()).filter(Boolean),
    resumeUrl: find('resumeUrl'),
    activeUntil: find('activeUntil'),
    resetsAt: find('resetsAt'),
    promo: promoTitle || promoText ? { title: promoTitle ?? '', text: promoText ?? '', endsAt: find('promoEndsAt') } : null,
  };
}

/** Records the refusal and returns its message (which always starts with the title, so the card can be recognised later). */
export function readFreeTrialMessage(err: unknown): string {
  recordFreeTrialRefusal(err);
  const e = err as ErrorLike;
  const code = e.code as FreeTrialCode;
  const message = typeof e.message === 'string' ? e.message : '';
  return isFreeTrialMessage(message) ? message : `${TITLE_BY_CODE[code]}. ${message}`.trim();
}

function refusalFor(message: string): FreeTrialRefusal {
  const recorded = latestRefusal;
  if (recorded && recorded.message === message) return recorded;
  const code = codeFromMessage(message) ?? 'free_trial_exhausted';
  const title = TITLE_BY_CODE[code];
  return {
    code,
    title,
    body: bodyOf(message, title),
    message,
    upgradeUrl: FREE_TRIAL_UPGRADE_HREF,
    supportUrl: null,
    cost: null,
    balance: null,
    options: [],
    resumeUrl: null,
    activeUntil: null,
    resetsAt: null,
    promo: null,
  };
}

/** Upgrade URLs stay on this site: an absolute address of the app becomes its path, anything else falls back to the packages page. */
export function inAppUpgradeHref(url: string | null | undefined): string {
  if (!url) return FREE_TRIAL_UPGRADE_HREF;
  if (url.startsWith('/')) return url;
  try {
    const parsed = new URL(url);
    if (parsed.hostname === 'app.oetwithdrhesham.co.uk' || (typeof window !== 'undefined' && parsed.host === window.location.host)) {
      return `${parsed.pathname}${parsed.search}` || FREE_TRIAL_UPGRADE_HREF;
    }
  } catch {
    // Not a URL.
  }
  return FREE_TRIAL_UPGRADE_HREF;
}

function iconFor(code: FreeTrialCode) {
  switch (code) {
    case 'free_trial_email_unverified':
    case 'free_trial_disposable_email':
      return MailCheck;
    case 'free_trial_vpn_detected':
      return ShieldAlert;
    case 'free_trial_under_review':
    case 'free_trial_no_content':
    case 'free_trial_paused':
    case 'free_trial_skill_paused':
    case 'free_trial_grants_paused':
    case 'free_trial_deferred':
      return Hourglass;
    case 'free_trial_expired':
      return Clock;
    case 'free_trial_shared_device':
      return ShieldAlert;
    case 'free_trial_active_attempt':
      return PlayCircle;
    case 'free_trial_insufficient':
      return Wallet;
    default:
      return Sparkles;
  }
}

function formatLocal(value: string | null): string | null {
  if (!value) return null;
  const ms = Date.parse(value);
  if (!Number.isFinite(ms)) return null;
  return new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'long', year: 'numeric', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
    .format(new Date(ms));
}

/** The live "Ready to Take Your OET Preparation Further?" offer, shown only while the administrator's promotion is live. */
export function FreeTrialPromoBox({ promo, className }: { promo: { title: string; text: string; endsAt: string | null }; className?: string }) {
  const ends = formatLocal(promo.endsAt);
  return (
    <div
      data-testid="free-trial-promo"
      className={cn('rounded-2xl border border-amber-400/60 bg-amber-50 px-4 py-3 text-left text-sm text-slate-900 dark:bg-amber-400/10 dark:text-amber-100', className)}
    >
      <p className="flex items-center gap-2 font-bold">
        <Gift className="h-4 w-4 shrink-0 text-amber-600" aria-hidden />
        {promo.title || 'Limited-time offer'}
      </p>
      {promo.text ? <p className="mt-1 leading-6">{promo.text}</p> : null}
      {ends ? <p className="mt-1 text-xs font-semibold text-amber-800 dark:text-amber-200">Offer ends {ends}.</p> : null}
    </div>
  );
}

/**
 * The trial's message card, shared by the modal, the inline panel and the Free Practice Centre. Never shows a provider, never says
 * "exhausted" while usable credits remain (the server decides the code), and always keeps the free balance apart from paid credits.
 */
export function FreeTrialMessageCard({
  message,
  surface,
  onBack,
  className,
}: {
  message: string;
  surface: 'modal' | 'inline' | 'centre';
  onBack?: () => void;
  className?: string;
}) {
  const router = useRouter();
  const pathname = usePathname();
  const titleId = useId();
  const refusal = refusalFor(message);
  const Icon = iconFor(refusal.code);
  const shown = useRef<string | null>(null);
  const [checking, setChecking] = useState(false);
  const [checkResult, setCheckResult] = useState<string | null>(null);

  useEffect(() => {
    if (shown.current === message) return;
    shown.current = message;
    analytics.track('free_trial_message_impression', { surface, code: refusal.code });
  }, [message, surface, refusal.code]);

  const upgradeHref = inAppUpgradeHref(refusal.upgradeUrl);
  const upgrade = () => {
    analytics.track('free_trial_upgrade_click', { surface, code: refusal.code });
    void recordFreeTrialUpgradeClick(`${surface}:${refusal.code}`);
    router.push(upgradeHref);
  };

  const checkAgain = async () => {
    setChecking(true);
    setCheckResult(null);
    try {
      const status = await claimFreeTrial();
      if (status.state === 'vpn_detected') {
        setCheckResult('We still detect a VPN, proxy or Tor connection. Turn it off, then check again.');
      } else {
        setCheckResult('Thank you. Your connection is fine now.');
        router.push(FREE_TRIAL_CENTRE_HREF);
      }
    } catch {
      setCheckResult('We could not check your connection right now. Please try again in a moment.');
    } finally {
      setChecking(false);
    }
  };

  const showUpgrade = refusal.code !== 'free_trial_vpn_detected' && refusal.code !== 'free_trial_email_unverified'
    && refusal.code !== 'free_trial_active_attempt' && refusal.code !== 'free_trial_no_content';
  const onCentre = pathname === FREE_TRIAL_CENTRE_HREF;
  const activeUntil = formatLocal(refusal.activeUntil);
  const resetsAt = formatLocal(refusal.resetsAt);

  return (
    <section
      aria-labelledby={titleId}
      data-testid="free-trial-message-card"
      data-code={refusal.code}
      className={cn(
        'relative mx-auto w-full max-w-md rounded-3xl border-2 border-primary bg-gradient-to-br from-lavender via-surface to-lavender px-5 pb-5 pt-6 text-center shadow-lg shadow-primary/15',
        className,
      )}
    >
      <div className="flex items-center justify-center gap-3">
        <Icon className="h-9 w-9 shrink-0 text-primary" aria-hidden />
        <h3 id={titleId} className="text-balance text-left text-xl font-extrabold leading-tight text-navy sm:text-2xl">
          {refusal.title}
        </h3>
      </div>

      <p className="mt-4 text-sm leading-6 text-muted">{refusal.body}</p>

      {refusal.code === 'free_trial_insufficient' && refusal.cost !== null && refusal.balance !== null ? (
        <div className="mx-auto mt-4 grid max-w-xs grid-cols-2 gap-2 text-sm">
          <div className="rounded-2xl border border-primary/20 bg-surface/80 px-3 py-2">
            <p className="text-xs text-muted">This activity</p>
            <p className="text-lg font-extrabold tabular-nums text-navy">{refusal.cost} credits</p>
          </div>
          <div className="rounded-2xl border border-primary/20 bg-surface/80 px-3 py-2">
            <p className="text-xs text-muted">Free credits left</p>
            <p className="text-lg font-extrabold tabular-nums text-primary">{refusal.balance}</p>
          </div>
        </div>
      ) : null}

      {refusal.options.length > 0 ? (
        <div className="mt-4 text-left text-sm">
          <p className="font-semibold text-navy">You can still start:</p>
          <ul className="mt-1 list-disc pl-5 text-muted">
            {refusal.options.map((option) => (
              <li key={option}>{option}</li>
            ))}
          </ul>
        </div>
      ) : null}

      {refusal.code === 'free_trial_active_attempt' && activeUntil ? (
        <p className="mt-3 inline-flex items-center gap-1.5 rounded-full bg-primary/10 px-3 py-1 text-xs font-semibold text-navy">
          <Clock className="h-4 w-4 text-primary" aria-hidden />
          Your current activity stays open until {activeUntil}.
        </p>
      ) : null}

      {refusal.code === 'free_trial_deferred' && resetsAt ? (
        <p className="mt-3 inline-flex items-center gap-1.5 rounded-full bg-primary/10 px-3 py-1 text-xs font-semibold text-navy">
          <Clock className="h-4 w-4 text-primary" aria-hidden />
          Free practice reopens {resetsAt} (your time). Your free credits are unchanged.
        </p>
      ) : null}

      {refusal.promo ? <FreeTrialPromoBox promo={refusal.promo} className="mt-4" /> : null}

      {checkResult ? <p role="status" className="mt-3 text-sm font-semibold text-navy">{checkResult}</p> : null}

      <div className="mt-5 flex flex-col gap-2.5">
        {refusal.code === 'free_trial_vpn_detected' ? (
          <Button size="lg" onClick={() => void checkAgain()} disabled={checking} className="w-full">
            {checking ? 'Checking...' : 'Check Connection Again'}
          </Button>
        ) : null}
        {refusal.code === 'free_trial_email_unverified' || refusal.code === 'free_trial_disposable_email' ? (
          <Button size="lg" onClick={() => router.push(refusal.code === 'free_trial_disposable_email' ? '/settings' : '/verify-email')} className="w-full">
            {refusal.code === 'free_trial_disposable_email' ? 'Update my email address' : 'Verify my email'}
            <ArrowRight className="h-5 w-5 shrink-0" aria-hidden />
          </Button>
        ) : null}
        {refusal.code === 'free_trial_under_review' || refusal.code === 'free_trial_disabled' || refusal.code === 'free_trial_shared_device' ? (
          <Link
            href={refusal.supportUrl && refusal.supportUrl.startsWith('/') ? refusal.supportUrl : '/support'}
            prefetch={false}
            className="inline-flex min-h-11 w-full items-center justify-center gap-2 rounded-lg bg-primary px-5 py-2.5 text-sm font-semibold text-white shadow-sm hover:bg-primary/90"
          >
            <LifeBuoy className="h-5 w-5 shrink-0" aria-hidden />
            Contact Support
          </Link>
        ) : null}
        {refusal.code === 'free_trial_active_attempt' && refusal.resumeUrl ? (
          <Button size="lg" onClick={() => router.push(refusal.resumeUrl as string)} className="w-full">
            Resume my current activity
            <ArrowRight className="h-5 w-5 shrink-0" aria-hidden />
          </Button>
        ) : null}
        {refusal.code === 'free_trial_not_offered_active' ? (
          <Button size="lg" variant="outline" onClick={() => router.push('/dashboard')} className="w-full bg-surface/70">
            Go to Dashboard
          </Button>
        ) : null}
        {showUpgrade ? (
          <Button
            size="lg"
            onClick={upgrade}
            className="w-full bg-gradient-to-r from-violet-600 to-purple-700 text-white shadow-md shadow-primary/25 hover:from-violet-500 hover:to-purple-600"
          >
            Explore Subscriptions &amp; Packages
            <ArrowRight className="h-5 w-5 shrink-0" aria-hidden />
          </Button>
        ) : null}
        {!onCentre && surface !== 'centre' ? (
          <Button variant="outline" size="lg" onClick={() => router.push(FREE_TRIAL_CENTRE_HREF)} className="w-full bg-surface/70">
            Open Free Practice Centre
          </Button>
        ) : null}
        {onBack ? (
          <Button variant="ghost" size="lg" onClick={onBack} className="w-full">
            Back
          </Button>
        ) : null}
      </div>
    </section>
  );
}

/** The inline state for pages that render a refusal in place. */
export function FreeTrialPanel({ message, className }: { message: string; className?: string }) {
  return <FreeTrialMessageCard message={message} surface="inline" className={cn('mt-5', className)} />;
}

export function FreeTrialModal({ open, message, onClose }: { open: boolean; message: string; onClose: () => void }) {
  return (
    <Modal
      open={open}
      onClose={onClose}
      ariaLabel={refusalFor(message).title}
      className="border-transparent bg-transparent shadow-none"
      bodyClassName="px-3 pb-3 pt-3 sm:px-4 sm:pb-4"
    >
      <FreeTrialMessageCard message={message} surface="modal" onBack={onClose} />
    </Modal>
  );
}
