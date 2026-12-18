'use client';

import { useEffect, useRef, useState } from 'react';
import { usePathname } from 'next/navigation';

import { useAuth } from '@/contexts/auth-context';
import { captureAttribution } from '@/lib/attribution';
import { onConsentChange, readConsent, readCookie } from '@/lib/consent';
import { getAppRuntimeKind } from '@/lib/runtime-signals';
import { rememberFirstTouch, rememberSessionTouch } from '@/lib/marketing/order-attribution';
import { cleanLocation, configureTags, gaClientId, gaSessionId, loadGa4, loadPixel, loadTikTok, marketingApi, setGaUserId, syncGoogleAdsConsent, tagsLoaded } from '@/lib/marketing/tags';

/** A route whose address carries personal data (an email or token in the query) is never reported as a page view. */
const SENSITIVE_QUERY = /(^|[?&])(email|token|code|name|fullname|phone|mobile|password)=/i;

/** Staff areas are never reported: they would mix admin and tutor activity into the candidate funnel and carry user ids in their addresses. */
const STAFF_AREA = /^\/(admin|expert|tutor)(\/|$)/;

/**
 * Loads Google Analytics and the Meta Pixel in the browser Web App once the visitor has agreed, sends one page view per route per destination,
 * and tells the server the consent and click identifiers of the signed-in candidate so verified purchases can be reported, and only for those
 * who agreed. Renders nothing. Native apps are out of scope (separate measurement workstream).
 */
export function MarketingTags() {
  const pathname = usePathname();
  const { user } = useAuth();
  const [tick, setTick] = useState(0);
  const lastGa = useRef<string | null>(null);
  const lastPixel = useRef<string | null>(null);
  const lastTikTok = useRef<string | null>(null);
  const lastContext = useRef('');

  useEffect(() => {
    if (getAppRuntimeKind() !== 'web') return undefined;
    let cancelled = false;
    marketingApi
      .get<{ ga4MeasurementId?: string; metaPixelId?: string; tiktokPixelId?: string | null; googleAdsId?: string | null }>('/v1/public/marketing-config')
      .then((config) => {
        if (cancelled) return;
        configureTags(config);
        setTick((n) => n + 1);
      })
      .catch(() => {
        // No configuration means no tags: the site works the same without them.
      });
    const stopListening = onConsentChange(() => setTick((n) => n + 1));
    return () => {
      cancelled = true;
      stopListening();
    };
  }, []);

  useEffect(() => {
    if (getAppRuntimeKind() !== 'web') return;
    const consent = readConsent();
    if (consent?.analytics) loadGa4();
    if (consent?.marketing) loadPixel();
    if (consent?.marketing) loadTikTok();
    const loaded = tagsLoaded();
    // Campaign tags (UTM) are kept for this session only once analytics is allowed, so a sign-up later is credited to the campaign.
    if (consent?.analytics) captureAttribution();
    // The visitor's first campaign touch is remembered once (consent-gated, shared across the OET sites) so the order can carry both its original
    // acquisition and its checkout attribution.
    rememberFirstTouch();
    // The CURRENT campaign touch too (consent-gated, 30 days), so an order started inside the app, or on the ads page, carries the campaign that brought the buyer.
    rememberSessionTouch();
    // Google Consent Mode for advertising follows the marketing choice, so ad clicks are recognised only with consent.
    syncGoogleAdsConsent(consent?.marketing === true);

    // Withdrawn consent stops sending at once; the cookies themselves clear when the visitor clears them.
    if (loaded.ga4 && !consent?.analytics) window.gtag?.('consent', 'update', { analytics_storage: 'denied' });
    if (loaded.pixel && !consent?.marketing) window.fbq?.('consent', 'revoke');
    if (loaded.tiktok && !consent?.marketing) window.ttq?.revokeConsent?.();
    if (STAFF_AREA.test(window.location.pathname) || SENSITIVE_QUERY.test(window.location.search)) return;

    if (consent?.analytics && loaded.ga4 && lastGa.current !== pathname) {
      lastGa.current = pathname;
      const { location, path } = cleanLocation();
      window.gtag?.('event', 'page_view', { page_location: location, page_path: path, page_title: document.title });
    }
    if (consent?.marketing && loaded.pixel && lastPixel.current !== pathname) {
      lastPixel.current = pathname;
      window.fbq?.('track', 'PageView');
    }
    if (consent?.marketing && loaded.tiktok && lastTikTok.current !== pathname) {
      lastTikTok.current = pathname;
      window.ttq?.page?.();
    }
  }, [pathname, tick]);

  useEffect(() => {
    if (getAppRuntimeKind() !== 'web') return undefined;
    // Only candidates have a consent snapshot and orders; staff accounts are never reported.
    if (!user || user.role !== 'learner') {
      setGaUserId(null);
      return undefined;
    }

    if (readConsent()?.analytics) setGaUserId(user.userId);
    // A short wait lets the Google and Meta cookies be written before they are read.
    const timer = window.setTimeout(() => {
      // A visitor who was never asked has no recorded choice: post nothing about consent, so a grant given elsewhere is never
      // overwritten with a refusal. The server then only keeps the learner's snapshot from expiring.
      const consent = readConsent();
      const decidedAt = consent && consent.ts > 0 ? new Date(consent.ts) : null;
      const body = consent
        ? {
            analytics: consent.analytics,
            marketing: consent.marketing,
            ...(decidedAt && !Number.isNaN(decidedAt.getTime()) ? { consentTs: decidedAt.toISOString() } : {}),
            fbp: readCookie('_fbp'),
            fbc: readCookie('_fbc'),
            gaClientId: gaClientId(),
            gaSessionId: gaSessionId(),
          }
        : {};
      const key = JSON.stringify(body);
      if (key === lastContext.current) return;
      lastContext.current = key;
      marketingApi.post('/v1/marketing/context', body).catch(() => {
        lastContext.current = '';
      });
    }, 3000);
    return () => window.clearTimeout(timer);
  }, [user, pathname, tick]);

  return null;
}
