'use client';

import Link from 'next/link';
import { useRouter, useSearchParams } from 'next/navigation';
import { useEffect, useState, type FormEvent } from 'react';
import AuthModeSwitch from '@/components/auth/auth-mode-switch';
import { AuthScreenShell } from '@/components/auth/auth-screen-shell';
import styles from '@/components/auth/auth-screen-shell.module.scss';
import { PasswordField } from '@/components/auth/password-field';
import { MarketingChoices, MobileNumberField } from '@/components/auth/register/candidate-contact-fields';
import { SocialSignInButtons } from '@/components/auth/social-sign-in-buttons';
import { useAuth } from '@/contexts/auth-context';
import { resetExamDateGateCache } from '@/hooks/use-exam-date-gate';
import { captureAttribution, readAttribution } from '@/lib/attribution';
import { registerLearner } from '@/lib/auth-client';
import { resolveAuthenticatedDestination } from '@/lib/auth-routes';
import { normalizeAuthNextPath } from '@/lib/auth/next-path';
import { looksLikeInternationalNumber, suggestPhoneCountry } from '@/lib/auth/phone-country';
import { appendAuthNextParam, AUTH_ROUTES, getAuthFlowLinks } from '@/lib/auth/routes';
import { COUNTRY_OPTIONS } from '@/lib/countries';
import { useSignupCatalog } from '@/lib/hooks/use-signup-catalog';
import { trackMarketing } from '@/lib/marketing/tags';
import { readErrorMessage } from '@/lib/read-error-message';

export function RegisterCandidateForm() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const { refreshSession } = useAuth();
  const { externalAuthProviders, defaultPhoneCountry } = useSignupCatalog();
  const nextPath = normalizeAuthNextPath(searchParams?.get('next'));
  const signInHref = appendAuthNextParam(getAuthFlowLinks('signUp').primary, nextPath);

  const [firstName, setFirstName] = useState('');
  const [lastName, setLastName] = useState('');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [countryCode, setCountryCode] = useState('gb');
  const [countryChosen, setCountryChosen] = useState(false);
  const [localNumber, setLocalNumber] = useState('');
  const [marketingEmail, setMarketingEmail] = useState(false);
  const [marketingWhatsApp, setMarketingWhatsApp] = useState(false);
  const [mobileError, setMobileError] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  useEffect(() => {
    captureAttribution();
  }, []);

  // The admin fallback arrives with the catalogue. A country the candidate picked is never overwritten.
  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- the browser's signals exist only after mount
    if (!countryChosen) setCountryCode(suggestPhoneCountry(defaultPhoneCountry));
  }, [countryChosen, defaultPhoneCountry]);

  const handleSubmit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setError(null);
    setMobileError(null);

    const dialCode = COUNTRY_OPTIONS.find((item) => item.value === countryCode)?.dialCode ?? '';
    const mobileNumber = `${dialCode}${localNumber}`.trim();
    if (!looksLikeInternationalNumber(mobileNumber)) {
      setMobileError('Enter a valid mobile number for the selected country.');
      return;
    }

    setSubmitting(true);
    try {
      const attribution = readAttribution();
      const session = await registerLearner({
        email: email.trim(),
        password,
        firstName: firstName.trim(),
        lastName: lastName.trim(),
        mobileNumber,
        mobileCountryIso: countryCode,
        registrationPurpose: 'candidate',
        agreeToTerms: true,
        agreeToPrivacy: true,
        marketingOptIn: false,
        marketingEmailOptIn: marketingEmail,
        marketingWhatsAppOptIn: marketingWhatsApp,
        utmSource: attribution.utmSource,
        utmMedium: attribution.utmMedium,
        utmCampaign: attribution.utmCampaign,
        utmTerm: attribution.utmTerm,
        utmContent: attribution.utmContent,
        referrerUrl: attribution.referrer,
        landingPath: attribution.landingPath,
      });

      trackMarketing('sign_up', { method: 'email' });
      resetExamDateGateCache();
      await refreshSession();
      // The guard on the destination opens the first-time Welcome and keeps this as where to go afterwards.
      router.replace(resolveAuthenticatedDestination(session.currentUser, nextPath));
    } catch (submitError) {
      setError(readErrorMessage(submitError, 'Unable to create your account right now.'));
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <AuthScreenShell
      brandHref={AUTH_ROUTES.signIn}
      brandLabel="OET"
      eyebrow=""
      title="Create your free account"
      subtitle="Free placement test, sample tests and your study dashboard"
      footer={
        <>
          Already have an account?{' '}
          <Link className={styles.link} href={signInHref}>
            Sign In
          </Link>
        </>
      }
      terms={
        <>
          By creating an account, you agree to the{' '}
          <Link className={styles.link} href={AUTH_ROUTES.terms}>Terms of Use</Link>
          {' '}and acknowledge the{' '}
          <Link className={styles.link} href="/privacy">Privacy Notice</Link>.
        </>
      }
    >
      <form onSubmit={handleSubmit} method="post" className={styles.signInForm}>
        <AuthModeSwitch mode="signUp" />

        <SocialSignInButtons providers={externalAuthProviders} nextHref={nextPath} dividerLabel="or use email" />

        <div className={styles.gridTwo}>
          <div className={styles.field}>
            <label htmlFor="firstName">First Name *</label>
            <input
              id="firstName"
              className={styles.input}
              placeholder="John"
              autoComplete="given-name"
              required
              aria-required="true"
              value={firstName}
              onChange={(event) => setFirstName(event.target.value)}
            />
          </div>
          <div className={styles.field}>
            <label htmlFor="lastName">Last Name</label>
            <input
              id="lastName"
              className={styles.input}
              placeholder="Smith"
              autoComplete="family-name"
              value={lastName}
              onChange={(event) => setLastName(event.target.value)}
            />
          </div>
        </div>

        <div className={styles.field}>
          <label htmlFor="email">Email Address *</label>
          <input
            id="email"
            type="email"
            className={styles.input}
            placeholder="you@example.com"
            autoComplete="email"
            inputMode="email"
            spellCheck={false}
            required
            aria-required="true"
            value={email}
            onChange={(event) => setEmail(event.target.value)}
          />
        </div>

        <MobileNumberField
          countryCode={countryCode}
          onCountryCodeChange={(value) => {
            setCountryChosen(true);
            setCountryCode(value);
          }}
          localNumber={localNumber}
          onLocalNumberChange={setLocalNumber}
          error={mobileError}
        />

        <PasswordField
          id="password"
          label="Password *"
          placeholder="Create a password"
          autoComplete="new-password"
          required
          minLength={8}
          value={password}
          onChange={(event) => setPassword(event.target.value)}
        />

        <MarketingChoices
          email={marketingEmail}
          whatsApp={marketingWhatsApp}
          onEmailChange={setMarketingEmail}
          onWhatsAppChange={setMarketingWhatsApp}
        />

        {error ? <p className={`${styles.notice} ${styles.noticeDanger}`.trim()} role="alert">{error}</p> : null}

        <button className={`${styles.submit} ${styles.signInSubmit}`.trim()} type="submit" disabled={submitting}>
          {submitting ? 'Creating Account…' : 'Create Free Account'}
        </button>
      </form>
    </AuthScreenShell>
  );
}
