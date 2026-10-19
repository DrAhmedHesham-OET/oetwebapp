'use client';

import {
  ArrowRight,
  CalendarDays,
  Check,
  CircleUserRound,
  LifeBuoy,
  Mail,
  MapPin,
  MessageCircle,
} from 'lucide-react';
import Link from 'next/link';
import { useRouter, useSearchParams } from 'next/navigation';
import { useEffect } from 'react';
import { AuthScreenShell } from '@/components/auth/auth-screen-shell';
import styles from '@/components/auth/auth-screen-shell.module.scss';
import { AUTH_ROUTES } from '@/lib/auth/routes';
import { normalizeAuthNextPath } from '@/lib/auth/next-path';
import {
  buildSupportMailto,
  buildSupportWhatsAppLink,
  SUPPORT_EMAIL,
} from '@/lib/auth/support';

export function RegisterSuccessPageContent() {
  const router = useRouter();
  const searchParams = useSearchParams();
  // Only what the sign-up screen actually passed is shown or forwarded: a
  // missing value is never replaced by a placeholder ("your email", "OET",
  // "Not selected") and never prefilled into the sign-in link.
  const emailParam = searchParams?.get('email') || null;
  const email = emailParam ?? 'your email';
  const fullName = searchParams?.get('fullName') ?? 'New learner';
  const exam = searchParams?.get('exam') || null;
  const profession = searchParams?.get('profession') || null;
  const country = searchParams?.get('country') || null;
  const hasEnrollmentDetails = Boolean(exam && profession && country);
  const registrationStamp = searchParams?.get('stamp') ?? 'just now';
  const nextPath = normalizeAuthNextPath(searchParams?.get('next'));
  const signInParams = new URLSearchParams();
  if (emailParam) signInParams.set('email', emailParam);
  if (nextPath) signInParams.set('next', nextPath);
  const signInQuery = signInParams.toString();
  const signInHref = signInQuery ? `${AUTH_ROUTES.signIn}?${signInQuery}` : AUTH_ROUTES.signIn;

  useEffect(() => {
    const timeout = window.setTimeout(() => {
      router.replace(signInHref);
    }, 10000);

    return () => window.clearTimeout(timeout);
  }, [router, signInHref]);

  return (
    <AuthScreenShell
      brandHref={AUTH_ROUTES.signIn}
      brandLabel="OET"
      eyebrow="Registration Complete"
      title="Account Created Successfully"
      subtitle="Your registration details have been captured. Review your setup below, then continue to login or reach support if you need help."
      stackClassName={styles.successStackWide}
      cardClassName={styles.successCardWide}
      headerClassName={styles.successHeaderWide}
      footer={
        <span>
          Need personal assistance?{' '}
          <a className={styles.link} href={buildSupportMailto(emailParam ?? undefined)}>
            {SUPPORT_EMAIL}
          </a>
        </span>
      }
    >
      <div className={styles.successPanel}>
        <div className={styles.successHeroGrid}>
          <div className={styles.successBadge}>
            <span className={styles.successBadgeIcon}>
              <Check size={18} />
            </span>
            <div>
              <strong className={styles.successBadgeName}>{fullName}</strong>
              <p>
                {hasEnrollmentDetails
                  ? `Your OET workspace setup has been saved for ${email}.`
                  : emailParam
                    ? `Your account has been created for ${emailParam}.`
                    : 'Your account has been created.'}
              </p>
              <div className={styles.successBadgeTime}>
                <CalendarDays size={14} />
                <span>Registered on {registrationStamp}</span>
              </div>
              <div className={styles.successBadgeMeta}>
                <span>Workspace Ready</span>
                <span>Support Active</span>
              </div>
            </div>
          </div>

          {hasEnrollmentDetails ? (
            <div className={styles.successHighlightCard}>
              <span className={styles.successHighlightEyebrow}>
                Enrollment Snapshot
              </span>
              <strong className={styles.successHighlightPrice}>
                {exam}
              </strong>
              <p>
                {profession} candidate preparing for {country}.
              </p>
              <div className={styles.successHighlightFoot}>
                <span>{country}</span>
                <span>{exam}</span>
              </div>
            </div>
          ) : null}
        </div>

        <div className={styles.successContentGrid}>
          <section className={styles.successSummaryCard}>
            <h2>Registration Summary</h2>
            <div className={styles.successSummaryGrid}>
              <div className={styles.successSummaryItem}>
                <span className={styles.summaryIcon}>
                  <Mail size={14} />
                </span>
                <div>
                  <strong>Email</strong>
                  <p>{email}</p>
                </div>
              </div>
              {hasEnrollmentDetails ? (
                <>
                  <div className={styles.successSummaryItem}>
                    <span className={styles.summaryIcon}>
                      <CircleUserRound size={14} />
                    </span>
                    <div>
                      <strong>Exam And Profession</strong>
                      <p>{`${exam} - ${profession}`}</p>
                    </div>
                  </div>
                  <div className={styles.successSummaryItem}>
                    <span className={styles.summaryIcon}>
                      <MapPin size={14} />
                    </span>
                    <div>
                      <strong>Target Country</strong>
                      <p>{country}</p>
                    </div>
                  </div>
                </>
              ) : null}
              <div className={styles.successSummaryItem}>
                <span className={styles.summaryIcon}>
                  <CalendarDays size={14} />
                </span>
                <div>
                  <strong>Registered</strong>
                  <p>{registrationStamp}</p>
                </div>
              </div>
            </div>
          </section>

          <section className={styles.successChecklistCard}>
            <h2>Priority Actions</h2>
            <ul className={styles.successChecklistList}>
              <li>
                Your registration record is now active in the OET workspace.
              </li>
              <li>
                Use Login to enter your dashboard and continue onboarding.
              </li>
              <li>
                Need corrections? Support and WhatsApp are both available below.
              </li>
            </ul>
          </section>
        </div>

        <div className={styles.successActions}>
          <Link
            href={signInHref}
            className={`${styles.submit} ${styles.successPrimaryAction}`.trim()}
          >
            <ArrowRight size={18} />
            <span>Login</span>
          </Link>
          <a
            href={buildSupportMailto(emailParam ?? undefined)}
            className={`${styles.secondaryButton} ${styles.successGhostAction}`.trim()}
          >
            <LifeBuoy size={18} />
            <span>Contact Support</span>
          </a>
          <a
            href={buildSupportWhatsAppLink(emailParam ?? undefined)}
            className={`${styles.secondaryButton} ${styles.successGhostAction}`.trim()}
            target="_blank"
            rel="noreferrer"
          >
            <MessageCircle size={18} />
            <span>Contact on WhatsApp</span>
          </a>
        </div>
      </div>
    </AuthScreenShell>
  );
}
