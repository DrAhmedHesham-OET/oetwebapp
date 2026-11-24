'use client';

import Image from 'next/image';
import Link from 'next/link';
import type { MouseEventHandler, ReactNode } from 'react';
import { AppDownloadPromo } from '@/components/marketing/app-download-promo';
import styles from './auth-screen-shell.module.scss';

interface SocialAction {
  href: string;
  /** Lets a native app take over the click (system browser + PKCE) instead of following the link. */
  onClick?: MouseEventHandler<HTMLAnchorElement>;
  icon: ReactNode;
  label: string;
}

interface AuthScreenShellProps {
  title: string;
  subtitle?: string;
  children: ReactNode;
  hero?: ReactNode;
  eyebrow?: string;
  footer?: ReactNode;
  terms?: ReactNode;
  socials?: SocialAction[];
  brandHref?: string;
  brandLabel?: string;
  stackClassName?: string;
  cardClassName?: string;
  headerClassName?: string;
}

function isActionHref(href: string) {
  return href.startsWith('/api/') || href.includes('/api/');
}

export function AuthScreenShell({
  title,
  subtitle,
  children,
  hero,
  eyebrow = 'OET Access',
  footer,
  terms,
  socials,
  brandHref = '/sign-in',
  brandLabel = 'OET',
  stackClassName,
  cardClassName,
  headerClassName,
}: AuthScreenShellProps) {
  return (
    <div className={styles.page}>
      <div className={`${styles.shape} ${styles.triangleTop}`} />
      <div className={`${styles.shape} ${styles.triangleLeft}`} />
      <div className={`${styles.shape} ${styles.triangleBottom}`} />
      <div className={`${styles.shape} ${styles.dot}`} />
      <div className={`${styles.shape} ${styles.blobLeft}`} />
      <div className={`${styles.shape} ${styles.blobRight}`} />
      {/* Edge-to-edge native apps draw the page under the status bar and the 3-button/gesture bar, so scrolled
          text collided with the clock and the nav icons. These cover only the inset bands (0px on the web). */}
      <div className={`${styles.barScrim} ${styles.barScrimTop}`} aria-hidden="true" />
      <div className={`${styles.barScrim} ${styles.barScrimBottom}`} aria-hidden="true" />

      <main className={styles.content}>
        <div className={`${styles.stack} ${stackClassName ?? ''}`.trim()}>
          <Link className={styles.brand} href={brandHref} aria-label={brandLabel}>
            <Image
              src="/brand/oet-with-dr-hesham-logo.png"
              alt="OET with Dr Ahmed Hesham"
              width={1200}
              height={600}
              unoptimized
              priority
              className={styles.brandLogo}
            />
          </Link>

          <div className={`${styles.card} ${cardClassName ?? ''}`.trim()}>
            <div className={`${styles.header} ${headerClassName ?? ''}`.trim()}>
              {eyebrow ? <span className={styles.eyebrow}>{eyebrow}</span> : null}
              <h1 className={styles.title}>{title}</h1>
              {subtitle ? <p className={styles.subtitle}>{subtitle}</p> : null}
            </div>

            {hero ? <div className={styles.hero}>{hero}</div> : null}

            <div className={styles.form}>{children}</div>

            {socials?.length ? (
              <>
                <div className={styles.divider}>OR</div>
                <div className={styles.socials}>
                  {socials.map((social) => (
                    isActionHref(social.href) ? (
                      <a
                        key={social.label}
                        href={social.href}
                        onClick={social.onClick}
                        aria-label={social.label}
                        className={styles.social}
                      >
                        {social.icon}
                      </a>
                    ) : (
                      <Link
                        key={social.label}
                        href={social.href}
                        prefetch={false}
                        aria-label={social.label}
                        className={styles.social}
                      >
                        {social.icon}
                      </Link>
                    )
                  ))}
                </div>
              </>
            ) : null}

            {footer ? <div className={styles.footer}>{footer}</div> : null}
            {terms ? <div className={styles.terms}>{terms}</div> : null}
          </div>

          <div className={`mt-6 w-full ${styles.appPromo}`}>
            <AppDownloadPromo variant="banner" />
          </div>
        </div>
      </main>
    </div>
  );
}
