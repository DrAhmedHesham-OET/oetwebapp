'use client';

import { useEffect, useRef, useState } from 'react';
import { Check, Copy } from 'lucide-react';

import { SendProofOnWhatsAppButton } from '@/components/billing/send-proof-whatsapp-button';
import { cn } from '@/lib/utils';

/**
 * "Send on WhatsApp" + "Copy message" for a SUBMITTED proof. Both use the server-built message
 * (`shareMessage` / `whatsAppUrl` on the proof row), so the item list, total, method, proof id and order id
 * are identical in every channel. Renders nothing when the row carries no message.
 */
export function ProofShareActions({
  shareMessage,
  whatsAppUrl,
  className,
}: {
  shareMessage?: string | null;
  whatsAppUrl?: string | null;
  className?: string;
}) {
  const message = shareMessage?.trim() ?? '';
  const [copied, setCopied] = useState<'idle' | 'copied' | 'failed'>('idle');
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);

  useEffect(() => () => {
    if (timer.current) clearTimeout(timer.current);
  }, []);

  if (!message && !whatsAppUrl) return null;

  async function copy() {
    let ok = false;
    try {
      if (typeof navigator !== 'undefined' && navigator.clipboard?.writeText) {
        await navigator.clipboard.writeText(message);
        ok = true;
      }
    } catch {
      ok = false;
    }
    if (!ok && typeof document !== 'undefined') {
      // Older WebViews: a temporary textarea and execCommand.
      try {
        const area = document.createElement('textarea');
        area.value = message;
        area.setAttribute('readonly', '');
        area.style.position = 'fixed';
        area.style.opacity = '0';
        document.body.appendChild(area);
        area.select();
        ok = document.execCommand('copy');
        document.body.removeChild(area);
      } catch {
        ok = false;
      }
    }
    setCopied(ok ? 'copied' : 'failed');
    if (timer.current) clearTimeout(timer.current);
    timer.current = setTimeout(() => setCopied('idle'), 3000);
  }

  return (
    <div className={cn('flex flex-col gap-2 sm:flex-row sm:items-center', className)}>
      <SendProofOnWhatsAppButton whatsAppUrl={whatsAppUrl} shareMessage={message} variant="outline" />
      {message ? (
        <button
          type="button"
          onClick={() => void copy()}
          className="inline-flex min-h-11 items-center justify-center gap-2 rounded-xl border border-border bg-surface px-5 py-2.5 text-sm font-semibold text-navy transition hover:bg-background-light focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
        >
          {copied === 'copied' ? <Check className="h-4 w-4 text-success-strong" aria-hidden="true" /> : <Copy className="h-4 w-4" aria-hidden="true" />}
          {copied === 'copied' ? 'Copied' : 'Copy message'}
        </button>
      ) : null}
      <span className="sr-only" role="status" aria-live="polite">
        {copied === 'copied' ? 'Message copied to the clipboard.' : copied === 'failed' ? 'Could not copy the message.' : ''}
      </span>
      {copied === 'failed' ? (
        <span className="text-xs text-danger-strong">Could not copy — select the message and copy it manually.</span>
      ) : null}
    </div>
  );
}
