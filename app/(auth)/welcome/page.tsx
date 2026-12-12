'use client';

import { useRouter, useSearchParams } from 'next/navigation';
import { Suspense, useEffect, useState, type FormEvent } from 'react';
import { AuthScreenShell } from '@/components/auth/auth-screen-shell';
import styles from '@/components/auth/auth-screen-shell.module.scss';
import { useAuth } from '@/contexts/auth-context';
import { resetExamDateGateCache } from '@/hooks/use-exam-date-gate';
import { apiRequest } from '@/lib/api/client';
import { useProfessionSync } from '@/hooks/use-profession-sync';
import { normalizeAuthNextPath } from '@/lib/auth/next-path';
import { AUTH_ROUTES } from '@/lib/auth/routes';
import { OET_PROFESSIONS } from '@/lib/auth/oet-professions';
import { isPaperEligibleProfession } from '@/lib/billing/exam-format';
import { readErrorMessage } from '@/lib/read-error-message';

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

function WelcomeForm() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const { loading, isAuthenticated } = useAuth();
  const syncProfession = useProfessionSync();
  const nextPath = normalizeAuthNextPath(searchParams?.get('next')) ?? '/';

  const [professionId, setProfessionId] = useState('');
  const [booking, setBooking] = useState('');
  const [examDate, setExamDate] = useState('');
  const [examFormat, setExamFormat] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  // Paper-Based is Medicine and Nursing only (product rule 5 Dec 2026): for any other profession it is not listed, never shown disabled.
  const formatChoices = isPaperEligibleProfession(professionId)
    ? FORMAT_CHOICES
    : FORMAT_CHOICES.filter((choice) => choice.value !== 'paper');
  const chooseProfession = (id: string) => {
    setProfessionId(id);
    // Switching to a profession that is not offered Paper-Based clears a Paper choice made for the previous one.
    if (!isPaperEligibleProfession(id)) setExamFormat((current) => (current === 'paper' ? '' : current));
  };

  useEffect(() => {
    if (!loading && !isAuthenticated) router.replace(AUTH_ROUTES.signIn);
  }, [isAuthenticated, loading, router]);

  const finish = () => {
    // The guard must read the answer the server now holds, or it would bring the candidate straight back here.
    resetExamDateGateCache();
    router.replace(nextPath);
  };

  const handleSubmit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setError(null);
    setSaving(true);
    try {
      await apiRequest('/v1/me/welcome', {
        method: 'POST',
        body: JSON.stringify({
          professionId,
          examBookingStatus: booking,
          examDate: booking === 'booked' ? examDate : null,
          examFormat: booking === 'booked' && examFormat ? examFormat : null,
        }),
      });
      await syncProfession();
      finish();
    } catch (saveError) {
      setError(readErrorMessage(saveError, 'We could not save your answers. Please try again.'));
    } finally {
      setSaving(false);
    }
  };

  const dismiss = async () => {
    setError(null);
    setSaving(true);
    try {
      await apiRequest('/v1/me/welcome/dismiss', { method: 'POST' });
      finish();
    } catch (saveError) {
      setError(readErrorMessage(saveError, 'We could not skip this right now. Please try again.'));
    } finally {
      setSaving(false);
    }
  };

  if (loading || !isAuthenticated) return null;

  return (
    <AuthScreenShell
      brandHref="/"
      brandLabel="OET"
      eyebrow=""
      title="Welcome to OET with Dr Hesham!"
      subtitle="Let's personalise your OET experience."
    >
      <form onSubmit={handleSubmit} method="post" className={styles.signInForm}>
        <div className={styles.field}>
          <label htmlFor="professionId">What&apos;s your profession?</label>
          <select
            id="professionId"
            className={styles.select}
            required
            value={professionId}
            onChange={(event) => chooseProfession(event.target.value)}
          >
            <option value="">Select your profession</option>
            {OET_PROFESSIONS.map((profession) => (
              <option key={profession.id} value={profession.id}>{profession.label}</option>
            ))}
          </select>
        </div>

        <fieldset className={styles.field}>
          <legend>Have you booked your OET exam?</legend>
          {BOOKING_CHOICES.map((choice) => (
            <label key={choice.value} className={styles.checkbox} htmlFor={`booking-${choice.value}`}>
              <input
                id={`booking-${choice.value}`}
                type="radio"
                name="examBookingStatus"
                required
                value={choice.value}
                checked={booking === choice.value}
                onChange={() => setBooking(choice.value)}
              />
              <span>{choice.label}</span>
            </label>
          ))}
        </fieldset>

        {booking === 'booked' ? (
          <>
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
            <fieldset className={styles.field}>
              <legend>Exam Format</legend>
              {formatChoices.map((choice) => (
                <label key={choice.value} className={styles.checkbox} htmlFor={`format-${choice.value}`}>
                  <input
                    id={`format-${choice.value}`}
                    type="radio"
                    name="examFormat"
                    value={choice.value}
                    checked={examFormat === choice.value}
                    onChange={() => setExamFormat(choice.value)}
                  />
                  <span>{choice.label}</span>
                </label>
              ))}
            </fieldset>
          </>
        ) : booking ? (
          <p className={styles.fieldHint}>
            No exam date needed. You can book your OET exam later and update the exact date and format in your profile.
          </p>
        ) : null}

        {error ? <p className={`${styles.notice} ${styles.noticeDanger}`.trim()} role="alert">{error}</p> : null}

        <button className={`${styles.submit} ${styles.signInSubmit}`.trim()} type="submit" disabled={saving}>
          {saving ? 'Saving…' : 'Save & Continue to Dashboard'}
        </button>
        <button type="button" className={styles.secondaryButton} onClick={dismiss} disabled={saving}>
          Skip welcome for now
        </button>
      </form>
    </AuthScreenShell>
  );
}

export default function WelcomePage() {
  return (
    <Suspense fallback={null}>
      <WelcomeForm />
    </Suspense>
  );
}
