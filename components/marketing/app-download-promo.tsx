'use client';

import { useEffect, useState } from 'react';
import { Modal } from '@/components/ui/modal';
import {
  AppDownloadGrid,
  PLATFORM_ORDER,
  PlatformGlyph,
  type AppDownloadLinks,
} from '@/components/marketing/store-badges';
import {
  ANDROID_INSTALL_URL,
  IOS_DOWNLOAD_URL,
  macDownloadHref,
  WINDOWS_DOWNLOAD_URL,
} from '@/lib/app-downloads';

interface AppDownloadPromoProps {
  variant?: 'banner' | 'card' | 'modal';
  onClose?: () => void;
}

// One click must start the installer download — never a technical
// choose-your-format / choose-your-architecture page (12 Sep 2026 brief).
// Windows and Mac point straight at the platform download resolver; Android
// resolves to the Google Play listing. iOS resolves to the
// public App Store listing (IOS_DOWNLOAD_URL, see IOS_DOWNLOAD_COPY for the
// wording). Built per render so the
// mac kill-switch (17 Sep 2026 handover) is honored on every render.
function appDownloadLinks(): AppDownloadLinks {
  return {
    windows: WINDOWS_DOWNLOAD_URL,
    mac: macDownloadHref(),
    android: ANDROID_INSTALL_URL,
    ios: IOS_DOWNLOAD_URL,
  };
}

function PlatformIconCluster({ className = '' }: { className?: string }) {
  return (
    <span className={`flex items-center justify-center gap-1.5 ${className}`.trim()} aria-hidden="true">
      {PLATFORM_ORDER.map((platform) => (
        <PlatformGlyph key={platform} platform={platform} className="h-4 w-4" />
      ))}
    </span>
  );
}

export function AppDownloadPromo({ variant = 'card', onClose }: AppDownloadPromoProps) {
  if (variant === 'banner') {
    return (
      <section
        aria-labelledby="app-download-strip-title"
        className="rounded-2xl border border-primary/20 bg-surface px-4 py-5 shadow-sm sm:px-6"
      >
        <div className="mx-auto flex max-w-6xl flex-col gap-4">
          <div className="min-w-0 text-center">
            <div className="flex items-center justify-center gap-2">
              <span className="flex h-8 shrink-0 items-center justify-center rounded-lg bg-primary/10 px-2 text-primary">
                <PlatformIconCluster />
              </span>
              <h2 id="app-download-strip-title" className="text-base font-bold text-navy sm:text-lg">
                Study anywhere with the official Candidates App
              </h2>
            </div>
            <p className="mt-1.5 text-xs leading-relaxed text-muted sm:text-sm">
              Keep your candidate account in sync across desktop and mobile, with secure video access and offline study.
            </p>
          </div>
          <AppDownloadGrid links={appDownloadLinks()} disabledNotes={{ mac: 'Use Web App' }} placement="promo_banner" compact />
        </div>
      </section>
    );
  }

  if (variant === 'modal') {
    return <PostLoginAppModalContent open onClose={onClose} />;
  }

  return (
    <div className="rounded-3xl border border-border/80 bg-card p-6 shadow-sm transition hover:shadow-md">
      <div className="flex items-center gap-3">
        <div className="flex h-12 items-center justify-center rounded-2xl bg-primary/10 px-2 text-primary">
          <PlatformIconCluster />
        </div>
        <div>
          <h3 className="font-bold text-foreground">Official Candidates App</h3>
          <p className="text-xs text-muted-foreground">Available for Windows, macOS, Android &amp; iOS</p>
        </div>
      </div>

      <p className="mt-3 text-sm leading-relaxed text-muted-foreground">
        Course videos and interactive practice tools are available through our official Candidates App.
      </p>

      <AppDownloadGrid links={appDownloadLinks()} disabledNotes={{ mac: 'Use Web App' }} placement="promo_card" className="mt-4" />
    </div>
  );
}

function PostLoginAppModalContent({ open, onClose }: { open: boolean; onClose?: () => void }) {
  return (
    <Modal open={open} onClose={() => onClose?.()} title="Get the Candidates App">
      <div className="flex flex-col items-center text-center">
        <div className="mb-4 flex h-14 items-center justify-center rounded-2xl bg-primary/10 px-3 text-primary">
          <PlatformIconCluster className="gap-2" />
        </div>

        <p className="max-w-prose text-sm leading-6 text-muted">
          Course videos and interactive practice tools are available through our official Candidates App. Download the app on your preferred platform for secure video playback, live sync, and offline study.
        </p>

        <AppDownloadGrid links={appDownloadLinks()} disabledNotes={{ mac: 'Use Web App' }} placement="post_login_modal" className="mt-6 grid-cols-1 min-[400px]:grid-cols-2" />

        <button
          type="button"
          onClick={() => onClose?.()}
          className="mt-5 text-xs text-muted underline underline-offset-4 transition hover:text-navy focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
        >
          Continue on Web (Browsing &amp; Practice)
        </button>
      </div>
    </Modal>
  );
}

export function PostLoginAppModal() {
  const [isOpen, setIsOpen] = useState(false);

  useEffect(() => {
    const hasSeenPromo = sessionStorage.getItem('oet_app_promo_dismissed');
    if (!hasSeenPromo) setIsOpen(true);
  }, []);

  const handleClose = () => {
    sessionStorage.setItem('oet_app_promo_dismissed', 'true');
    setIsOpen(false);
  };

  return <PostLoginAppModalContent open={isOpen} onClose={handleClose} />;
}
