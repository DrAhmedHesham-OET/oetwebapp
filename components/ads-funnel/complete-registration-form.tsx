'use client';

import { useEffect, useRef, useState, type FormEvent } from 'react';
import Link from 'next/link';
import { useRouter, useSearchParams } from 'next/navigation';
import { AuthScreenShell } from '@/components/auth/auth-screen-shell';
import styles from '@/components/auth/auth-screen-shell.module.scss';
import { PasswordField } from '@/components/auth/password-field';
import { MarketingChoices, MobileNumberField } from '@/components/auth/register/candidate-contact-fields';
import { useAuth } from '@/contexts/auth-context';
import { resetExamDateGateCache } from '@/hooks/use-exam-date-gate';
import {
  exchangeAdsResumeToken,
  fetchAccountSetup,
  submitAccountSetup,
  type AccountSetupState,
} from '@/lib/api/ads-funnel';
import { adoptAdsSession } from '@/lib/ads-funnel/session';
import { resetAccountSetupPendingCache } from '@/lib/ads-funnel/use-account-setup-pending';
import { isApiError } from '@/lib/api/client';
import { looksLikeInternationalNumber, suggestPhoneCountry } from '@/lib/auth/phone-country';
import { OET_PROFESSIONS } from '@/lib/auth/oet-professions';
import { isPaperEligibleProfession } from '@/lib/billing/exam-format';
import { AUTH_ROUTES } from '@/lib/auth/routes';
import { COUNTRY_OPTIONS } from '@/lib/countries';
import { useSignupCatalog } from '@/lib/hooks/use-signup-catalog';
import { trackAdsEvent } from '@/lib/marketing/tags';
import { readErrorMessage } from '@/lib/read-error-message';

const SELF = '/complete-registration';

const BOOKING_CHOICES = [
  { value: 'booked', label: 'Yes, I have booked my exam' },
  { value: 'not_booked', label: 'Not booked yet' },
  { value: 'not_sure', label: 'Not sure yet' },
] as const;

const FORMAT_CHOICES = [
  { value: 'computer', label: 'Computer-Based' },
  { value: 'paper', label: 'Paper-Based' },
  { value: 'home', label: 'OET@Home' },
] as const;

/** The server's account-setup validation codes (the Welcome codes), as plain sentences. Password errors keep the policy's own text. */
const SETUP_ERRORS: Record<string, string> = {
  first_name_required: 'Enter your first name.',
  terms_required: 'Please accept the Terms & Conditions to continue.',
  privacy_required: 'Please accept the Privacy Policy to continue.',
  mobile_number_invalid: 'Enter a valid mobile number for the selected country.',
  profession_invalid: 'Choose your profession from the list.',
  exam_format_invalid: 'Choose your exam format.',
};

function isOetProfession(id: string | null | undefined): boolean {
  return Boolean(id && OET_PROFESSIONS.some((profession) => profession.id === id));
}

type Stage = 'loading' | 'form' | 'done' | 'not_pending';

/**
 * Complete registration after an ads-page purchase (owner spec v1.2 page 13): the verified name, email, profession and
 * exam format are prefilled; only the remaining existing fields are asked. A `?resume=` link from an email opens the
 * session first and is removed from the address at once.
 */
export function CompleteRegistrationForm() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const { loading, isAuthenticated, refreshSession } = useAuth();
  const { defaultPhoneCountry } = useSignupCatalog();
  const [resumeChecked, setResumeChecked] = useState(false);
  const resumeStartedRef = useRef(false);
  const [stage, setStage] = useState<Stage>('loading');
  const [setup, setSetup] = useState<AccountSetupState | null>(null);
  const [activatedOrders, setActivatedOrders] = useState(0);

  const [firstName, setFirstName] = useState('');
  const [lastName, setLastName] = useState('');
  const [professionId, setProfessionId] = useState('');
  const [countryCode, setCountryCode] = useState('gb');
  const [countryChosen, setCountryChosen] = useState(false);
  const [localNumber, setLocalNumber] = useState('');
  const [password, setPassword] = useState('');
  const [booking, setBooking] = useState('');
  const [examDate, setExamDate] = useState('');
  const [examFormat, setExamFormat] = useState('');
  const [agreeToTerms, setAgreeToTerms] = useState(false);
  const [agreeToPrivacy, setAgreeToPrivacy] = useState(false);
  const [marketingEmail, setMarketingEmail] = useState(false);
  const [marketingWhatsApp, setMarketingWhatsApp] = useState(false);
  const [mobileError, setMobileError] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  // 1. A secure email link: exchange it once, then strip it so it never stays in history or analytics.
  useEffect(() => {
    if (resumeStartedRef.current) return;
    resumeStartedRef.current = true;
    const token = searchParams?.get('resume');
    if (!token) {
      setResumeChecked(true);
      return;
    }
    try {
      const url = new URL(window.location.href);
      url.searchParams.delete('resume');
      window.history.replaceState(window.history.state, '', `${url.pathname}${url.search}`);
    } catch {
      // Keep going: the exchange below is what matters.
    }
    exchangeAdsResumeToken(token)
      .then(async (result) => {
        if (result.status === 'signed_in') {
          adoptAdsSession(result.session);
          await refreshSession().catch(() => null);
        }
      })
      .catch(() => {
        // An expired or used link falls through to normal sign-in.
      })
      .finally(() => setResumeChecked(true));
  }, [refreshSession, searchParams]);

  // 2. No session: the normal sign-in, then back here.
  useEffect(() => {
    if (!resumeChecked || loading) return;
    if (!isAuthenticated) router.replace(`${AUTH_ROUTES.signIn}?next=${encodeURIComponent(SELF)}`);
  }, [isAuthenticated, loading, resumeChecked, router]);

  // 3. Prefill from the server.
  useEffect(() => {
    if (!resumeChecked || loading || !isAuthenticated) return;
    let cancelled = false;
    fetchAccountSetup()
      .then((state) => {
        if (cancelled) return;
        setSetup(state);
        setFirstName(state.firstName);
        setLastName(state.lastName);
        // Only one of the twelve OET professions is prefilled; "Modified Allied Health" from the ads page must pick its own.
        const prefilledProfession = isOetProfession(state.professionId) ? state.professionId! : '';
        setProfessionId(prefilledProfession);
        // Paper-Based is Medicine and Nursing only (product rule 5 Dec 2026): a prefilled Paper choice for any other profession is Computer-Based.
        setExamFormat(state.examFormat === 'paper' && !isPaperEligibleProfession(prefilledProfession) ? 'computer' : state.examFormat ?? '');
        setStage(state.pending ? 'form' : 'not_pending');
      })
      .catch((loadError) => {
        if (cancelled) return;
        setError(readErrorMessage(loadError, 'We could not load your details. Please refresh the page.'));
        setStage('form');
      });
    return () => {
      cancelled = true;
    };
  }, [isAuthenticated, loading, resumeChecked]);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- the browser's signals exist only after mount
    if (!countryChosen) setCountryCode(suggestPhoneCountry(defaultPhoneCountry));
  }, [countryChosen, defaultPhoneCountry]);

  const needsPassword = setup ? !setup.hasPassword : true;
  const professionOptions: { id: string; label: string }[] = [...OET_PROFESSIONS];
  // Paper-Based is listed for Medicine and Nursing only; for every other profession (and until a profession is chosen) it is not shown at all.
  const formatChoices = isPaperEligibleProfession(professionId) ? FORMAT_CHOICES : FORMAT_CHOICES.filter((choice) => choice.value !== 'paper');
  const askSpecificProfession = Boolean(setup?.professionId && !isOetProfession(setup.professionId));

  // Switching to a profession that is not offered Paper-Based clears a Paper choice and selects Computer-Based.
  const chooseProfession = (id: string) => {
    setProfessionId(id);
    if (examFormat === 'paper' && !isPaperEligibleProfession(id)) setExamFormat('computer');
  };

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
    if (needsPassword && password.length < 8) {
      setError('Your password must be at least 8 characters.');
      return;
    }
    if (!agreeToTerms || !agreeToPrivacy) {
      setError('Please accept the Terms of Use and the Privacy Notice to continue.');
      return;
    }

    setSubmitting(true);
    try {
      const result = await submitAccountSetup({
        firstName: firstName.trim(),
        lastName: lastName.trim(),
        mobileNumber,
        mobileCountryIso: countryCode,
        password: needsPassword ? password : null,
        examBookingStatus: booking,
        examDate: booking === 'booked' ? examDate : null,
        examFormat: (examFormat === 'paper' && !isPaperEligibleProfession(professionId) ? 'computer' : examFormat) || null,
        professionId,
        agreeToTerms,
        agreeToPrivacy,
        marketingEmailOptIn: marketingEmail,
        marketingWhatsAppOptIn: marketingWhatsApp,
      });
      const activated = Number(result.activatedOrders) || 0;
      setActivatedOrders(activated);
      trackAdsEvent('registration_completed');
      if (activated > 0) trackAdsEvent('access_activated');
      resetExamDateGateCache();
      resetAccountSetupPendingCache();
      // The session's user loses its setup-pending mark; read it again so the learner area opens.
      await refreshSession().catch(() => null);
      setStage('done');
    } catch (submitError) {
      const mapped = isApiError(submitError) ? SETUP_ERRORS[submitError.code] : undefined;
      if (isApiError(submitError) && submitError.code === 'mobile_number_invalid') setMobileError(mapped ?? null);
      setError(mapped ?? readErrorMessage(submitError, 'We could not finish your registration right now. Please try again.'));
    } finally {
      setSubmitting(false);
    }
  };

  if (stage === 'done') {
    return (
      <AuthScreenShell brandHref="/dashboard" brandLabel="OET" eyebrow="" title="Your account is ready" subtitle={
        activatedOrders > 0 ? 'Your access is now active.' : 'Your access will open as soon as your payment is verified.'
      }>
        <div className={styles.signInForm}>
          <div className={`${styles.notice} ${styles.noticeSuccess}`.trim()} role="status">
            {activatedOrders > 0
              ? 'Your access is now active. Everything in your package is waiting in your dashboard.'
              : 'We will email you the moment your payment is verified and your access opens.'}
          </div>
          <Link className={`${styles.submit} ${styles.signInSubmit}`.trim()} href="/dashboard">
            Go to my dashboard
          </Link>
        </div>
      </AuthScreenShell>
    );
  }

  if (stage === 'not_pending') {
    return (
      <AuthScreenShell brandHref="/dashboard" brandLabel="OET" eyebrow="" title="Your account is already set up" subtitle="Nothing else is needed.">
        <div className={styles.signInForm}>
          <Link className={`${styles.submit} ${styles.signInSubmit}`.trim()} href="/dashboard">
            Continue to my account
          </Link>
        </div>
      </AuthScreenShell>
    );
  }

  if (stage === 'loading' || !isAuthenticated) {
    return (
      <AuthScreenShell brandHref="/go" brandLabel="OET" eyebrow="" title="Complete your registration" subtitle="Loading your details…">
        <div className={styles.signInForm} aria-busy="true" />
      </AuthScreenShell>
    );
  }

  return (
    <AuthScreenShell
      brandHref="/go"
      brandLabel="OET"
      eyebrow=""
      title="Complete your registration"
      subtitle="A few last details to set up your account."
    >
      <form onSubmit={handleSubmit} method="post" className={styles.signInForm} noValidate>
        <div className={styles.gridTwo}>
          <div className={styles.field}>
            <label htmlFor="firstName">First Name *</label>
            <input id="firstName" className={styles.input} autoComplete="given-name" required aria-required="true" value={firstName} onChange={(event) => setFirstName(event.target.value)} />
          </div>
          <div className={styles.field}>
            <label htmlFor="lastName">Last Name</label>
            <input id="lastName" className={styles.input} autoComplete="family-name" value={lastName} onChange={(event) => setLastName(event.target.value)} />
          </div>
        </div>

        <div className={styles.field}>
          <label htmlFor="email">Email Address</label>
          <input id="email" type="email" className={styles.input} value={setup?.email ?? ''} readOnly aria-readonly="true" />
          <p className={styles.fieldHint}>Verified at checkout.</p>
        </div>

        <div className={styles.field}>
          <label htmlFor="professionId">Profession *</label>
          <select id="professionId" className={styles.select} required value={professionId} onChange={(event) => chooseProfession(event.target.value)}>
            <option value="">Select your profession</option>
            {professionOptions.map((profession) => (
              <option key={profession.id} value={profession.id}>{profession.label}</option>
            ))}
          </select>
          {askSpecificProfession ? (
            <p className={styles.fieldHint}>You chose Modified Allied Health Professions. Please pick your exact profession.</p>
          ) : null}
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

        {needsPassword ? (
          <PasswordField
            id="password"
            label="Password *"
            placeholder="Create a password"
            autoComplete="new-password"
            required
            minLength={8}
            hint="At least 8 characters."
            value={password}
            onChange={(event) => setPassword(event.target.value)}
          />
        ) : null}

        <fieldset className={styles.field}>
          <legend>Have you booked your OET exam? *</legend>
          {BOOKING_CHOICES.map((choice) => (
            <label key={choice.value} className={styles.checkbox} htmlFor={`booking-${choice.value}`}>
              <input id={`booking-${choice.value}`} type="radio" name="examBookingStatus" required value={choice.value} checked={booking === choice.value} onChange={() => setBooking(choice.value)} />
              <span>{choice.label}</span>
            </label>
          ))}
        </fieldset>

        {booking === 'booked' ? (
          <div className={styles.field}>
            <label htmlFor="examDate">When is your exam? *</label>
            <input
              id="examDate"
              type="date"
              className={styles.input}
              required
              aria-required="true"
              min={new Date().toISOString().slice(0, 10)}
              value={examDate}
              onChange={(event) => setExamDate(event.target.value)}
            />
          </div>
        ) : null}

        <fieldset className={styles.field}>
          <legend>Exam Format</legend>
          {formatChoices.map((choice) => (
            <label key={choice.value} className={styles.checkbox} htmlFor={`format-${choice.value}`}>
              <input id={`format-${choice.value}`} type="radio" name="examFormat" value={choice.value} checked={examFormat === choice.value} onChange={() => setExamFormat(choice.value)} />
              <span>{choice.label}</span>
            </label>
          ))}
        </fieldset>

        <fieldset className={styles.field}>
          <legend className={styles.fieldHint}>Agreements *</legend>
          <label className={styles.checkbox} htmlFor="agreeToTerms">
            <input id="agreeToTerms" type="checkbox" checked={agreeToTerms} onChange={(event) => setAgreeToTerms(event.target.checked)} required />
            <span>
              I agree to the{' '}
              <a className={styles.link} href="https://oetwithdrhesham.co.uk/terms/" target="_blank" rel="noopener noreferrer">Terms &amp; Conditions</a>
            </span>
          </label>
          <label className={styles.checkbox} htmlFor="agreeToPrivacy">
            <input id="agreeToPrivacy" type="checkbox" checked={agreeToPrivacy} onChange={(event) => setAgreeToPrivacy(event.target.checked)} required />
            <span>
              I have read the{' '}
              <a className={styles.link} href="https://oetwithdrhesham.co.uk/privacy/" target="_blank" rel="noopener noreferrer">Privacy Policy</a>
            </span>
          </label>
        </fieldset>

        <MarketingChoices email={marketingEmail} whatsApp={marketingWhatsApp} onEmailChange={setMarketingEmail} onWhatsAppChange={setMarketingWhatsApp} />

        {error ? <p className={`${styles.notice} ${styles.noticeDanger}`.trim()} role="alert">{error}</p> : null}

        <button className={`${styles.submit} ${styles.signInSubmit}`.trim()} type="submit" disabled={submitting || !booking || !professionId || (booking === 'booked' && !examDate)}>
          {submitting ? 'Saving…' : 'Complete my registration'}
        </button>
      </form>
    </AuthScreenShell>
  );
}
