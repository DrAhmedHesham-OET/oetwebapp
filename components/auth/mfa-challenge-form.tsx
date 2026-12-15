'use client';

import { useState } from 'react';
import { useRouter } from 'next/navigation';
import Link from 'next/link';
import { ArrowRight, KeyRound, ShieldCheck, Smartphone } from 'lucide-react';
import { useAuth } from '@/contexts/auth-context';
import { resolvePostAuthDestination } from '@/lib/auth-routes';
import { authNextQuery, normalizeAuthNextPath } from '@/lib/auth/next-path';
import { AuthScreenShell } from './auth-screen-shell';
import { OtpCodeInput } from './otp-code-input';
import styles from './auth-screen-shell.module.scss';
import { readErrorMessage } from '@/lib/read-error-message';
import { toAsciiDigits } from '@/lib/normalize-digits';

interface MfaChallengeFormProps {
  nextHref?: string | null;
}

export function MfaChallengeForm({ nextHref }: MfaChallengeFormProps) {
  const router = useRouter();
  // Flatten + cap the destination once so every redirect below stays flat.
  const safeNextHref = normalizeAuthNextPath(nextHref);
  const { pendingMfaChallenge, completeMfaChallenge, completeRecoveryChallenge } = useAuth();
  const [code, setCode] = useState('');
  const [recoveryCode, setRecoveryCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [isSubmittingCode, setIsSubmittingCode] = useState(false);
  const [isSubmittingRecovery, setIsSubmittingRecovery] = useState(false);

  const handleCodeSubmit = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const normalizedCode = toAsciiDigits(code);

    if (normalizedCode.length !== 6) {
      setError('Enter the 6-digit code from your authenticator app.');
      return;
    }

    setIsSubmittingCode(true);
    setError(null);

    try {
      const result = await completeMfaChallenge(normalizedCode);

      if (result.status === 'device_verification_required') {
        router.replace(`/device/verify${authNextQuery(safeNextHref)}`);
        return;
      }

      router.replace(resolvePostAuthDestination(result.session.currentUser, safeNextHref));
    } catch (submitError) {
      setError(readErrorMessage(submitError, 'Unable to verify the MFA challenge.'));
    } finally {
      setIsSubmittingCode(false);
    }
  };

  const handleRecoverySubmit = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setIsSubmittingRecovery(true);
    setError(null);

    try {
      const result = await completeRecoveryChallenge(recoveryCode.trim());

      if (result.status === 'device_verification_required') {
        router.replace(`/device/verify${authNextQuery(safeNextHref)}`);
        return;
      }

      router.replace(resolvePostAuthDestination(result.session.currentUser, safeNextHref));
    } catch (submitError) {
      setError(readErrorMessage(submitError, 'Unable to verify the MFA challenge.'));
    } finally {
      setIsSubmittingRecovery(false);
    }
  };

  return (
    <AuthScreenShell
      eyebrow="Multi-Factor Authentication"
      title="Complete MFA challenge"
      subtitle={pendingMfaChallenge
        ? `Enter the authenticator code for ${pendingMfaChallenge.email}.`
        : 'A pending MFA challenge is required before you can continue.'}
    >
      <div className={styles.wizard}>
        <form className={styles.passwordFlowForm} onSubmit={handleCodeSubmit}>
          <div className={styles.summaryCard}>
            <h4>Authenticator verification</h4>
            <div className={styles.summaryList}>
              <div className={styles.summaryItem}>
                <span className={styles.summaryIcon}>
                  <Smartphone size={16} />
                </span>
                <p>Open your authenticator app and enter the current 6-digit code for this account.</p>
              </div>
              <div className={styles.summaryItem}>
                <span className={styles.summaryIcon}>
                  <ShieldCheck size={16} />
                </span>
                <p>This step must succeed before the platform restores the session and routes you onward.</p>
              </div>
            </div>
          </div>

          <div className={styles.field}>
            <label htmlFor="mfa-code">Authenticator code</label>
            <OtpCodeInput id="Authenticator code" autoFocus value={code} onChange={(next) => {
              setCode(toAsciiDigits(next).slice(0, 6));
              setError(null);
            }} disabled={!pendingMfaChallenge || isSubmittingCode} />
            <p className={styles.fieldHint}>Use the live code from your authenticator app.</p>
          </div>

          {error ? <div role="alert" aria-live="assertive" className={`${styles.notice} ${styles.noticeDanger}`.trim()}>{error}</div> : null}

          <button
            type="submit"
            className={`${styles.submit} ${styles.passwordFlowSubmit}`.trim()}
            disabled={!pendingMfaChallenge || isSubmittingCode}
          >
            <span>{isSubmittingCode ? 'Verifying code...' : 'Verify Code'}</span>
            {!isSubmittingCode ? <ArrowRight size={18} /> : null}
          </button>

          <p className={styles.fieldHint} style={{ textAlign: 'center', marginTop: '0.75rem' }}>
            Lost your authenticator?{' '}
            <Link
              href={`/mfa/recovery${authNextQuery(safeNextHref)}`}
              className={styles.link}
            >
              Use a recovery code
            </Link>
          </p>
        </form>

        <div className={styles.summaryCard}>
          <h4>Use a recovery code instead</h4>
          <form className={styles.passwordFlowForm} onSubmit={handleRecoverySubmit}>
            <div className={styles.field}>
              <label htmlFor="mfa-recovery-code">Recovery code</label>
              <input
                id="mfa-recovery-code"
                className={styles.input}
                value={recoveryCode}
                onChange={(event) => setRecoveryCode(event.target.value)}
                placeholder="Use one of your saved recovery codes"
                autoComplete="one-time-code"
              />
              <p className={styles.fieldHint}>Recovery codes are one-time use and should be stored securely.</p>
            </div>

            <button
              type="submit"
              className={styles.secondaryButton}
              disabled={!pendingMfaChallenge || isSubmittingRecovery || recoveryCode.trim().length === 0}
            >
              <span>{isSubmittingRecovery ? 'Checking recovery code...' : 'Use Recovery Code'}</span>
              {!isSubmittingRecovery ? <KeyRound size={18} /> : null}
            </button>
          </form>
        </div>
      </div>
    </AuthScreenShell>
  );
}
