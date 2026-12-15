'use client';

import { getMotionPresenceMode, getSurfaceMotion, getSurfaceTransition, prefersReducedMotion } from '@/lib/motion';
import { triggerImpactHaptic } from '@/lib/mobile/haptics';
import { cn } from '@/lib/utils';
import { AnimatePresence, motion, useReducedMotionConfig } from 'motion/react';
import { X } from 'lucide-react';
import { useCallback, useEffect, useId, useMemo, useRef, useState, type ReactNode, type RefObject } from 'react';
import { createPortal } from 'react-dom';

// Overlays render through a body portal: the app shell's scroll containers
// create their own stacking contexts (`relative z-10`), so an inline `z-50`
// dialog would still paint BELOW the fixed bottom nav (`z-40`) on mobile.
// Portaling to <body> lets `z-50` win everywhere, like a native app sheet.
function useBodyPortalTarget() {
  const [target, setTarget] = useState<HTMLElement | null>(null);
  useEffect(() => {
    setTarget(document.body);
  }, []);
  return target;
}

interface ModalProps {
  open: boolean;
  onClose: () => void;
  title?: string;
  children: ReactNode;
  className?: string;
  size?: 'sm' | 'md' | 'lg';
  /** Accessible name when there is no visible `title`. */
  ariaLabel?: string;
  /** Merged over the body's padding/overflow (e.g. `p-0 sm:p-0` for edge-to-edge content). */
  bodyClassName?: string;
  /**
   * When `false` the dialog cannot be dismissed by Escape, a backdrop click or a
   * close button: the caller closes it by setting `open` to false (blocking notices).
   * Defaults to `true`, so existing dialogs behave exactly as before.
   */
  dismissible?: boolean;
}

const sizeStyles: Record<string, string> = {
  sm: 'max-w-[calc(100vw-1.5rem)] sm:max-w-sm',
  md: 'max-w-[calc(100vw-1.5rem)] sm:max-w-lg',
  lg: 'max-w-[calc(100vw-1.5rem)] sm:max-w-2xl',
};

// FE-031: shared body-scroll lock with a refcount + captured previous value.
// Without this, two stacked overlays (e.g. a confirm Modal opened from a Drawer)
// each toggle `body.overflow` independently, so closing the inner one releases
// the lock while the outer is still open and the background scrolls.
let scrollLockCount = 0;
let previousBodyOverflow = '';
function lockBodyScroll(): () => void {
  if (typeof document === 'undefined') return () => {};
  if (scrollLockCount === 0) {
    previousBodyOverflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
  }
  scrollLockCount += 1;
  let released = false;
  return () => {
    if (released) return;
    released = true;
    scrollLockCount = Math.max(0, scrollLockCount - 1);
    if (scrollLockCount === 0) {
      document.body.style.overflow = previousBodyOverflow;
    }
  };
}

type FocusRestoreDescriptor = {
  id?: string;
  tagName: string;
  ariaLabel?: string;
  name?: string;
  text?: string;
  /** Stable `data-row-key` attribute, used to re-locate table rows after
   *  React re-renders invalidate a direct element reference. */
  dataRowKey?: string;
};

function describeFocusTarget(element: HTMLElement | null): FocusRestoreDescriptor | null {
  if (!element) return null;
  return {
    id: element.id || undefined,
    tagName: element.tagName.toLowerCase(),
    ariaLabel: element.getAttribute('aria-label') || undefined,
    name: element.getAttribute('name') || undefined,
    text: element.textContent?.trim() || undefined,
    dataRowKey: element.getAttribute('data-row-key') || undefined,
  };
}

function resolveFocusTarget(element: HTMLElement | null, descriptor: FocusRestoreDescriptor | null) {
  if (element && element.isConnected) {
    return element;
  }

  if (!descriptor) {
    return null;
  }

  // Stable data-row-key lookup — preferred over text-matching which is
  // locale-sensitive and fails when column content changes after re-render.
  if (descriptor.dataRowKey) {
    const byRowKey = document.querySelector<HTMLElement>(`[data-row-key="${descriptor.dataRowKey}"]`);
    if (byRowKey instanceof HTMLElement) {
      return byRowKey;
    }
  }

  if (descriptor.id) {
    const byId = document.getElementById(descriptor.id);
    if (byId instanceof HTMLElement) {
      return byId;
    }
  }

  const candidates = Array.from(document.querySelectorAll<HTMLElement>(descriptor.tagName));

  if (descriptor.ariaLabel) {
    const byAria = candidates.find((candidate) => candidate.getAttribute('aria-label') === descriptor.ariaLabel);
    if (byAria) {
      return byAria;
    }
  }

  if (descriptor.name) {
    const byName = candidates.find((candidate) => candidate.getAttribute('name') === descriptor.name);
    if (byName) {
      return byName;
    }
  }

  if (descriptor.text) {
    const byText = candidates.find((candidate) => candidate.textContent?.trim() === descriptor.text);
    if (byText) {
      return byText;
    }
  }

  return null;
}

function queueFocusRestore(element: HTMLElement | null, descriptor: FocusRestoreDescriptor | null) {
  let attempts = 0;

  const tryRestoreFocus = () => {
    // The retry chain runs on a setTimeout / requestAnimationFrame schedule that
    // can outlive the test harness teardown (jsdom tears down `document` on
    // unmount, so a delayed callback throws "document is not defined" and the
    // vitest worker flags it as an unhandled rejection). Guard every DOM access
    // so an aborted teardown is a no-op instead of a thrown error.
    if (typeof document === 'undefined' || typeof window === 'undefined') return;

    const restoreTarget = resolveFocusTarget(element, descriptor);
    if (!restoreTarget) {
      if (attempts < 6) {
        attempts += 1;
        window.setTimeout(tryRestoreFocus, 50);
      }
      return;
    }

    restoreTarget.focus();
    if (document.activeElement !== restoreTarget && attempts < 6) {
      attempts += 1;
      requestAnimationFrame(() => {
        if (typeof document === 'undefined') return;
        restoreTarget.focus();
        if (document.activeElement !== restoreTarget) {
          window.setTimeout(tryRestoreFocus, 50);
        }
      });
    }
  };

  if (typeof window !== 'undefined') {
    window.setTimeout(tryRestoreFocus, 50);
  }
}

const FOCUSABLE_SELECTOR = 'button, [href], input, select, textarea, [tabindex]:not([tabindex="-1"])';

/** Tab stops only: a disabled or hidden control must not count as the trap's first or last element. */
function getFocusable(container: HTMLElement): HTMLElement[] {
  return Array.from(container.querySelectorAll<HTMLElement>(FOCUSABLE_SELECTOR)).filter(
    (element) =>
      element.tabIndex >= 0 &&
      !element.hasAttribute('disabled') &&
      element.getAttribute('aria-hidden') !== 'true' &&
      element.getClientRects().length > 0,
  );
}

// Open overlays, newest last. Only the top one answers Escape and traps Tab, so one
// Escape closes only the overlay in front (every overlay listens on the document).
const openOverlays: object[] = [];

/**
 * Shared open/close lifecycle for Modal and Drawer: Escape closes, Tab is
 * trapped inside `containerRef`, body scroll is locked (refcounted), the first
 * focusable element is focused on open, and focus is restored to the opener
 * once the exit animation completes. Returns the AnimatePresence
 * `onExitComplete` handler.
 */
export function useOverlayLifecycle(
  open: boolean,
  onClose: () => void,
  containerRef: RefObject<HTMLDivElement | null>,
  restoreFocusOnClose = true,
) {
  const restoreFocusRef = useRef<HTMLElement | null>(null);
  const restoreFocusDescriptorRef = useRef<FocusRestoreDescriptor | null>(null);
  const wasOpenRef = useRef(false);
  const shouldRestoreFocusRef = useRef(false);

  // Hold the latest onClose in a ref so the open/close effect below depends only
  // on `open`. Without this, parents that pass an inline `onClose={() => ...}`
  // create a new function reference on every render — every keystroke in a
  // child input would re-run the effect and steal focus back to the close button.
  const onCloseRef = useRef(onClose);
  useEffect(() => {
    onCloseRef.current = onClose;
  }, [onClose]);

  useEffect(() => {
    if (!open) return;
    restoreFocusRef.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    restoreFocusDescriptorRef.current = describeFocusTarget(restoreFocusRef.current);
    const overlayToken = {};
    openOverlays.push(overlayToken);
    const handler = (event: KeyboardEvent) => {
      if (openOverlays[openOverlays.length - 1] !== overlayToken) return;
      if (event.key === 'Escape' && !event.defaultPrevented) {
        onCloseRef.current();
        event.preventDefault();
        return;
      }
      if (event.key !== 'Tab' || !containerRef.current) return;
      const focusable = getFocusable(containerRef.current);
      if (focusable.length === 0) return;
      const first = focusable[0];
      const last = focusable[focusable.length - 1];
      if (event.shiftKey) {
        if (document.activeElement === first) {
          event.preventDefault();
          last.focus();
        }
      } else if (document.activeElement === last) {
        event.preventDefault();
        first.focus();
      }
    };
    document.addEventListener('keydown', handler);
    const releaseScrollLock = lockBodyScroll();
    requestAnimationFrame(() => {
      if (containerRef.current) getFocusable(containerRef.current)[0]?.focus();
    });
    return () => {
      document.removeEventListener('keydown', handler);
      const index = openOverlays.indexOf(overlayToken);
      if (index !== -1) openOverlays.splice(index, 1);
      releaseScrollLock();
    };
  }, [open, containerRef]);

  useEffect(() => {
    if (!open && wasOpenRef.current) {
      shouldRestoreFocusRef.current = true;
    }
    wasOpenRef.current = open;
  }, [open]);

  return useCallback(() => {
    if (!shouldRestoreFocusRef.current) {
      return;
    }

    shouldRestoreFocusRef.current = false;
    if (!restoreFocusOnClose) {
      return;
    }
    queueFocusRestore(restoreFocusRef.current, restoreFocusDescriptorRef.current);
  }, [restoreFocusOnClose]);
}

function getOverlayBackdropMotion(reducedMotion: boolean) {
  return reducedMotion
    ? { initial: false, animate: { opacity: 1 }, exit: { opacity: 0 }, transition: { duration: 0.12 } }
    : {
        initial: { opacity: 0 },
        animate: { opacity: 1 },
        exit: { opacity: 0 },
        transition: { duration: 0.18 },
      };
}

function OverlayCloseButton({ onClose }: { onClose: () => void }) {
  return (
    <button
      type="button"
      onClick={() => {
        void triggerImpactHaptic('LIGHT');
        onClose();
      }}
      className="touch-target rounded-xl p-2.5 text-muted transition-colors hover:bg-background-light hover:text-navy focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
      aria-label="Close"
    >
      <X className="h-5 w-5" aria-hidden="true" />
    </button>
  );
}

const ignoreClose = () => {};

export function Modal({ open, onClose: requestClose, title, children, className, size = 'md', ariaLabel, bodyClassName, dismissible = true }: ModalProps) {
  const onClose = dismissible ? requestClose : ignoreClose;
  const portalTarget = useBodyPortalTarget();
  const titleId = useId();
  const dialogRef = useRef<HTMLDivElement>(null);
  const reducedMotion = prefersReducedMotion(useReducedMotionConfig());
  const panelMotion = getSurfaceMotion('overlay', reducedMotion);
  const backdropMotion = getOverlayBackdropMotion(reducedMotion);
  const presenceMode = getMotionPresenceMode(reducedMotion);
  const handleExitComplete = useOverlayLifecycle(open, onClose, dialogRef);

  if (!portalTarget) return null;

  return createPortal(
    <AnimatePresence initial={false} mode={presenceMode} onExitComplete={handleExitComplete}>
      {open ? (
        <div
          className="fixed inset-0 z-50 flex items-start justify-center px-2 pb-[max(0.5rem,var(--safe-area-inset-bottom))] pt-[max(0.5rem,var(--safe-area-inset-top))] sm:items-center sm:px-4 sm:pb-[max(1rem,var(--safe-area-inset-bottom))] sm:pt-[max(1rem,var(--safe-area-inset-top))]"
          role="dialog"
          aria-modal="true"
          aria-labelledby={title ? titleId : undefined}
          aria-label={title ? undefined : (ariaLabel ?? 'Dialog')}
        >
          <motion.div
            className="fixed inset-0 bg-black/40"
            onClick={() => {
              void triggerImpactHaptic('LIGHT');
              onClose();
            }}
            aria-hidden="true"
            {...backdropMotion}
          />
          <motion.div
            ref={dialogRef}
            className={cn(
              'relative flex max-h-[calc(100dvh-1rem-var(--safe-area-inset-top)-var(--safe-area-inset-bottom))] w-full flex-col overflow-hidden rounded-surface border border-border bg-surface shadow-lg sm:max-h-[calc(100dvh-2rem-var(--safe-area-inset-top)-var(--safe-area-inset-bottom))]',
              sizeStyles[size],
              className,
            )}
            {...panelMotion}
          >
            {title && (
              <div className="flex items-center justify-between border-b border-border px-4 py-4 sm:px-6 sm:py-5">
                <h2 id={titleId} className="text-lg font-bold text-navy">
                  {title}
                </h2>
                {dismissible ? <OverlayCloseButton onClose={onClose} /> : null}
              </div>
            )}
            <div className={cn('min-h-0 flex-1 overflow-y-auto px-4 py-4 sm:px-6 sm:py-5', bodyClassName)}>{children}</div>
          </motion.div>
        </div>
      ) : null}
    </AnimatePresence>,
    portalTarget,
  );
}

interface DrawerProps {
  open: boolean;
  onClose: () => void;
  title?: string;
  children: ReactNode;
  side?: 'right' | 'left';
  className?: string;
  /**
   * When `false`, the Drawer skips its own focus-restoration on close. Use
   * this when the parent owns focus restoration (e.g. via a stable
   * `data-row-key` lookup) to avoid racing the modal's late
   * `onExitComplete` callback — see admin audit-logs.
   */
  restoreFocusOnClose?: boolean;
  /** Accessible name when there is no visible `title`. */
  ariaLabel?: string;
  /** `false` for editors: a stray click outside must not throw away unsaved edits (Escape and the X still close). */
  closeOnBackdrop?: boolean;
}

export function Drawer({ open, onClose, title, children, side = 'right', className, restoreFocusOnClose = true, ariaLabel, closeOnBackdrop = true }: DrawerProps) {
  const portalTarget = useBodyPortalTarget();
  const drawerTitleId = useId();
  const drawerRef = useRef<HTMLDivElement>(null);
  const reducedMotion = prefersReducedMotion(useReducedMotionConfig());
  const backdropMotion = getOverlayBackdropMotion(reducedMotion);
  const presenceMode = getMotionPresenceMode(reducedMotion);
  const drawerMotion = useMemo(
    () =>
      reducedMotion
        ? {
            initial: false,
            animate: { opacity: 1 },
            exit: { opacity: 0 },
            transition: { duration: 0.12 },
          }
        : {
            initial: { opacity: 0, x: side === 'right' ? 24 : -24 },
            animate: { opacity: 1, x: 0 },
            exit: { opacity: 0, x: side === 'right' ? 24 : -24 },
            transition: getSurfaceTransition('overlay', reducedMotion),
          },
    [reducedMotion, side],
  );

  const handleExitComplete = useOverlayLifecycle(open, onClose, drawerRef, restoreFocusOnClose);

  if (!portalTarget) return null;

  return createPortal(
    <AnimatePresence initial={false} mode={presenceMode} onExitComplete={handleExitComplete}>
      {open ? (
        <div
          className="fixed inset-0 z-50"
          role="dialog"
          aria-modal="true"
          aria-labelledby={title ? drawerTitleId : undefined}
          aria-label={title ? undefined : (ariaLabel ?? 'Panel')}
        >
          <motion.div
            className="fixed inset-0 bg-black/40"
            onClick={() => {
              if (!closeOnBackdrop) return;
              void triggerImpactHaptic('LIGHT');
              onClose();
            }}
            aria-hidden="true"
            {...backdropMotion}
          />
          <motion.div
            ref={drawerRef}
            className={cn(
              'fixed bottom-0 top-0 flex w-full max-w-md flex-col border-l border-border bg-surface pb-[var(--safe-area-inset-bottom)] pt-[var(--safe-area-inset-top)] shadow-lg',
              side === 'right' ? 'right-0' : 'left-0 border-l-0 border-r',
              className,
            )}
            {...drawerMotion}
          >
            {title && (
              <div className="flex shrink-0 items-center justify-between border-b border-border px-4 py-4 sm:px-6 sm:py-5">
                <h2 id={drawerTitleId} className="text-lg font-bold text-navy">
                  {title}
                </h2>
                <OverlayCloseButton onClose={onClose} />
              </div>
            )}
            <div className="min-h-0 flex-1 overflow-y-auto px-4 py-4 sm:px-6 sm:py-5">{children}</div>
          </motion.div>
        </div>
      ) : null}
    </AnimatePresence>,
    portalTarget,
  );
}
