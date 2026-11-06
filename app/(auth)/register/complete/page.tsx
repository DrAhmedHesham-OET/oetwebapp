'use client';

import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { useEffect, useState, type FormEvent } from 'react';
import { AuthScreenShell } from '@/components/auth/auth-screen-shell';
import styles from '@/components/auth/auth-screen-shell.module.scss';
import { MarketingChoices, MobileNumberField } from '@/components/auth/register/candidate-contact-fields';
import { useAuth } from '@/contexts/auth-context';
import { resetExamDateGateCache } from '@/hooks/use-exam-date-gate';
import { captureAttribution, readAttribution } from '@/lib/attribution';
import { registerLearner } from '@/lib/auth-client';
import { resolveAuthenticatedDestination } from '@/lib/auth-routes';
import { clearExternalRegistration, readExternalRegistration } from '@/lib/auth/external-registration';
import { looksLikeInternationalNumber, suggestPhoneCountry } from '@/lib/auth/phone-country';
import { AUTH_ROUTES } from '@/lib/auth/routes';
import { COUNTRY_OPTIONS } from '@/lib/countries';
import { useSignupCatalog } from '@/lib/hooks/use-signup-catalog';
import { trackMarketing } from '@/lib/marketing/tags';
import { readErrorMessage } from '@/lib/read-error-message';
import type { ExternalRegistrationPrompt } from '@/lib/types/auth';

const APPLE_RELAY_DOMAIN = '@privaterelay.appleid.com';

/**
 * One Last Step: the first Google or Apple visit. No account exists until the mobile number is accepted here, so there is
 * nothing to skip to. No password is asked for.
 */
export default function RegisterCompletePage() {
  const router = useRouter();
  const { refreshSession } = useAuth();
  const { defaultPhoneCountry } = useSignupCatalog();
  const [prompt, setPrompt] = useState<ExternalRegistrationPrompt | null>(null);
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
    const stored = readExternalRegistration();
    if (!stored) {
      router.replace(AUTH_ROUTES.signUp);
      return;
    }
    // eslint-disable-next-line react-hooks/set-state-in-effect -- this tab's storage exists only after mount
    setPrompt(stored);
  }, [router]);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- the browser's signals exist only after mount
    if (!countryChosen) setCountryCode(suggestPhoneCountry(defaultPhoneCountry));
  }, [countryChosen, defaultPhoneCountry]);

  const handleSubmit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!prompt) return;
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
      // Apple can hide the name after the first visit, and a relay address is no name to greet someone by.
      const firstName = prompt.firstName?.trim() || (isAppleRelay ? 'Candidate' : prompt.email.split('@')[0]);
      const session = await registerLearner({
        email: prompt.email,
        password: null,
        firstName,
        lastName: prompt.lastName?.trim() ?? '',
        mobileNumber,
        mobileCountryIso: countryCode,
        registrationPurpose: 'candidate',
        externalRegistrationToken: prompt.registrationToken,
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

      clearExternalRegistration();
      trackMarketing('sign_up', { method: prompt.provider });
      resetExamDateGateCache();
      await refreshSession();
      router.replace(resolveAuthenticatedDestination(session.currentUser, prompt.nextPath));
    } catch (submitError) {
      setError(readErrorMessage(submitError, 'Unable to finish creating your account right now.'));
    } finally {
      setSubmitting(false);
    }
  };

  const providerName = prompt?.provider === 'apple' ? 'Apple' : 'Google';
  const name = `${prompt?.firstName ?? ''} ${prompt?.lastName ?? ''}`.trim();
  const isAppleRelay = prompt?.email.toLowerCase().endsWith(APPLE_RELAY_DOMAIN) ?? false;

  return (
    <AuthScreenShell
      brandHref={AUTH_ROUTES.signIn}
      brandLabel="OET"
      eyebrow="Account authenticated"
      title="One Last Step"
      subtitle="Complete your contact details to get started."
      terms={
        <>
          I agree to the{' '}
          <Link className={styles.link} href={AUTH_ROUTES.terms}>Terms of Use</Link>
          {' '}and acknowledge the{' '}
          <Link className={styles.link} href="/privacy">Privacy Notice</Link>.
        </>
      }
    >
      {prompt ? (
        <form onSubmit={handleSubmit} method="post" className={styles.signInForm}>
          <div className={`${styles.notice} ${styles.noticeSuccess}`.trim()}>
            {name ? <strong>{name}</strong> : null}
            <div>{prompt.email}</div>
            <div>
              {isAppleRelay ? 'Apple private relay address, supplied by Apple' : `Supplied by ${providerName}`}
            </div>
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
            hint="For contact details related to services and support."
          />

          <MarketingChoices
            email={marketingEmail}
            whatsApp={marketingWhatsApp}
            onEmailChange={setMarketingEmail}
            onWhatsAppChange={setMarketingWhatsApp}
          />

          {error ? <p className={`${styles.notice} ${styles.noticeDanger}`.trim()} role="alert">{error}</p> : null}

          <button className={`${styles.submit} ${styles.signInSubmit}`.trim()} type="submit" disabled={submitting}>
            {submitting ? 'Saving…' : 'Continue to Welcome'}
          </button>
        </form>
      ) : null}
    </AuthScreenShell>
  );
}
