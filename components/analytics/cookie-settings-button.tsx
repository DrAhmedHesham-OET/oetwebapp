'use client';

import { openCookieSettings } from '@/lib/consent';

/** Reopens the cookie choices so a visitor can change or withdraw analytics and marketing consent at any time. */
export function CookieSettingsButton() {
  return (
    <button
      type="button"
      onClick={openCookieSettings}
      className="rounded-lg border border-gray-300 px-4 py-2 text-sm font-semibold hover:bg-gray-50 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
    >
      Cookie settings
    </button>
  );
}
