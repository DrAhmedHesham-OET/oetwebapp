'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { useTranslations } from 'next-intl';
import { Copy, RefreshCw, Smartphone } from 'lucide-react';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { createWritingPaperHandoff, getWritingPaperAttempt } from '@/lib/writing/paper-api';
import type { WritingPaperAttempt, WritingPaperHandoff } from '@/lib/writing/paper-types';
import { formatPaperClock } from './paper-utils';

export interface PaperQrHandoffProps {
  attemptId: string;
  /** Receives the attempt every time the poll reads it, so pages sent from the phone appear. */
  onAttempt: (attempt: WritingPaperAttempt) => void;
}

const POLL_MS = 3000;

/** The server may return a relative path when no public base URL is configured. */
function resolveHandoffUrl(url: string): string {
  if (url.startsWith('/') && typeof window !== 'undefined') return `${window.location.origin}${url}`;
  return url;
}

/**
 * Inline card on the upload page: a short-lived, attempt-bound QR code that opens the upload
 * screen on the learner's phone. The "Choose Files" button beside it always stays available.
 */
export function PaperQrHandoff({ attemptId, onAttempt }: PaperQrHandoffProps) {
  const t = useTranslations();
  const [handoff, setHandoff] = useState<WritingPaperHandoff | null>(null);
  const [link, setLink] = useState<string | null>(null);
  const [qr, setQr] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);
  const [error, setError] = useState(false);
  const [secondsLeft, setSecondsLeft] = useState(0);
  const [copied, setCopied] = useState(false);
  const onAttemptRef = useRef(onAttempt);
  onAttemptRef.current = onAttempt;

  const create = useCallback(async () => {
    setCreating(true);
    setError(false);
    try {
      const next = await createWritingPaperHandoff(attemptId);
      const resolved = resolveHandoffUrl(next.url);
      setSecondsLeft(Math.max(0, Math.round((Date.parse(next.expiresAt) - Date.now()) / 1000)));
      setHandoff(next);
      setLink(resolved);
      setCopied(false);
      setQr(null);
      try {
        const { toDataURL } = await import('qrcode');
        setQr(await toDataURL(resolved, { margin: 1, width: 200 }));
      } catch {
        // The link below still works when the QR image cannot be drawn.
        setQr(null);
      }
    } catch {
      setError(true);
    } finally {
      setCreating(false);
    }
  }, [attemptId]);

  // Expiry countdown.
  useEffect(() => {
    if (!handoff) return;
    const expires = Date.parse(handoff.expiresAt);
    const tick = () => setSecondsLeft(Math.max(0, Math.round((expires - Date.now()) / 1000)));
    tick();
    const timer = window.setInterval(tick, 1000);
    return () => window.clearInterval(timer);
  }, [handoff]);

  const expired = handoff !== null && secondsLeft <= 0;

  // While a code is live, watch for pages arriving from the phone.
  useEffect(() => {
    if (!handoff || expired) return;
    let cancelled = false;
    const poll = () => {
      getWritingPaperAttempt(attemptId)
        .then((attempt) => {
          if (!cancelled) onAttemptRef.current(attempt);
        })
        .catch(() => {
          /* the next tick tries again */
        });
    };
    const timer = window.setInterval(poll, POLL_MS);
    return () => {
      cancelled = true;
      window.clearInterval(timer);
    };
  }, [attemptId, handoff, expired]);

  const copyLink = async () => {
    if (!link) return;
    try {
      await navigator.clipboard.writeText(link);
      setCopied(true);
    } catch {
      setCopied(false);
    }
  };

  return (
    <Card padding="md" className="space-y-3" data-testid="paper-qr-handoff">
      <h3 className="flex items-center gap-2 text-base font-bold text-navy">
        <Smartphone className="h-4 w-4 text-primary" aria-hidden="true" />
        {t('writing.paperMode.qr.title')}
      </h3>
      <p className="text-sm text-muted">{t('writing.paperMode.qr.body')}</p>

      {handoff && link && !expired ? (
        <div className="space-y-3">
          {qr ? (
            // A data URL: next/image adds nothing here.
            // eslint-disable-next-line @next/next/no-img-element
            <img src={qr} alt={t('writing.paperMode.qr.alt')} width={200} height={200} className="mx-auto h-48 w-48 rounded-xl border border-border bg-white p-2" />
          ) : null}
          <p className="text-center text-xs font-semibold text-muted" role="status">
            {t('writing.paperMode.qr.expiresIn', { time: formatPaperClock(secondsLeft) })}
          </p>
          <div>
            <label htmlFor="paper-handoff-link" className="text-xs font-semibold text-muted">
              {t('writing.paperMode.qr.linkLabel')}
            </label>
            <div className="mt-1 flex gap-2">
              <input
                id="paper-handoff-link"
                readOnly
                value={link}
                dir="ltr"
                onFocus={(event) => event.currentTarget.select()}
                className="min-h-11 min-w-0 flex-1 rounded-control border border-border bg-background px-3 text-xs text-navy focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
              />
              <Button type="button" variant="outline" size="sm" onClick={() => void copyLink()}>
                <Copy className="h-4 w-4" aria-hidden="true" />
                {copied ? t('writing.paperMode.qr.copied') : t('writing.paperMode.qr.copy')}
              </Button>
            </div>
          </div>
        </div>
      ) : null}

      {expired ? <InlineAlert variant="warning" live="polite">{t('writing.paperMode.qr.expired')}</InlineAlert> : null}
      {error ? <InlineAlert variant="error">{t('writing.paperMode.qr.error')}</InlineAlert> : null}

      <Button type="button" variant={handoff && !expired ? 'outline' : 'primary'} size="sm" onClick={() => void create()} loading={creating}>
        <RefreshCw className="h-4 w-4" aria-hidden="true" />
        {handoff ? t('writing.paperMode.qr.refresh') : t('writing.paperMode.qr.show')}
      </Button>
      <p className="text-xs text-muted">{t('writing.paperMode.qr.fallback')}</p>
    </Card>
  );
}
