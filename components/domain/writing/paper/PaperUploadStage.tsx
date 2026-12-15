'use client';

import { useCallback, useEffect, useRef, useState, type ChangeEvent } from 'react';
import { useTranslations } from 'next-intl';
import {
  ArrowLeft,
  ArrowRight,
  Camera,
  CheckCircle2,
  ChevronDown,
  ChevronUp,
  FolderOpen,
  RotateCw,
  Trash2,
  Upload,
} from 'lucide-react';
import { InlineAlert } from '@/components/ui/alert';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import {
  InsufficientCreditsModal,
  isInsufficientCreditsError,
  readInsufficientCreditsMessage,
} from '@/components/domain/InsufficientCreditsModal';
import { captureWithNativeCamera, isNativeCameraAvailable } from '@/lib/mobile/camera';
import {
  deleteWritingPaperPage,
  fetchWritingPaperPageBlob,
  reorderWritingPaperPages,
  submitWritingPaperAttempt,
  uploadWritingPaperPage,
} from '@/lib/writing/paper-api';
import { PaperImageError, preparePaperFile, rotatePaperImage, type PreparedPaperImage } from '@/lib/writing/paper-image';
import type { WritingPaperAttempt, WritingPaperPage } from '@/lib/writing/paper-types';
import { toCandidateSafeWritingErrorMessage } from '@/lib/writing/submit-keys';
import { useDeadlineCountdown } from '@/lib/writing/useCountdown';
import { cn } from '@/lib/utils';
import { PaperQrHandoff } from './PaperQrHandoff';
import { formatPaperClock, isPaperNetworkError, usePaperDeadlines, usePaperPageUrl } from './paper-utils';

export interface PaperUploadStageProps {
  attempt: WritingPaperAttempt;
  /** The attempt changed locally or from a response (uploads, reorder, remove, phone pages). */
  onAttemptChange: (attempt: WritingPaperAttempt) => void;
  /** Re-read the attempt from the server. */
  onRefresh: () => void;
  /** The submit call succeeded; the page moves on to the status screen. */
  onSubmitted: (attempt: WritingPaperAttempt) => void;
}

interface PendingUpload {
  key: string;
  prepared: PreparedPaperImage;
  /** A re-upload that replaces an existing page (retake / rotate). */
  replacePageId?: string;
  status: 'uploading' | 'failed';
  error?: string;
  network?: boolean;
}

const QUALITY_VARIANT = { ok: 'success', warn: 'warning', retake: 'danger' } as const;

const formatMb = (bytes: number) => Math.max(1, Math.round(bytes / (1024 * 1024)));

function PendingThumb({ blob, alt }: { blob: Blob; alt: string }) {
  const [url, setUrl] = useState<string | null>(null);
  useEffect(() => {
    const objectUrl = URL.createObjectURL(blob);
    setUrl(objectUrl);
    return () => URL.revokeObjectURL(objectUrl);
  }, [blob]);
  // eslint-disable-next-line @next/next/no-img-element
  return url ? <img src={url} alt={alt} className="h-full w-full object-cover opacity-60" /> : null;
}

function PageThumb({ attemptId, page, alt }: { attemptId: string; page: WritingPaperPage; alt: string }) {
  const { url, failed } = usePaperPageUrl(attemptId, page.id);
  if (url) {
    // eslint-disable-next-line @next/next/no-img-element
    return <img src={url} alt={alt} className="h-full w-full object-cover" />;
  }
  return <span className="p-2 text-center text-xs text-muted">{failed ? '!' : '...'}</span>;
}

function ReviewPage({ attemptId, page, alt }: { attemptId: string; page: WritingPaperPage; alt: string }) {
  const { url, failed } = usePaperPageUrl(attemptId, page.id);
  if (url) {
    // eslint-disable-next-line @next/next/no-img-element
    return <img src={url} alt={alt} width={1240} height={1754} className="mx-auto max-h-[70vh] w-full rounded-lg border border-border bg-white object-contain" />;
  }
  return <div className="flex h-48 items-center justify-center rounded-lg border border-border bg-background-light text-sm text-muted">{failed ? '!' : '...'}</div>;
}

/**
 * Upload-only stage: capture or choose pages (each is checked, then uploaded straight away),
 * arrange them, review them full size, and submit. No writing happens here.
 */
export function PaperUploadStage({ attempt, onAttemptChange, onRefresh, onSubmitted }: PaperUploadStageProps) {
  const t = useTranslations();
  const [step, setStep] = useState<'capture' | 'review'>('capture');
  const [pending, setPending] = useState<PendingUpload[]>([]);
  const [fileErrors, setFileErrors] = useState<string[]>([]);
  const [actionError, setActionError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [online, setOnline] = useState(true);
  const [announce, setAnnounce] = useState('');
  const [orderConfirmed, setOrderConfirmed] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [creditsMessage, setCreditsMessage] = useState<string | null>(null);
  const [dragging, setDragging] = useState(false);
  const native = isNativeCameraAvailable();

  const attemptRef = useRef(attempt);
  attemptRef.current = attempt;
  const pendingRef = useRef<PendingUpload[]>([]);
  const queueRef = useRef<Promise<void>>(Promise.resolve());
  const cameraInputRef = useRef<HTMLInputElement>(null);
  const fileInputRef = useRef<HTMLInputElement>(null);
  const retakeTargetRef = useRef<string | null>(null);
  const submitInFlight = useRef(false);
  const keyCounter = useRef(0);

  const updatePending = useCallback((fn: (list: PendingUpload[]) => PendingUpload[]) => {
    pendingRef.current = fn(pendingRef.current);
    setPending(pendingRef.current);
  }, []);

  // ── Upload window clock ───────────────────────────────────────────────────────
  const deadlines = usePaperDeadlines(attempt);
  // The countdown runs only while the timed upload window is open (a needs_reupload attempt has no clock).
  const uploadPhase = attempt.state === 'upload' && attempt.phase === 'upload';
  const uploadSeconds = useDeadlineCountdown(uploadPhase && deadlines ? deadlines.uploadMs : null, {
    onZero: () => onRefresh(),
  });
  const shownUploadSeconds = deadlines ? uploadSeconds : attempt.uploadSecondsRemaining;

  // ── Connection state ──────────────────────────────────────────────────────────
  useEffect(() => {
    setOnline(navigator.onLine);
    const on = () => setOnline(true);
    const off = () => setOnline(false);
    window.addEventListener('online', on);
    window.addEventListener('offline', off);
    return () => {
      window.removeEventListener('online', on);
      window.removeEventListener('offline', off);
    };
  }, []);

  // ── Upload one prepared page (one at a time, never retried silently) ──────────
  const runUpload = useCallback(
    async (item: PendingUpload) => {
      updatePending((list) => list.map((p) => (p.key === item.key ? { ...p, status: 'uploading', error: undefined, network: false } : p)));
      try {
        const page = await uploadWritingPaperPage(attemptRef.current.id, item.prepared.blob, item.prepared.fileName, {
          source: 'web',
          clientQuality: item.prepared.quality === 'ok' ? 'ok' : 'warn',
          width: item.prepared.width,
          height: item.prepared.height,
          replacePageId: item.replacePageId,
        });
        const current = attemptRef.current;
        const pages = (item.replacePageId
          ? current.pages.map((p) => (p.id === item.replacePageId ? page : p))
          : [...current.pages, page]
        ).sort((a, b) => a.pageNo - b.pageNo);
        onAttemptChange({ ...current, pages });
        updatePending((list) => list.filter((p) => p.key !== item.key));
        setOrderConfirmed(false);
        onRefresh();
      } catch (err) {
        const network = isPaperNetworkError(err);
        updatePending((list) =>
          list.map((p) =>
            p.key === item.key
              ? {
                  ...p,
                  status: 'failed',
                  network,
                  error: network
                    ? t('writing.paperMode.upload.interrupted')
                    : toCandidateSafeWritingErrorMessage(err, t('writing.paperMode.upload.error.page')),
                }
              : p,
          ),
        );
      }
    },
    [onAttemptChange, onRefresh, t, updatePending],
  );
  const runUploadRef = useRef(runUpload);
  runUploadRef.current = runUpload;

  const enqueue = useCallback((item: PendingUpload) => {
    queueRef.current = queueRef.current.then(() => runUploadRef.current(item));
  }, []);

  // Back online: send again whatever stopped because the connection dropped.
  useEffect(() => {
    if (!online) return;
    pendingRef.current.filter((p) => p.status === 'failed' && p.network).forEach((p) => enqueue(p));
  }, [online, enqueue]);

  const describeImageError = useCallback(
    (err: unknown) =>
      err instanceof PaperImageError
        ? t(`writing.paperMode.upload.error.image.${err.code}`)
        : t('writing.paperMode.upload.error.image.decode_failed'),
    [t],
  );

  /** Check, then upload, every chosen file. `replacePageId` turns the single result into a retake. */
  const handleFiles = useCallback(
    async (files: File[], replacePageId?: string) => {
      if (files.length === 0) return;
      const errors: string[] = [];
      for (const file of files) {
        const current = attemptRef.current;
        const newCount = current.pages.length + pendingRef.current.filter((p) => !p.replacePageId).length;
        const slots = replacePageId ? 1 : current.maxPages - newCount;
        if (slots <= 0) {
          errors.push(t('writing.paperMode.upload.error.pageLimit', { max: current.maxPages }));
          break;
        }
        let prepared: PreparedPaperImage[];
        try {
          prepared = await preparePaperFile(file, { maxPdfPages: slots });
        } catch (err) {
          errors.push(describeImageError(err));
          continue;
        }
        for (const image of prepared.slice(0, slots)) {
          // A page the device itself judges unreadable (blank, dark, blurred) is never uploaded: retake it first.
          if (image.quality === 'retake') {
            errors.push(image.qualityMessage ?? t('writing.paperMode.upload.retakeCopy'));
            continue;
          }
          const latest = attemptRef.current;
          const replaced = replacePageId ? latest.pages.find((p) => p.id === replacePageId)?.bytes ?? 0 : 0;
          const used =
            latest.pages.reduce((sum, p) => sum + p.bytes, 0) -
            replaced +
            pendingRef.current.filter((p) => p.status === 'uploading').reduce((sum, p) => sum + p.prepared.blob.size, 0);
          if (used + image.blob.size > latest.maxTotalBytes) {
            errors.push(t('writing.paperMode.upload.error.totalSize', { mb: formatMb(latest.maxTotalBytes) }));
            break;
          }
          keyCounter.current += 1;
          const item: PendingUpload = {
            key: `up-${keyCounter.current}`,
            prepared: image,
            replacePageId,
            status: 'uploading',
          };
          updatePending((list) => [...list, item]);
          enqueue(item);
        }
        if (replacePageId) break;
      }
      setFileErrors(errors);
    },
    [describeImageError, enqueue, t, updatePending],
  );

  const takePhoto = async (replacePageId?: string) => {
    if (native) {
      try {
        const file = await captureWithNativeCamera();
        if (file) await handleFiles([file], replacePageId);
        return;
      } catch {
        // Permission denied or no camera: fall back to the browser file input below.
        setFileErrors([t('writing.paperMode.upload.error.camera')]);
      }
    }
    retakeTargetRef.current = replacePageId ?? null;
    cameraInputRef.current?.click();
  };

  const chooseFiles = () => {
    retakeTargetRef.current = null;
    fileInputRef.current?.click();
  };

  const onInputChange = (event: ChangeEvent<HTMLInputElement>) => {
    const files = Array.from(event.target.files ?? []);
    event.target.value = '';
    const target = retakeTargetRef.current ?? undefined;
    retakeTargetRef.current = null;
    void handleFiles(files, target);
  };

  // ── Page actions ──────────────────────────────────────────────────────────────
  const movePage = async (index: number, delta: -1 | 1) => {
    const pages = [...attempt.pages];
    const target = index + delta;
    if (target < 0 || target >= pages.length) return;
    [pages[index], pages[target]] = [pages[target], pages[index]];
    setBusy(true);
    setActionError(null);
    try {
      const next = await reorderWritingPaperPages(attempt.id, pages.map((p) => p.id));
      onAttemptChange(next);
      setOrderConfirmed(false);
      setAnnounce(t('writing.paperMode.upload.moved', { page: target + 1 }));
    } catch (err) {
      setActionError(toCandidateSafeWritingErrorMessage(err, t('writing.paperMode.upload.error.reorder')));
    } finally {
      setBusy(false);
    }
  };

  const removePage = async (page: WritingPaperPage) => {
    setBusy(true);
    setActionError(null);
    try {
      await deleteWritingPaperPage(attempt.id, page.id);
      onAttemptChange({ ...attemptRef.current, pages: attemptRef.current.pages.filter((p) => p.id !== page.id) });
      setOrderConfirmed(false);
      setAnnounce(t('writing.paperMode.upload.removed', { page: page.pageNo }));
      onRefresh();
    } catch (err) {
      setActionError(toCandidateSafeWritingErrorMessage(err, t('writing.paperMode.upload.error.remove')));
    } finally {
      setBusy(false);
    }
  };

  const rotatePage = async (page: WritingPaperPage) => {
    setActionError(null);
    try {
      const blob = await fetchWritingPaperPageBlob(attempt.id, page.id);
      const prepared = await rotatePaperImage(blob, 90, `page-${page.pageNo}.jpg`);
      keyCounter.current += 1;
      const item: PendingUpload = { key: `up-${keyCounter.current}`, prepared, replacePageId: page.id, status: 'uploading' };
      updatePending((list) => [...list, item]);
      enqueue(item);
    } catch (err) {
      setActionError(err instanceof PaperImageError ? describeImageError(err) : t('writing.paperMode.upload.error.rotate'));
    }
  };

  const submit = async () => {
    if (submitInFlight.current) return;
    submitInFlight.current = true;
    setSubmitting(true);
    setSubmitError(null);
    try {
      const submitted = await submitWritingPaperAttempt(attempt.id);
      onSubmitted(submitted);
    } catch (err) {
      submitInFlight.current = false;
      setSubmitting(false);
      if (isInsufficientCreditsError(err)) {
        setCreditsMessage(readInsufficientCreditsMessage(err));
        return;
      }
      setSubmitError(
        isPaperNetworkError(err)
          ? t('writing.paperMode.upload.interrupted')
          : toCandidateSafeWritingErrorMessage(err, t('writing.paperMode.upload.error.submit')),
      );
    }
  };

  // ── Derived view state ────────────────────────────────────────────────────────
  const pages = attempt.pages;
  const uploadingNew = pending.filter((p) => p.status === 'uploading' && !p.replacePageId);
  const replacingIds = new Set(pending.filter((p) => p.status === 'uploading' && p.replacePageId).map((p) => p.replacePageId));
  const failed = pending.filter((p) => p.status === 'failed');
  const anyUploading = pending.some((p) => p.status === 'uploading');
  const atLimit = pages.length + pending.filter((p) => !p.replacePageId).length >= attempt.maxPages;
  const retakePages = pages.filter((p) => p.quality === 'retake');
  const warnPages = pages.filter((p) => p.quality === 'warn');
  const canPreview = pages.length > 0 && !anyUploading && failed.length === 0;
  const canSubmit = canPreview && retakePages.length === 0 && orderConfirmed && online && !submitting;
  const interrupted = !online || failed.some((p) => p.network);

  return (
    <div className="space-y-4" data-testid="paper-upload-stage">
      <input ref={cameraInputRef} type="file" accept="image/*" capture="environment" className="hidden" onChange={onInputChange} tabIndex={-1} aria-hidden="true" />
      <input ref={fileInputRef} type="file" accept="image/*,application/pdf" multiple className="hidden" onChange={onInputChange} tabIndex={-1} aria-hidden="true" />
      <p className="sr-only" aria-live="polite">{announce}</p>

      <header className="flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-border bg-surface p-4 shadow-sm">
        <div>
          <div className="flex flex-wrap items-center gap-2">
            <Badge variant="info" size="sm">{t('writing.paperMode.upload.uploadOnly')}</Badge>
            <Badge variant="muted" size="sm">{t('writing.paperMode.badge')}</Badge>
          </div>
          <h1 className="mt-1 text-lg font-bold text-navy">
            {step === 'review' ? t('writing.paperMode.upload.reviewTitle') : t('writing.paperMode.upload.title')}
          </h1>
        </div>
        {uploadPhase ? (
          <div
            role="timer"
            aria-label={t('writing.paperMode.upload.timerLabel', { time: formatPaperClock(shownUploadSeconds) })}
            className="rounded-xl border border-primary/20 bg-lavender px-3 py-1.5 text-xl font-black tabular-nums text-primary-dark"
            dir="ltr"
          >
            {formatPaperClock(shownUploadSeconds)}
          </div>
        ) : null}
      </header>

      {attempt.phase === 'late_upload' ? (
        <InlineAlert variant="warning" live="polite">{t('writing.paperMode.upload.late')}</InlineAlert>
      ) : null}
      {attempt.state === 'needs_reupload' ? (
        <InlineAlert variant="warning" live="polite">{attempt.message ?? t('writing.paperMode.upload.retakeCopy')}</InlineAlert>
      ) : null}
      {interrupted ? <InlineAlert variant="warning" live="polite">{t('writing.paperMode.upload.interrupted')}</InlineAlert> : null}
      {actionError ? <InlineAlert variant="error" dismissible onDismiss={() => setActionError(null)}>{actionError}</InlineAlert> : null}
      {fileErrors.length > 0 ? (
        <InlineAlert variant="error" dismissible onDismiss={() => setFileErrors([])}>
          <ul className="list-disc space-y-1 ps-4">
            {fileErrors.map((message, index) => <li key={index}>{message}</li>)}
          </ul>
        </InlineAlert>
      ) : null}

      {failed.length > 0 ? (
        <ul className="space-y-2" aria-label={t('writing.paperMode.upload.failedList')}>
          {failed.map((item) => (
            <li key={item.key} className="flex flex-wrap items-center justify-between gap-2 rounded-xl border border-danger/30 bg-danger/10 p-3 text-sm text-danger-strong">
              <span className="min-w-0 flex-1">{item.error}</span>
              <span className="flex gap-2">
                <Button size="sm" variant="outline" onClick={() => enqueue(item)}>{t('writing.paperMode.retry')}</Button>
                <Button size="sm" variant="ghost" onClick={() => updatePending((list) => list.filter((p) => p.key !== item.key))}>
                  {t('writing.paperMode.upload.dismiss')}
                </Button>
              </span>
            </li>
          ))}
        </ul>
      ) : null}

      {step === 'capture' ? (
        <>
          <div className="grid gap-4 lg:grid-cols-[minmax(0,3fr)_minmax(0,2fr)]">
            <div
              onDragOver={(event) => {
                event.preventDefault();
                setDragging(true);
              }}
              onDragLeave={() => setDragging(false)}
              onDrop={(event) => {
                event.preventDefault();
                setDragging(false);
                if (!atLimit) void handleFiles(Array.from(event.dataTransfer.files));
              }}
              className={cn(
                'flex flex-col items-center gap-3 rounded-2xl border-2 border-dashed p-5 text-center',
                dragging ? 'border-primary bg-primary/5' : 'border-border bg-surface',
              )}
            >
              <Upload className="h-8 w-8 text-primary" aria-hidden="true" />
              <p className="text-base font-bold text-navy">{t('writing.paperMode.upload.dropTitle')}</p>
              <p className="text-sm text-muted">{t('writing.paperMode.upload.dropBody')}</p>
              <div className="flex w-full flex-col gap-2 sm:w-auto sm:flex-row">
                <Button onClick={() => void takePhoto()} disabled={atLimit}>
                  <Camera className="h-4 w-4" aria-hidden="true" /> {t('writing.paperMode.upload.takePhoto')}
                </Button>
                <Button variant="outline" onClick={chooseFiles} disabled={atLimit}>
                  <FolderOpen className="h-4 w-4" aria-hidden="true" /> {t('writing.paperMode.upload.chooseFiles')}
                </Button>
              </div>
              <p className="text-xs text-muted">
                {atLimit
                  ? t('writing.paperMode.upload.error.pageLimit', { max: attempt.maxPages })
                  : t('writing.paperMode.upload.limits', { max: attempt.maxPages, mb: formatMb(attempt.maxTotalBytes) })}
              </p>
            </div>
            {native ? null : (
              <div className="hidden sm:block">
                <PaperQrHandoff attemptId={attempt.id} onAttempt={onAttemptChange} />
              </div>
            )}
          </div>

          <InlineAlert variant="warning" live="polite">{t('writing.paperMode.upload.tip')}</InlineAlert>

          <section aria-labelledby="paper-pages-heading" className="space-y-3">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <h2 id="paper-pages-heading" className="text-base font-bold text-navy">
                {t('writing.paperMode.upload.pagesHeading')}
              </h2>
              <span className="text-sm text-muted">{t('writing.paperMode.upload.pagesAdded', { count: pages.length })}</span>
            </div>

            {pages.length === 0 && uploadingNew.length === 0 ? (
              <p className="rounded-xl border border-border bg-background-light p-4 text-sm text-muted">{t('writing.paperMode.upload.noPages')}</p>
            ) : (
              <ul className="grid grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-3">
                {pages.map((page, index) => {
                  const replacing = replacingIds.has(page.id);
                  return (
                    <li key={page.id}>
                      <Card padding="sm" className="flex h-full flex-col gap-2">
                        <div className="relative flex aspect-[3/4] items-center justify-center overflow-hidden rounded-lg border border-border bg-background-light">
                          <PageThumb attemptId={attempt.id} page={page} alt={t('writing.paperMode.upload.pageAlt', { page: page.pageNo })} />
                          {replacing ? (
                            <span className="absolute inset-0 flex items-center justify-center bg-surface/70 text-sm font-semibold text-navy">
                              {t('writing.paperMode.upload.updating')}
                            </span>
                          ) : null}
                        </div>
                        <div className="flex flex-wrap items-center gap-2">
                          <span className="text-sm font-bold text-navy">{t('writing.paperMode.upload.pageLabel', { page: page.pageNo })}</span>
                          <Badge variant={QUALITY_VARIANT[page.quality]} size="sm">
                            {t(`writing.paperMode.upload.quality.${page.quality}`)}
                          </Badge>
                          {page.source === 'phone' ? <Badge variant="muted" size="sm">{t('writing.paperMode.upload.fromPhone')}</Badge> : null}
                        </div>
                        {page.quality === 'retake' ? <p className="text-xs text-danger-strong">{t('writing.paperMode.upload.retakeCopy')}</p> : null}
                        {page.qualityMessage ? <p className="text-xs text-muted">{page.qualityMessage}</p> : null}
                        <div className="mt-auto flex flex-wrap gap-1">
                          <Button
                            size="sm"
                            variant="outline"
                            disabled={busy || index === 0}
                            onClick={() => void movePage(index, -1)}
                            aria-label={t('writing.paperMode.upload.moveEarlier', { page: page.pageNo })}
                          >
                            <ChevronUp className="h-4 w-4" aria-hidden="true" />
                          </Button>
                          <Button
                            size="sm"
                            variant="outline"
                            disabled={busy || index === pages.length - 1}
                            onClick={() => void movePage(index, 1)}
                            aria-label={t('writing.paperMode.upload.moveLater', { page: page.pageNo })}
                          >
                            <ChevronDown className="h-4 w-4" aria-hidden="true" />
                          </Button>
                          <Button
                            size="sm"
                            variant="outline"
                            disabled={busy || replacing}
                            onClick={() => void rotatePage(page)}
                            aria-label={t('writing.paperMode.upload.rotate', { page: page.pageNo })}
                          >
                            <RotateCw className="h-4 w-4" aria-hidden="true" />
                          </Button>
                          <Button
                            size="sm"
                            variant="outline"
                            disabled={busy || replacing}
                            onClick={() => void takePhoto(page.id)}
                            aria-label={t('writing.paperMode.upload.retake', { page: page.pageNo })}
                          >
                            <Camera className="h-4 w-4" aria-hidden="true" />
                          </Button>
                          <Button
                            size="sm"
                            variant="outline"
                            disabled={busy || replacing}
                            onClick={() => void removePage(page)}
                            aria-label={t('writing.paperMode.upload.remove', { page: page.pageNo })}
                          >
                            <Trash2 className="h-4 w-4" aria-hidden="true" />
                          </Button>
                        </div>
                      </Card>
                    </li>
                  );
                })}
                {uploadingNew.map((item) => (
                  <li key={item.key}>
                    <Card padding="sm" className="flex h-full flex-col gap-2">
                      <div className="relative flex aspect-[3/4] items-center justify-center overflow-hidden rounded-lg border border-border bg-background-light">
                        <PendingThumb blob={item.prepared.blob} alt={t('writing.paperMode.upload.uploadingAlt')} />
                        <span className="absolute inset-0 flex items-center justify-center text-sm font-semibold text-navy">
                          {t('writing.paperMode.upload.uploading')}
                        </span>
                      </div>
                      {item.prepared.qualityMessage ? <p className="text-xs text-muted">{item.prepared.qualityMessage}</p> : null}
                    </Card>
                  </li>
                ))}
              </ul>
            )}
          </section>

          <div className="space-y-2">
            <Button fullWidth size="lg" disabled={!canPreview} onClick={() => setStep('review')}>
              {t('writing.paperMode.upload.previewSubmit')} <ArrowRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
            </Button>
            <p className="text-center text-xs text-muted">{t('writing.paperMode.upload.noWriting')}</p>
          </div>
        </>
      ) : (
        <section className="space-y-4" aria-label={t('writing.paperMode.upload.reviewTitle')}>
          <p className="text-sm text-muted">{t('writing.paperMode.upload.reviewIntro')}</p>

          {retakePages.length > 0 ? (
            <InlineAlert variant="error" live="polite" title={t('writing.paperMode.upload.quality.summaryRetake')}>
              <p>{t('writing.paperMode.upload.retakeCopy')}</p>
              <ul className="mt-2 flex flex-wrap gap-2">
                {retakePages.map((page) => (
                  <li key={page.id}>
                    <Button size="sm" variant="outline" onClick={() => void takePhoto(page.id)}>
                      <Camera className="h-4 w-4" aria-hidden="true" /> {t('writing.paperMode.upload.retake', { page: page.pageNo })}
                    </Button>
                  </li>
                ))}
              </ul>
            </InlineAlert>
          ) : warnPages.length > 0 ? (
            <InlineAlert variant="warning" live="polite">{t('writing.paperMode.upload.quality.summaryWarn')}</InlineAlert>
          ) : (
            <InlineAlert variant="success" live="polite" title={t('writing.paperMode.upload.quality.summaryOk')}>
              {t('writing.paperMode.upload.quality.summaryOkBody')}
            </InlineAlert>
          )}

          <ol className="space-y-4">
            {pages.map((page) => (
              <li key={page.id} className="space-y-1">
                <div className="flex items-center gap-2">
                  <span className="text-sm font-bold text-navy">{t('writing.paperMode.upload.pageLabel', { page: page.pageNo })}</span>
                  <Badge variant={QUALITY_VARIANT[page.quality]} size="sm">{t(`writing.paperMode.upload.quality.${page.quality}`)}</Badge>
                </div>
                <ReviewPage attemptId={attempt.id} page={page} alt={t('writing.paperMode.upload.pageAlt', { page: page.pageNo })} />
              </li>
            ))}
          </ol>

          <label className="flex min-h-11 items-start gap-3 rounded-xl border border-border bg-surface p-3 text-sm text-navy">
            <input
              type="checkbox"
              checked={orderConfirmed}
              onChange={(event) => setOrderConfirmed(event.target.checked)}
              className="mt-0.5 h-5 w-5 shrink-0"
            />
            <span>{t('writing.paperMode.upload.orderConfirm')}</span>
          </label>

          {submitError ? <InlineAlert variant="error">{submitError}</InlineAlert> : null}

          <div className="flex flex-col gap-2 sm:flex-row sm:justify-between">
            <Button variant="outline" onClick={() => setStep('capture')} disabled={submitting}>
              <ArrowLeft className="h-4 w-4 rtl:rotate-180" aria-hidden="true" /> {t('writing.paperMode.upload.back')}
            </Button>
            <Button size="lg" onClick={() => void submit()} loading={submitting} disabled={!canSubmit}>
              <CheckCircle2 className="h-4 w-4" aria-hidden="true" /> {t('writing.paperMode.upload.submit')}
            </Button>
          </div>
        </section>
      )}

      <InsufficientCreditsModal
        open={creditsMessage !== null}
        message={creditsMessage ?? ''}
        onClose={() => setCreditsMessage(null)}
      />
    </div>
  );
}
