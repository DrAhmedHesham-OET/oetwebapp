'use client';

import { useEffect, useState } from 'react';

import { onCookieSettingsOpen, readConsent, writeConsent } from '@/lib/consent';
import { getAppRuntimeKind } from '@/lib/runtime-signals';

/**
 * Cookie choices for the browser Web App. The choice is saved in the cookie shared with the public website, so it is asked once for both.
 * Essential cookies (sign-in, security) need no choice; analytics and marketing stay off until accepted. Reject is as easy as accept.
 */
export function CookieConsentBanner() {
  const [open, setOpen] = useState(false);
  const [choices, setChoices] = useState(false);
  const [analytics, setAnalytics] = useState(false);
  const [marketing, setMarketing] = useState(false);

  useEffect(() => {
    if (getAppRuntimeKind() !== 'web') return undefined;
    let timer: number | undefined;
    const existing = readConsent();
    if (existing) {
      setAnalytics(existing.analytics);
      setMarketing(existing.marketing);
    } else {
      timer = window.setTimeout(() => setOpen(true), 400);
    }

    const stopListening = onCookieSettingsOpen(() => {
      const current = readConsent();
      setAnalytics(current?.analytics === true);
      setMarketing(current?.marketing === true);
      setChoices(true);
      setOpen(true);
    });
    return () => {
      if (timer !== undefined) window.clearTimeout(timer);
      stopListening();
    };
  }, []);

  function save(nextAnalytics: boolean, nextMarketing: boolean) {
    writeConsent({ analytics: nextAnalytics, marketing: nextMarketing });
    setAnalytics(nextAnalytics);
    setMarketing(nextMarketing);
    setOpen(false);
    setChoices(false);
  }

  if (!open) return null;

  const button = 'rounded-lg px-4 py-2 text-sm font-semibold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary';
  return (
    <div
      role="dialog"
      aria-label="Cookie choices"
      className="fixed inset-x-0 bottom-0 z-[1000] border-t border-gray-200 bg-white p-4 text-navy shadow-2xl sm:p-5"
    >
      <div className="mx-auto flex max-w-4xl flex-col gap-3">
        <p className="text-sm">
          We use essential cookies to keep you signed in and secure. With your permission we also use analytics cookies (Google Analytics) to see how the
          site is used, and marketing cookies (Meta) to measure our advertising. You can change your choice at any time from the privacy page.
        </p>

        {choices ? (
          <div className="space-y-2 rounded-lg border border-gray-200 p-3 text-sm">
            <p className="font-semibold">Essential</p>
            <p className="text-gray-600">Always on: sign-in, security and your saved preferences.</p>
            <label className="flex items-start gap-2">
              <input type="checkbox" className="mt-1" checked={analytics} onChange={(e) => setAnalytics(e.target.checked)} />
              <span><span className="font-semibold">Analytics</span> - which pages are used, so we can improve the course and the site.</span>
            </label>
            <label className="flex items-start gap-2">
              <input type="checkbox" className="mt-1" checked={marketing} onChange={(e) => setMarketing(e.target.checked)} />
              <span><span className="font-semibold">Marketing</span> - lets Meta measure whether our adverts led to sign-ups and purchases.</span>
            </label>
          </div>
        ) : null}

        <div className="flex flex-wrap gap-2">
          <button type="button" className={`${button} bg-primary text-white hover:opacity-90`} onClick={() => save(true, true)}>
            Accept all
          </button>
          <button type="button" className={`${button} border border-gray-300 hover:bg-gray-50`} onClick={() => save(false, false)}>
            Reject optional
          </button>
          {choices ? (
            <button type="button" className={`${button} border border-gray-300 hover:bg-gray-50`} onClick={() => save(analytics, marketing)}>
              Save choices
            </button>
          ) : (
            <button type="button" className={`${button} underline`} onClick={() => setChoices(true)}>
              Manage choices
            </button>
          )}
        </div>
      </div>
    </div>
  );
}
