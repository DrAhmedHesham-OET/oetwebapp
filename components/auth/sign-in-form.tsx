'use client';

import React, { useState } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { AnimatePresence, motion, useReducedMotionConfig } from 'motion/react';
import { motionTokens, prefersReducedMotion } from '@/lib/motion';
import { readErrorMessage } from '@/lib/read-error-message';
import AuthModeSwitch from '@/components/auth/auth-mode-switch';
import { AuthScreenShell } from '@/components/auth/auth-screen-shell';
import { PasswordField } from '@/components/auth/password-field';
import { SocialSignInButtons } from '@/components/auth/social-sign-in-buttons';
import { ExpiredSubscriptionModal } from '@/components/auth/expired-subscription-modal';
import { useAuth } from '@/contexts/auth-context';
import { useSignupCatalog } from '@/lib/hooks/use-signup-catalog';
import { resolveAuthenticatedDestination } from '@/lib/auth-routes';
import { appendAuthNextParam, AUTH_ROUTES, getAuthFlowLinks } from '@/lib/auth/routes';
import { authNextQuery, normalizeAuthNextPath } from '@/lib/auth/next-path';
import { rememberPasswordResetReturn } from '@/lib/auth/password-reset-otp';
import styles from '@/components/auth/auth-screen-shell.module.scss';
import { trackMarketing } from '@/lib/marketing/tags';

interface SignInFormProps {
  nextHref?: string | null;
  initialEmail?: string | null;
  externalError?: string | null;
  /** Set when the sign-in redirect was triggered by a lost session, not a
   * user-initiated navigation — e.g. `signed_out_elsewhere` (security spec
   * §3.1: another device signed in) or `session_revoked` (an admin or the
   * account holder revoked this session). */
  reason?: string | null;
}

function readErrorCode(error: unknown): string | null {
  if (!error || typeof error !== 'object' || !('code' in error)) {
    return null;
  }

  return String(error.code);
}


function readLinkTokenFromFragment(): string | null {
  if (typeof window === 'undefined') return null;
  const hash = window.location.hash.startsWith('#') ? window.location.hash.slice(1) : window.location.hash;
  return new URLSearchParams(hash).get('link');
}

function resolveExternalErrorMessage(errorCode?: string | null): string | null {
  switch (errorCode) {
    case 'external_auth_link_required':
      return null; // Shown as the link notice above the form, not as an error.
    case 'external_auth_cancelled':
      return 'Sign-in was cancelled. Choose Google or Apple to try again, or sign in with your email.';
    case 'external_auth_not_configured':
      return 'This social sign-in provider is not configured yet.';
    case 'external_auth_role_not_supported':
      return 'Social sign-in is available for learner self-service accounts only.';
    case 'account_suspended':
      return 'This account is not available for sign-in.';
    case 'external_auth_failed':
      return 'The social sign-in request could not be completed.';
    case 'external_auth_pkce_required':
    case 'external_auth_pkce_failed':
    case 'external_auth_nonce_mismatch':
      return 'That sign-in could not be verified. Choose Google or Apple to try again, or sign in with your email.';
    default:
      return errorCode ? 'The social sign-in request could not be completed.' : null;
  }
}

function resolveSignOutReasonMessage(reason?: string | null): string | null {
  switch (reason) {
    case 'signed_out_elsewhere':
      return 'You were signed out because this account signed in on another device.';
    case 'session_revoked':
      return 'You were signed out because account or device security revoked this session (for example, after a newer device was approved). Sign in again to continue.';
    case 'device_replaced':
    case 'device_limit_replaced':
      return 'You were signed out because a new device was approved for this account under its device-sharing security rule. If this was not you, reset your password and contact support.';
    case 'device_limit_reduced':
      return 'You were signed out because an administrator reduced the allowed device limit for this account.';
    default:
      return null;
  }
}

export function SignInForm({ nextHref, initialEmail, externalError, reason }: SignInFormProps) {
  const router = useRouter();
  const { signIn } = useAuth();
  const { externalAuthProviders = [] } = useSignupCatalog();
  const flowLinks = getAuthFlowLinks('signIn');
  const signUpHref = appendAuthNextParam(flowLinks.primary, nextHref);
  // One stable recovery address: the destination is kept in session state (see rememberPasswordResetReturn), not in the URL.
  const forgotPasswordHref = flowLinks.secondary;
  const [email, setEmail] = useState(initialEmail ?? '');
  const [password, setPassword] = useState('');
  const [rememberMe, setRememberMe] = useState(false);
  const [error, setError] = useState<string | null>(
    resolveExternalErrorMessage(externalError) ?? resolveSignOutReasonMessage(reason),
  );
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [isExpiredSubscriptionModalOpen, setIsExpiredSubscriptionModalOpen] = useState(false);
  const [desktopRuntimeInfo, setDesktopRuntimeInfo] = useState<Awaited<ReturnType<NonNullable<typeof window.desktopBridge>['runtime']['info']>> | null>(null);
  const emailHintId = 'sign-in-email-hint';
  const errorMessageId = 'sign-in-error';
  const reducedMotion = prefersReducedMotion(useReducedMotionConfig());

  React.useEffect(() => {
    let cancelled = false;

    if (!window.desktopBridge?.runtime?.info) {
      return () => {
        cancelled = true;
      };
    }

    void window.desktopBridge.runtime.info().then((runtimeInfo) => {
      if (!cancelled) {
        setDesktopRuntimeInfo(runtimeInfo);
      }
    }).catch(() => {
      if (!cancelled) {
        setDesktopRuntimeInfo(null);
      }
    });

    return () => {
      cancelled = true;
    };
  }, []);

  // Google or Apple found an account with this email: the password below proves control, and the link is saved at this sign-in.
  const [externalLinkToken, setExternalLinkToken] = useState<string | null>(null);
  React.useEffect(() => {
    const token = readLinkTokenFromFragment();
    if (!token) return;
    // eslint-disable-next-line react-hooks/set-state-in-effect -- the fragment only exists in the browser
    setExternalLinkToken(token);
    const url = new URL(window.location.href);
    url.hash = '';
    window.history.replaceState(null, '', url.toString());
  }, []);

  const handleSubmit = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setIsSubmitting(true);
    setError(null);

    try {
      const result = await signIn(email.trim(), password, rememberMe, externalLinkToken);

      if (result.status === 'mfa_required') {
        router.replace(`/mfa/challenge${authNextQuery(nextHref)}`);
        return;
      }

      if (result.status === 'device_verification_required') {
        router.replace(`/device/verify${authNextQuery(nextHref)}`);
        return;
      }

      trackMarketing('login', { method: 'email' });
      router.replace(resolveAuthenticatedDestination(result.session.currentUser, nextHref));
    } catch (authError) {
      if (readErrorCode(authError) === 'email_verification_required') {
        const query = new URLSearchParams({ email: email.trim() });
        const normalizedNext = normalizeAuthNextPath(nextHref);
        if (normalizedNext) {
          query.set('next', normalizedNext);
        }

        router.replace(`/verify-email?${query.toString()}`);
        return;
      }

      if (readErrorCode(authError) === 'subscription_expired') {
        setIsExpiredSubscriptionModalOpen(true);
        return;
      }

      let nextError = readErrorMessage(authError, 'Unable to complete the authentication request.');
      if (
        readErrorCode(authError) === 'invalid_credentials'
        && desktopRuntimeInfo?.isPackaged
        && desktopRuntimeInfo.activeBackendUrl
        && /^https?:\/\/(?:127\.0\.0\.1|localhost|\[::1\])/i.test(desktopRuntimeInfo.activeBackendUrl)
      ) {
        nextError = `${nextError} This desktop build is currently using the local auth server (${desktopRuntimeInfo.activeBackendUrl}), so credentials from your live web account will not work here.`;
      }

      setError(nextError);
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <AuthScreenShell
      brandHref={AUTH_ROUTES.signIn}
      brandLabel="OET"
      eyebrow=""
      title="Welcome back"
      subtitle="Sign in to continue your OET preparation"
      footer={
        <>
          New to OET with Dr Hesham?{' '}
          <Link className={styles.link} href={signUpHref}>
            Sign Up
          </Link>
        </>
      }
      terms={
        <Link className={styles.link} href={AUTH_ROUTES.terms}>
          Terms of use &amp; Conditions
        </Link>
      }
    >
      {/* method="post" is a defensive fallback only — handleSubmit always
          preventDefault()s and posts via fetch. Without it, a submit that
          fires before React hydration attaches the handler (slow network,
          disabled JS, race on click) falls back to the browser's native
          GET submission, putting the password in the URL/history/logs. */}
      <form onSubmit={handleSubmit} method="post" className={styles.signInForm}>
        <AuthModeSwitch mode="signIn" nextHref={nextHref} />

        <SocialSignInButtons
          providers={externalAuthProviders}
          nextHref={nextHref}
          dividerLabel="or continue with email"
        />

        {externalLinkToken ? (
          <p className={`${styles.notice} ${styles.noticeSuccess}`.trim()} role="status">
            We found an account with this email. Sign in with your password once to link it, or use Forgot Password to set one.
          </p>
        ) : null}

        <div className={styles.field}>
          <label htmlFor="email">Email Address</label>
          <input
            id="email"
            name="email"
            type="email"
            className={styles.input}
            placeholder="you@example.com"
            value={email}
            onChange={(event) => setEmail(event.target.value)}
            autoComplete="email"
            aria-describedby={error ? `${emailHintId} ${errorMessageId}` : emailHintId}
            aria-invalid={Boolean(error)}
            inputMode="email"
            spellCheck={false}
            required
          />
          <p id={emailHintId} className={styles.fieldHint}>
            We&apos;ll never share your email with anyone else.
          </p>
        </div>

        <div className={styles.signInPasswordField}>
          <PasswordField
            id="password"
            name="password"
            label="Password"
            placeholder="Enter your password"
            value={password}
            onChange={(event) => setPassword(event.target.value)}
            autoComplete="current-password"
            aria-describedby={error ? errorMessageId : undefined}
            aria-invalid={Boolean(error)}
            required
          />
        </div>

        <div className={`${styles.metaRow} ${styles.signInMetaRow}`.trim()}>
          <label className={styles.checkbox} htmlFor="remember">
            <input
              id="remember"
              type="checkbox"
              checked={rememberMe}
              onChange={(event) => setRememberMe(event.target.checked)}
            />
            <span>Remember Me</span>
          </label>

          <Link className={styles.link} href={forgotPasswordHref} onClick={() => rememberPasswordResetReturn(nextHref)}>
            Forgot Password?
          </Link>
        </div>

        {error ? (
          <AnimatePresence mode="wait">
            <motion.p
              id={errorMessageId}
              role="alert"
              aria-live="assertive"
              key="error"
              initial={reducedMotion ? false : { opacity: 0, y: -6, height: 0 }}
              animate={{ opacity: 1, y: 0, height: 'auto' }}
              exit={reducedMotion ? { opacity: 0 } : { opacity: 0, y: -6, height: 0 }}
              transition={reducedMotion ? { duration: 0 } : { duration: motionTokens.duration.fast, ease: motionTokens.ease.entrance }}
              className={`${styles.notice} ${styles.noticeDanger}`.trim()}
            >
              {error}
            </motion.p>
          </AnimatePresence>
        ) : null}

        <button
          className={`${styles.submit} ${styles.signInSubmit}`.trim()}
          type="submit"
          disabled={isSubmitting}
        >
          {isSubmitting ? 'Signing In…' : 'Sign In'}
        </button>
      </form>

      <ExpiredSubscriptionModal
        open={isExpiredSubscriptionModalOpen}
        onClose={() => setIsExpiredSubscriptionModalOpen(false)}
      />
    </AuthScreenShell>
  );
}
