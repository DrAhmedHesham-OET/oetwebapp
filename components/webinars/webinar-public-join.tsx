'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import Link from 'next/link';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { isApiError } from '@/lib/api/client';
import { joinWebinarFromPublicLink } from '@/lib/api/webinars';
import { PublicWebinarShell } from './webinar-ui';

const KEY_PREFIX = 'oet-webinar-guest:';

function readKey(slug: string): string | null {
  try {
    return window.localStorage.getItem(KEY_PREFIX + slug);
  } catch {
    return null;
  }
}

function saveKey(slug: string, key: string) {
  try {
    window.localStorage.setItem(KEY_PREFIX + slug, key);
  } catch {
    // Private browsing: the visitor simply gets a fresh guest link next time.
  }
}

/**
 * The public join link (/webinars/{slug}/join). It is a page that POSTs, never a server redirect, so the link previews that
 * WhatsApp, Facebook and Telegram fetch never register a guest in Zoom. One click, no form: the visitor is sent into Zoom.
 */
export function WebinarPublicJoin({ slug }: { slug: string }) {
  const [state, setState] = useState<{ kind: 'working' } | { kind: 'error'; message: string; tryAgain: boolean } | { kind: 'ready'; url: string }>({ kind: 'working' });
  const started = useRef(false);

  const go = useCallback(async () => {
    setState({ kind: 'working' });
    try {
      // The key is saved BEFORE the call, so two near-simultaneous calls (a remount, a double click) reach the server with the
      // same key and get the same Zoom link instead of creating two guests.
      let key = readKey(slug);
      if (!key) {
        key = crypto.randomUUID().replace(/-/g, '');
        saveKey(slug, key);
      }
      const result = await joinWebinarFromPublicLink(slug, key);
      if (result.guestKey) saveKey(slug, result.guestKey);
      setState({ kind: 'ready', url: result.url });
      window.location.assign(result.url);
    } catch (error) {
      const message = isApiError(error) ? error.userMessage || error.message : 'We could not open the meeting just now.';
      const code = isApiError(error) ? error.code : undefined;
      setState({ kind: 'error', message, tryAgain: code !== 'public_join_ended' && code !== 'public_join_too_early' && code !== 'public_join_off' });
    }
  }, [slug]);

  useEffect(() => {
    if (started.current) return;
    started.current = true;
    void go();
  }, [go]);

  return (
    <PublicWebinarShell>
      <div className="mx-auto max-w-xl space-y-4 py-10 text-center">
        <h1 className="text-2xl font-bold">Joining the webinar</h1>
        {state.kind === 'working' ? <p className="text-muted" role="status">Opening Zoom for you. This takes a few seconds&hellip;</p> : null}
        {state.kind === 'ready' ? (
          <div className="space-y-3">
            <p className="text-muted" role="status">If Zoom did not open, press the button.</p>
            <Button onClick={() => window.location.assign(state.url)}>Open Zoom</Button>
          </div>
        ) : null}
        {state.kind === 'error' ? (
          <div className="space-y-3 text-start">
            <InlineAlert variant="warning">{state.message}</InlineAlert>
            <div className="flex flex-wrap justify-center gap-3">
              {state.tryAgain ? <Button onClick={() => void go()}>Try again</Button> : null}
              <Link href={`/webinars/${encodeURIComponent(slug)}`} className="inline-flex items-center rounded-lg border border-border px-4 py-2 text-sm font-semibold">
                Webinar page
              </Link>
            </div>
          </div>
        ) : null}
      </div>
    </PublicWebinarShell>
  );
}
