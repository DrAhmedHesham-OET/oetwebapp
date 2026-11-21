'use client';

import { useEffect, useRef, useState } from 'react';
import { Check, Copy } from 'lucide-react';
import { cn } from '@/lib/utils';

/** Async Clipboard API first, then the textarea + execCommand route older WebViews (Capacitor/Tauri) still need. */
async function copyText(text: string): Promise<boolean> {
  try {
    if (typeof navigator !== 'undefined' && navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(text);
      return true;
    }
  } catch {
    /* fall through to the legacy path */
  }
  if (typeof document === 'undefined') return false;
  try {
    const area = document.createElement('textarea');
    area.value = text;
    area.setAttribute('readonly', '');
    area.style.position = 'fixed';
    area.style.opacity = '0';
    document.body.appendChild(area);
    area.select();
    const ok = document.execCommand('copy');
    document.body.removeChild(area);
    return ok;
  } catch {
    return false;
  }
}

/**
 * One-tap promo-code button for the checkout Coupon code field. It shows the admin-chosen text (`label`, optional) and
 * code and copies that exact code, so the candidate can paste it into the field and tap Apply. Both are passed in, never hard-coded here.
 * The same tap also puts the code into the field (`onFill`), because a clipboard write can report success and still
 * leave nothing to paste (embedded webviews, blocked clipboard permission): the candidate then only taps Apply.
 * Render with `key={code}` so a changed code starts from a fresh (not "Copied") state.
 */
export function PromoCodeCopyButton({ code, label, onFill, className }: { code: string; label?: string; onFill: (code: string) => void; className?: string }) {
  const [state, setState] = useState<'idle' | 'copied' | 'failed'>('idle');
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);

  useEffect(() => () => {
    if (timer.current) clearTimeout(timer.current);
  }, []);

  async function copy() {
    onFill(code);
    const ok = await copyText(code);
    setState(ok ? 'copied' : 'failed');
    if (timer.current) clearTimeout(timer.current);
    timer.current = setTimeout(() => setState('idle'), 2500);
  }

  return (
    <>
      <button
        type="button"
        onClick={() => void copy()}
        aria-label={`Copy promo code ${code}${label ? `, ${label}` : ''}`}
        title="Tap to copy this code"
        data-testid="checkout-promo-code-copy"
        className={cn(
          'inline-flex min-h-10 max-w-full items-center gap-1.5 rounded-lg border px-3 py-1.5 text-start text-sm font-semibold transition focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30 sm:max-w-[75%]',
          state === 'copied'
            ? 'border-success/40 bg-success/10 text-success-strong'
            : 'border-primary/40 bg-primary/5 text-primary hover:border-primary hover:bg-primary/10',
          className,
        )}
      >
        {state === 'copied' ? <Check className="h-4 w-4 shrink-0" aria-hidden="true" /> : <Copy className="h-4 w-4 shrink-0" aria-hidden="true" />}
        <span className="flex min-w-0 flex-col leading-tight">
          {label ? <span className="text-xs font-medium opacity-80">{label}</span> : null}
          <span className="truncate font-mono tracking-tight">{state === 'copied' ? 'Copied' : code}</span>
        </span>
      </button>
      <span role="status" aria-live="polite" className="sr-only">
        {state === 'copied' ? `Promo code ${code} copied and added to the Coupon code field` : state === 'failed' ? `Could not copy the code, but ${code} was added to the Coupon code field.` : ''}
      </span>
      {state === 'failed' ? (
        <span className="basis-full text-xs text-danger-strong">Could not copy automatically, but {code} was added to the Coupon code field. Tap Apply.</span>
      ) : null}
    </>
  );
}
