'use client';

import { useCallback, useEffect, useMemo, useRef, useState, type ChangeEvent } from 'react';
import { Camera, Trash2, Upload } from 'lucide-react';
import { fetchAuthorizedObjectUrl } from '@/lib/api';
import { isApiError } from '@/lib/api/client';
import {
  deleteWritingPaperHandoffPage,
  getWritingPaperHandoffState,
  uploadWritingPaperHandoffPage,
  writingPaperHandoffPageContentPath,
} from '@/lib/writing/paper-api';
import {
  PaperImageError,
  preparePaperFile,
  type PaperImageErrorCode,
  type PreparedPaperImage,
} from '@/lib/writing/paper-image';
import type { WritingPaperHandoffState, WritingPaperPageQuality } from '@/lib/writing/paper-types';
import { captureWithNativeCamera, isNativeCameraAvailable } from '@/lib/mobile/camera';

/**
 * The public phone page behind the desktop QR code (docs/WRITING-PAPER-BASED.md section 7).
 * It lives outside the learner layout (no next-intl bundle, no sign-in), so it carries its own small
 * English + Arabic table. It only ever knows the handoff token from the URL; it never shows case notes,
 * the transcript or anything else about the attempt, and it never logs or tracks the token.
 */

type Lang = 'en' | 'ar';

interface Strings {
  brand: string;
  title: string;
  timeLeft: string;
  lateNote: string;
  takePhoto: string;
  chooseFiles: string;
  pages: string;
  page: string;
  remove: string;
  removeAria: string;
  qualityOk: string;
  qualityWarn: string;
  qualityRetake: string;
  closeNote: string;
  loading: string;
  connection: string;
  invalidTitle: string;
  invalidBody: string;
  closedTitle: string;
  closedBody: string;
  limit: string;
  totalTooLarge: string;
  preparing: string;
  uploading: string;
  uploadFailed: string;
  removeFailed: string;
  retakeFallback: string;
  noPages: string;
  errors: Record<PaperImageErrorCode, string>;
}

const STRINGS: Record<Lang, Strings> = {
  en: {
    brand: 'OET with Dr Ahmed Hesham',
    title: 'Upload your handwritten letter',
    timeLeft: 'Upload time left',
    lateNote: 'The upload time is over, but you can still add pages.',
    takePhoto: 'Take a Photo',
    chooseFiles: 'Choose Files',
    pages: 'Your pages ({n} of {max})',
    page: 'Page {n}',
    remove: 'Remove',
    removeAria: 'Remove page {n}',
    qualityOk: 'Looks good',
    qualityWarn: 'Check photo',
    qualityRetake: 'Retake',
    closeNote: 'You can close this page once your pages show on your computer.',
    loading: 'Loading...',
    connection: 'Connection problem. Retrying...',
    invalidTitle: 'This link is no longer valid',
    invalidBody: 'It may have expired. Please show a new QR code on your computer and scan it again.',
    closedTitle: 'The upload window has closed',
    closedBody: 'No more pages can be added from this phone. Please go back to your computer.',
    limit: 'You have reached the maximum of {max} pages. Remove a page to add another.',
    totalTooLarge: 'These pages are too large together. Remove a page or take a smaller photo.',
    preparing: 'Preparing your photo...',
    uploading: 'Uploading...',
    uploadFailed: 'This page could not be uploaded. Please try again.',
    removeFailed: 'This page could not be removed. Please try again.',
    retakeFallback: 'Please retake this photo before submitting.',
    noPages: 'No pages yet. Take a photo of each page of your letter.',
    errors: {
      heic_unsupported:
        'This photo format is not supported on this device. Please take the photo with your camera app set to JPEG, or choose a JPG/PNG file.',
      decode_failed: 'We could not open this image. Please take the photo again or choose a different file.',
      pdf_failed: 'We could not read this PDF. Please upload photos of your pages instead, or choose a different PDF.',
      too_large: 'This file is too large. Please choose a file under 40 MB, or take the photo again.',
      unsupported_type: 'Please choose a JPG, PNG, WebP or HEIC photo, or a PDF.',
    },
  },
  ar: {
    brand: 'OET with Dr Ahmed Hesham',
    title: 'ارفع رسالتك المكتوبة بخط اليد',
    timeLeft: 'الوقت المتبقي للرفع',
    lateNote: 'انتهى وقت الرفع، لكن لا يزال بإمكانك إضافة صفحات.',
    takePhoto: 'التقط صورة',
    chooseFiles: 'اختر ملفات',
    pages: 'صفحاتك ({n} من {max})',
    page: 'الصفحة {n}',
    remove: 'إزالة',
    removeAria: 'إزالة الصفحة {n}',
    qualityOk: 'تبدو جيدة',
    qualityWarn: 'راجع الصورة',
    qualityRetake: 'أعد التصوير',
    closeNote: 'يمكنك إغلاق هذه الصفحة بعد أن تظهر صفحاتك على جهاز الكمبيوتر.',
    loading: 'جارٍ التحميل...',
    connection: 'مشكلة في الاتصال. جارٍ إعادة المحاولة...',
    invalidTitle: 'هذا الرابط لم يعد صالحًا',
    invalidBody: 'ربما انتهت صلاحيته. اعرض رمز QR جديدًا على جهاز الكمبيوتر وامسحه مرة أخرى.',
    closedTitle: 'انتهت مدة الرفع',
    closedBody: 'لا يمكن إضافة صفحات أخرى من هذا الهاتف. يرجى العودة إلى جهاز الكمبيوتر.',
    limit: 'لقد وصلت إلى الحد الأقصى وهو {max} صفحات. احذف صفحة لإضافة أخرى.',
    totalTooLarge: 'حجم هذه الصفحات كبير معًا. احذف صفحة أو التقط صورة أصغر.',
    preparing: 'جارٍ تجهيز صورتك...',
    uploading: 'جارٍ الرفع...',
    uploadFailed: 'تعذّر رفع هذه الصفحة. حاول مرة أخرى.',
    removeFailed: 'تعذّرت إزالة هذه الصفحة. حاول مرة أخرى.',
    retakeFallback: 'يرجى إعادة تصوير هذه الصفحة قبل الإرسال.',
    noPages: 'لا توجد صفحات بعد. التقط صورة لكل صفحة من رسالتك.',
    errors: {
      heic_unsupported:
        'صيغة هذه الصورة غير مدعومة على هذا الجهاز. التقط الصورة من تطبيق الكاميرا بصيغة JPEG، أو اختر ملف JPG/PNG.',
      decode_failed: 'تعذّر فتح هذه الصورة. التقط الصورة مرة أخرى أو اختر ملفًا آخر.',
      pdf_failed: 'تعذّرت قراءة ملف PDF هذا. ارفع صور صفحاتك بدلًا منه أو اختر ملف PDF آخر.',
      too_large: 'هذا الملف كبير جدًا. اختر ملفًا أقل من 40 ميغابايت أو التقط الصورة مرة أخرى.',
      unsupported_type: 'اختر صورة بصيغة JPG أو PNG أو WebP أو HEIC، أو ملف PDF.',
    },
  },
};

const POLL_MS = 5000;
const ACCEPT_FILES = 'image/jpeg,image/png,image/webp,image/heic,image/heif,application/pdf,.heic,.heif,.pdf';

const fmt = (template: string, vars: Record<string, string | number>) =>
  template.replace(/\{(\w+)\}/g, (_, key: string) => String(vars[key] ?? ''));

const formatClock = (totalSeconds: number) => {
  const safe = Math.max(0, Math.floor(totalSeconds));
  return `${Math.floor(safe / 60)}:${String(safe % 60).padStart(2, '0')}`;
};

const safeDecode = (value: string) => {
  try {
    return decodeURIComponent(value);
  } catch {
    return value;
  }
};

/** A 4xx other than timeout / throttle means the token itself is bad (expired, revoked, wrong). */
const isDeadTokenError = (error: unknown) =>
  isApiError(error) && error.status >= 400 && error.status < 500 && error.status !== 408 && error.status !== 429;

interface Notice {
  kind: 'info' | 'error';
  text: string;
}

const BADGE_CLASS: Record<WritingPaperPageQuality, string> = {
  ok: 'bg-success/10 text-success-strong',
  warn: 'bg-warning/10 text-warning-strong',
  retake: 'bg-danger/10 text-danger-strong',
};

const BUTTON_BASE =
  'inline-flex min-h-[48px] w-full items-center justify-center gap-2 rounded-xl px-4 py-3 text-base font-semibold transition-colors focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary disabled:cursor-not-allowed disabled:opacity-50';

export function PaperUploadClient({ token: rawToken }: { token: string }) {
  const token = useMemo(() => safeDecode(rawToken), [rawToken]);
  const [lang, setLang] = useState<Lang>('en');
  const [state, setState] = useState<WritingPaperHandoffState | null>(null);
  const [receivedAt, setReceivedAt] = useState(0);
  const [now, setNow] = useState(0);
  const [loaded, setLoaded] = useState(false);
  const [invalid, setInvalid] = useState(false);
  const [offline, setOffline] = useState(false);
  const [busy, setBusy] = useState<'preparing' | 'uploading' | null>(null);
  const [removing, setRemoving] = useState<string | null>(null);
  const [notices, setNotices] = useState<Notice[]>([]);
  const [thumbs, setThumbs] = useState<Record<string, string>>({});

  const stateRef = useRef<WritingPaperHandoffState | null>(null);
  const thumbRef = useRef<Map<string, string>>(new Map());
  const pendingThumbRef = useRef<Set<string>>(new Set());
  const mountedRef = useRef(true);
  const cameraInputRef = useRef<HTMLInputElement>(null);
  const filesInputRef = useRef<HTMLInputElement>(null);

  const t = STRINGS[lang];

  // Language: the document language first, then the phone's own language. Arabic flips to RTL.
  useEffect(() => {
    const documentLang = (document.documentElement.lang || '').toLowerCase();
    const phoneLang = (navigator.language || '').toLowerCase();
    setLang(documentLang.startsWith('ar') || phoneLang.startsWith('ar') ? 'ar' : 'en');
  }, []);

  const applyState = useCallback((next: WritingPaperHandoffState) => {
    stateRef.current = next;
    setState(next);
  }, []);

  const refresh = useCallback(async () => {
    try {
      const next = await getWritingPaperHandoffState(token);
      if (!mountedRef.current) return;
      applyState(next);
      setReceivedAt(Date.now());
      setNow(Date.now());
      setOffline(false);
      setInvalid(false);
      setLoaded(true);
    } catch (error) {
      if (!mountedRef.current) return;
      if (isDeadTokenError(error)) {
        setInvalid(true);
        setLoaded(true);
      } else {
        setOffline(true);
      }
    }
  }, [token, applyState]);

  // Poll the server state; stop for good once the link is known to be dead.
  useEffect(() => {
    if (invalid) return;
    void refresh();
    const timer = window.setInterval(() => void refresh(), POLL_MS);
    return () => window.clearInterval(timer);
  }, [refresh, invalid]);

  // One-second tick for the countdown (display only; the server stays the clock).
  const countdownActive = state?.phase === 'upload';
  useEffect(() => {
    if (!countdownActive) return;
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, [countdownActive]);

  // Thumbnails: fetched with the token only, revoked as soon as a page disappears or the page unmounts.
  const pageList = state?.pages;
  useEffect(() => {
    mountedRef.current = true;
    const thumbMap = thumbRef.current;
    const pendingSet = pendingThumbRef.current;
    const pages = pageList ?? [];
    const ids = new Set(pages.map((page) => page.id));

    let removed = false;
    for (const [id, url] of thumbMap) {
      if (!ids.has(id)) {
        URL.revokeObjectURL(url);
        thumbMap.delete(id);
        removed = true;
      }
    }
    if (removed) setThumbs(Object.fromEntries(thumbMap));

    for (const page of pages) {
      if (thumbMap.has(page.id) || pendingSet.has(page.id)) continue;
      pendingSet.add(page.id);
      fetchAuthorizedObjectUrl(writingPaperHandoffPageContentPath(token, page.id))
        .then((url) => {
          const stillListed = stateRef.current?.pages.some((p) => p.id === page.id) ?? false;
          if (!mountedRef.current || !stillListed) {
            URL.revokeObjectURL(url);
            return;
          }
          thumbMap.set(page.id, url);
          setThumbs(Object.fromEntries(thumbMap));
        })
        .catch(() => {
          // A missing thumbnail only costs the preview; the page itself is already uploaded.
        })
        .finally(() => {
          pendingSet.delete(page.id);
        });
    }
  }, [pageList, token]);

  useEffect(() => {
    const thumbMap = thumbRef.current;
    return () => {
      mountedRef.current = false;
      for (const url of thumbMap.values()) URL.revokeObjectURL(url);
      thumbMap.clear();
    };
  }, []);

  const handleFiles = useCallback(
    async (files: File[]) => {
      if (files.length === 0) return;
      const issues: Notice[] = [];
      setNotices([]);
      try {
        for (const file of files) {
          const start = stateRef.current;
          if (!start || !start.canUpload || start.phase === 'closed') break;
          const slots = start.maxPages - start.pages.length;
          if (slots <= 0) {
            issues.push({ kind: 'error', text: fmt(t.limit, { max: start.maxPages }) });
            break;
          }

          setBusy('preparing');
          let prepared: PreparedPaperImage[];
          try {
            prepared = await preparePaperFile(file, { maxPdfPages: slots });
          } catch (error) {
            issues.push({
              kind: 'error',
              text: error instanceof PaperImageError ? t.errors[error.code] : t.errors.decode_failed,
            });
            continue;
          }

          for (const page of prepared) {
            const current = stateRef.current;
            if (!current) break;
            if (current.pages.length >= current.maxPages) {
              issues.push({ kind: 'error', text: fmt(t.limit, { max: current.maxPages }) });
              break;
            }
            if (page.quality === 'retake') {
              issues.push({ kind: 'error', text: page.qualityMessage ?? t.retakeFallback });
              continue;
            }
            const usedBytes = current.pages.reduce((sum, p) => sum + p.bytes, 0);
            if (usedBytes + page.blob.size > current.maxTotalBytes) {
              issues.push({ kind: 'error', text: t.totalTooLarge });
              continue;
            }

            setBusy('uploading');
            try {
              const saved = await uploadWritingPaperHandoffPage(token, page.blob, page.fileName, {
                clientQuality: page.quality,
                width: page.width,
                height: page.height,
              });
              const latest = stateRef.current ?? current;
              applyState({ ...latest, pages: [...latest.pages, saved] });
              if (page.quality === 'warn' && page.qualityMessage) {
                issues.push({ kind: 'info', text: page.qualityMessage });
              }
            } catch {
              issues.push({ kind: 'error', text: t.uploadFailed });
            }
          }
        }
      } finally {
        setBusy(null);
        setNotices(issues);
        void refresh();
      }
    },
    [applyState, refresh, t, token],
  );

  const onInputChange = (event: ChangeEvent<HTMLInputElement>) => {
    const files = Array.from(event.target.files ?? []);
    event.target.value = '';
    void handleFiles(files);
  };

  const onTakePhoto = async () => {
    if (isNativeCameraAvailable()) {
      try {
        const file = await captureWithNativeCamera();
        if (file) await handleFiles([file]);
        return;
      } catch {
        // Permission denied or plugin trouble: fall back to the browser camera input below.
      }
    }
    cameraInputRef.current?.click();
  };

  const onRemove = async (pageId: string) => {
    setRemoving(pageId);
    setNotices([]);
    try {
      await deleteWritingPaperHandoffPage(token, pageId);
    } catch {
      setNotices([{ kind: 'error', text: t.removeFailed }]);
    } finally {
      setRemoving(null);
      void refresh();
    }
  };

  // ── Derived view state ────────────────────────────────────────────────────
  const pages = state?.pages ?? [];
  const closed = !!state && (state.phase === 'closed' || !state.canUpload);
  const limitReached = !!state && pages.length >= state.maxPages;
  const actionsDisabled = !state || closed || limitReached || busy !== null;
  const remaining = state
    ? Math.max(0, state.uploadSecondsRemaining - Math.max(0, Math.floor((now - receivedAt) / 1000)))
    : 0;
  const dir = lang === 'ar' ? 'rtl' : 'ltr';

  const qualityLabel = (quality: WritingPaperPageQuality) =>
    quality === 'ok' ? t.qualityOk : quality === 'warn' ? t.qualityWarn : t.qualityRetake;

  return (
    <div dir={dir} lang={lang} className="min-h-screen bg-background-light text-navy">
      <header className="bg-oet-navy px-4 py-4 text-center text-white">
        <p className="text-sm font-semibold tracking-wide">{t.brand}</p>
      </header>

      <main className="mx-auto w-full max-w-md px-4 py-6">
        <h1 className="text-xl font-bold leading-snug text-navy">{t.title}</h1>

        {/* Polite status region: connection, progress and per-photo notices. */}
        <div aria-live="polite" role="status" className="mt-3 space-y-2 text-sm">
          {offline && <p className="text-warning-strong">{t.connection}</p>}
          {busy === 'preparing' && <p className="text-muted">{t.preparing}</p>}
          {busy === 'uploading' && <p className="text-muted">{t.uploading}</p>}
          {notices.map((notice, index) => (
            <p
              key={`${index}-${notice.text}`}
              className={notice.kind === 'error' ? 'font-medium text-danger-strong' : 'text-warning-strong'}
            >
              {notice.text}
            </p>
          ))}
        </div>

        {!loaded && !invalid && <p className="mt-6 text-sm text-muted">{offline ? t.connection : t.loading}</p>}

        {invalid && (
          <section className="mt-6 rounded-2xl border border-border bg-surface p-5" aria-live="polite">
            <h2 className="text-lg font-bold text-navy">{t.invalidTitle}</h2>
            <p className="mt-2 text-sm leading-6 text-muted">{t.invalidBody}</p>
          </section>
        )}

        {!invalid && state && (
          <>
            {state.phase === 'upload' && !closed && (
              <p className="mt-3 inline-flex min-h-[32px] items-center rounded-full bg-primary/10 px-3 py-1 text-sm font-semibold text-primary">
                {t.timeLeft}: <span className="ms-1 tabular-nums">{formatClock(remaining)}</span>
              </p>
            )}
            {state.phase === 'late_upload' && !closed && <p className="mt-3 text-sm text-muted">{t.lateNote}</p>}

            {closed ? (
              <section className="mt-5 rounded-2xl border border-border bg-surface p-5">
                <h2 className="text-lg font-bold text-navy">{t.closedTitle}</h2>
                <p className="mt-2 text-sm leading-6 text-muted">{t.closedBody}</p>
              </section>
            ) : (
              <div className="mt-5 space-y-3">
                <button
                  type="button"
                  onClick={() => void onTakePhoto()}
                  disabled={actionsDisabled}
                  className={`${BUTTON_BASE} bg-primary text-white hover:bg-primary-dark dark:bg-primary-700`}
                >
                  <Camera className="h-5 w-5" aria-hidden="true" />
                  {t.takePhoto}
                </button>
                <button
                  type="button"
                  onClick={() => filesInputRef.current?.click()}
                  disabled={actionsDisabled}
                  className={`${BUTTON_BASE} border border-border bg-surface text-navy hover:border-border-hover`}
                >
                  <Upload className="h-5 w-5" aria-hidden="true" />
                  {t.chooseFiles}
                </button>
                <input
                  ref={cameraInputRef}
                  type="file"
                  accept="image/*"
                  capture="environment"
                  className="hidden"
                  tabIndex={-1}
                  onChange={onInputChange}
                />
                <input
                  ref={filesInputRef}
                  type="file"
                  accept={ACCEPT_FILES}
                  multiple
                  className="hidden"
                  tabIndex={-1}
                  onChange={onInputChange}
                />
                {limitReached && (
                  <p className="text-sm font-medium text-warning-strong">{fmt(t.limit, { max: state.maxPages })}</p>
                )}
              </div>
            )}

            <section className="mt-6" aria-label={fmt(t.pages, { n: pages.length, max: state.maxPages })}>
              <h2 className="text-sm font-bold uppercase tracking-wide text-muted">
                {fmt(t.pages, { n: pages.length, max: state.maxPages })}
              </h2>
              {pages.length === 0 ? (
                <p className="mt-3 text-sm text-muted">{t.noPages}</p>
              ) : (
                <ul className="mt-3 grid grid-cols-2 gap-3">
                  {pages.map((page) => {
                    const thumb = thumbs[page.id];
                    return (
                      <li key={page.id} className="flex flex-col rounded-xl border border-border bg-surface p-2">
                        <div className="flex aspect-[3/4] w-full items-center justify-center overflow-hidden rounded-lg bg-background-light">
                          {thumb ? (
                            // eslint-disable-next-line @next/next/no-img-element
                            <img
                              src={thumb}
                              alt={fmt(t.page, { n: page.pageNo })}
                              className="h-full w-full object-contain"
                            />
                          ) : (
                            <span className="text-xs text-muted">{fmt(t.page, { n: page.pageNo })}</span>
                          )}
                        </div>
                        <p className="mt-2 text-sm font-semibold text-navy">{fmt(t.page, { n: page.pageNo })}</p>
                        <span
                          className={`mt-1 inline-flex w-fit items-center rounded-full px-2 py-0.5 text-xs font-semibold ${BADGE_CLASS[page.quality]}`}
                        >
                          {qualityLabel(page.quality)}
                        </span>
                        {page.qualityMessage && page.quality !== 'ok' && (
                          <p className="mt-1 text-xs leading-5 text-muted">{page.qualityMessage}</p>
                        )}
                        {!closed && (
                          <button
                            type="button"
                            onClick={() => void onRemove(page.id)}
                            disabled={busy !== null || removing !== null}
                            aria-label={fmt(t.removeAria, { n: page.pageNo })}
                            className="mt-2 inline-flex min-h-[44px] w-full items-center justify-center gap-1.5 rounded-lg border border-border px-3 text-sm font-semibold text-danger-strong hover:border-border-hover focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary disabled:cursor-not-allowed disabled:opacity-50"
                          >
                            <Trash2 className="h-4 w-4" aria-hidden="true" />
                            {t.remove}
                          </button>
                        )}
                      </li>
                    );
                  })}
                </ul>
              )}
            </section>

            <p className="mt-8 text-center text-sm leading-6 text-muted">{t.closeNote}</p>
          </>
        )}
      </main>
    </div>
  );
}
