'use client';

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { ComponentType } from 'react';
import { Eraser, Hand, Highlighter, Minus, Plus, Redo2, RotateCcw, Undo2 } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Badge } from '@/components/ui/badge';
import { cn } from '@/lib/utils';
import type { ReadingPaperAnnotationDto, ReadingPaperAnnotationKind } from '@/lib/reading-authoring-api';
import { fetchAuthorizedObjectUrlResumable } from '@/lib/api';
import { endTechnicalHold, startTechnicalHold, type TechnicalHoldKind } from '@/lib/assessment-reliability';
import { usePanScroll, PAN_SURFACE_CLASS } from '@/lib/use-pan-scroll';

// Hand moves the page; the single Highlighter drags a yellow mark. Rectangle and Freehand marks saved before
// 3 Nov 2026 still display and can still be removed, but nothing creates them any more.
type Tool = 'Hand' | 'Text';
const HIGHLIGHT_YELLOW = 'rgba(250, 204, 21, 0.42)';

export interface ReadingPdfAsset {
  id: string;
  part: string | null;
  title: string;
  downloadPath: string;
}

export interface ReadingPdfViewerProps {
  paperId: string;
  partCode: string;
  assets: ReadingPdfAsset[];
  annotations: ReadingPaperAnnotationDto[];
  readOnly?: boolean;
  onCreateAnnotation?: (annotation: {
    contentPaperAssetId: string;
    pageNumber: number;
    kind: ReadingPaperAnnotationKind;
    geometryJson: unknown;
  }) => Promise<void>;
  onDeleteAnnotation?: (annotationId: string) => Promise<void>;
  onClearAsset?: (assetId: string) => Promise<void>;
  onClearPaper?: () => Promise<void>;
  className?: string;
  /**
   * Scale a parent applies to this viewer with a CSS transform (the Reading player's in-app zoom). The page is fitted
   * to the width the pane has after that scale, so zooming enlarges the paper instead of refitting it to the pane.
   */
  fitZoom?: number;
  /**
   * Noun used in the "no document attached" empty state. Defaults to
   * "Reading paper"; the Listening module passes "Listening paper" so the
   * shared viewer reads correctly in both contexts.
   */
  documentNoun?: string;
  /** Timed attempt that owns this document, so a confirmed load failure can pause its clock. */
  technicalHold?: { kind: TechnicalHoldKind; attemptId: string } | null;
  /** True while a server technical hold is active, false once loading recovered and the hold ended. */
  onTechnicalHoldChange?: (active: boolean) => void;
}

/**
 * Shared question-paper PDF viewer. Originally Reading-only; now also used by
 * the Listening module (admin answer-sheet authoring + learner exam surface) so
 * both subtests render the uploaded question paper identically. The annotation
 * store (`ReadingPaperAnnotation`) is keyed by user + paper + content-paper
 * asset and is module-agnostic, so the same create/delete callbacks work for
 * Listening papers. Prefer this alias in new (non-Reading) call sites.
 */
export type QuestionPaperPdfAsset = ReadingPdfAsset;
export type QuestionPaperPdfViewerProps = ReadingPdfViewerProps;

interface PdfPage {
  pageNumber: number;
  width: number;
  height: number;
}

type AssetKind = 'pdf' | 'image';

type RectGeometry = { x: number; y: number; width: number; height: number };
type FreehandGeometry = { points: Array<{ x: number; y: number }> };
type HighlightEdit = {
  op: 'added' | 'removed';
  contentPaperAssetId: string;
  pageNumber: number;
  kind: ReadingPaperAnnotationKind;
  geometry: unknown;
};

export function ReadingPdfViewer({
  partCode,
  assets,
  annotations,
  readOnly = false,
  onCreateAnnotation,
  onDeleteAnnotation,
  onClearAsset,
  onClearPaper,
  className,
  fitZoom = 1,
  documentNoun = 'Reading paper',
  technicalHold = null,
  onTechnicalHoldChange,
}: ReadingPdfViewerProps) {
  const asset = useMemo(() => {
    const parentCode = partCode.length > 1 ? partCode.slice(0, 1) : partCode;
    // Official papers attach one booklet per part (A/B/C). Prefer that even when
    // leftover B1–B6 / C1–C2 extract assets exist, so candidates see one PDF.
    return assets.find((candidate) => candidate.part === parentCode)
      ?? assets.find((candidate) => candidate.part === partCode)
      ?? null;
  }, [assets, partCode]);
  const assetKind = useMemo<AssetKind>(() => detectAssetKind(asset?.downloadPath ?? ''), [asset?.downloadPath]);
  const [zoom, setZoom] = useState(100);
  // Hand tool is the default so a learner/admin can grab-and-drag to move the
  // page the instant it opens; the annotation tools are one tap away.
  const [tool, setTool] = useState<Tool>('Hand');
  const pan = usePanScroll(tool === 'Hand');
  const [pages, setPages] = useState<PdfPage[]>([]);
  const [pdfSrc, setPdfSrc] = useState<string | null>(null);
  const viewportRef = useRef<HTMLDivElement>(null);
  const [viewportWidth, setViewportWidth] = useState(0);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [retryKey, setRetryKey] = useState(0);
  const [loadProgress, setLoadProgress] = useState<number | null>(null);
  const holdIdRef = useRef<string | null>(null);
  const holdActiveRef = useRef(false);
  const [holdActive, setHoldActive] = useState(false);
  const onTechnicalHoldChangeRef = useRef(onTechnicalHoldChange);
  useEffect(() => {
    onTechnicalHoldChangeRef.current = onTechnicalHoldChange;
  }, [onTechnicalHoldChange]);
  const [pending, setPending] = useState(false);
  const [undoStack, setUndoStack] = useState<HighlightEdit[]>([]);
  const [redoStack, setRedoStack] = useState<HighlightEdit[]>([]);
  const [draft, setDraft] = useState<{ pageNumber: number; geometry: RectGeometry } | null>(null);
  const canvases = useRef<Map<number, HTMLCanvasElement>>(new Map());
  const dragStart = useRef<{ pageNumber: number; x: number; y: number } | null>(null);

  const assetAnnotations = useMemo(
    () => asset ? annotations.filter((annotation) => annotation.contentPaperAssetId === asset.id) : [],
    [annotations, asset],
  );
  const documentLabel = partCode.length > 1 ? 'Section' : 'Part';

  useEffect(() => {
    const viewport = viewportRef.current;
    if (!viewport) return;
    const updateWidth = () => setViewportWidth(viewport.clientWidth);
    updateWidth();
    const observer = new ResizeObserver(updateWidth);
    observer.observe(viewport);
    return () => observer.disconnect();
  }, []);

  // Reading media is served by the authenticated /v1/media/{id}/content endpoint
  // (Bearer token, behind the same-origin /api/backend proxy). pdf.js cannot
  // attach the auth header to a bare-URL fetch, and a root-relative downloadPath
  // resolves against the web origin — which has no such route (→ 307 to sign-in
  // when signed-out, or a 404 when signed-in). So fetch the bytes authenticated
  // and hand pdf.js a local blob URL instead.
  useEffect(() => {
    if (!asset) {
      setPdfSrc(null);
      setError(null);
      setLoading(false);
      setLoadProgress(null);
      return;
    }
    let cancelled = false;
    let objectUrl: string | null = null;
    const hold = technicalHold;
    const releaseHold = () => {
      if (!hold || !holdIdRef.current) return;
      const holdId = holdIdRef.current;
      holdIdRef.current = null;
      holdActiveRef.current = false;
      setHoldActive(false);
      void endTechnicalHold(hold.kind, hold.attemptId, holdId)
        .then(() => onTechnicalHoldChangeRef.current?.(false))
        .catch(() => {
          // The next start/end/submit auto-closes a stale hold after its bounded allowance.
          onTechnicalHoldChangeRef.current?.(false);
        });
    };
    setError(null);
    setPdfSrc(null);
    setLoadProgress(0);
    (async () => {
      try {
        const url = await fetchAuthorizedObjectUrlResumable(asset.downloadPath, {
          // Range + ETag resume and an idle timeout: a Wi-Fi stall continues
          // from the confirmed byte instead of hanging on "Loading document...".
          onProgress: (progress) => {
            if (cancelled) return;
            setLoadProgress(progress.totalBytes
              ? Math.min(99, Math.round((progress.receivedBytes / progress.totalBytes) * 100))
              : null);
          },
        });
        objectUrl = url;
        if (cancelled) {
          URL.revokeObjectURL(url);
          return;
        }
        setLoadProgress(100);
        setPdfSrc(url);
        releaseHold();
      } catch (err) {
        if (cancelled) return;
        setLoadProgress(null);
        const message = err instanceof Error ? err.message : 'Document could not be loaded.';
        setError(message);
        if (hold && !holdActiveRef.current) {
          holdActiveRef.current = true;
          void startTechnicalHold(hold.kind, hold.attemptId, 'document_transfer_failed', message)
            .then((state) => {
              if (cancelled) {
                holdActiveRef.current = false;
                setHoldActive(false);
                if (state.active && state.holdId) {
                  void endTechnicalHold(hold.kind, hold.attemptId, state.holdId).catch(() => undefined);
                }
                return;
              }
              if (state.active && state.holdId) {
                holdIdRef.current = state.holdId;
                setHoldActive(true);
                onTechnicalHoldChangeRef.current?.(true);
              } else {
                holdActiveRef.current = false;
                setHoldActive(false);
              }
            })
            .catch(() => {
              holdActiveRef.current = false;
              setHoldActive(false);
            });
        }
      }
    })();
    return () => {
      cancelled = true;
      if (objectUrl) URL.revokeObjectURL(objectUrl);
      releaseHold();
    };
    // The hold object is intentionally read through its primitive fields so an
    // inline prop object from a parent does not restart the download each render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [asset, retryKey, technicalHold?.kind, technicalHold?.attemptId]);

  useEffect(() => {
    if (!asset) {
      setPages([]);
      return;
    }
    if (!pdfSrc) return;
    const src = pdfSrc;
    let cancelled = false;
    async function loadDocument() {
      if (!asset) return;
      setLoading(true);
      setError(null);
      try {
        if (assetKind === 'image') {
          await new Promise<void>((resolve, reject) => {
            const image = new Image();
            // FE-012: off-DOM image used only to measure natural dimensions; it is
            // never inserted into the document, so mark it explicitly decorative.
            image.alt = '';
            image.onload = () => {
              if (cancelled) {
                resolve();
                return;
              }
              setPages([{ pageNumber: 1, width: image.naturalWidth, height: image.naturalHeight }]);
              resolve();
            };
            image.onerror = () => reject(new Error('Image could not be loaded.'));
            // src is the authenticated blob URL (fetched via fetchAuthorizedObjectUrl
            // above) — NOT the raw /v1/media path, which 404s on the web origin and
            // carries no Bearer auth.
            image.src = src;
          });
          return;
        }

        const pdfjs = await import('pdfjs-dist/legacy/build/pdf.mjs');
        pdfjs.GlobalWorkerOptions.workerSrc = new URL('pdfjs-dist/legacy/build/pdf.worker.mjs', import.meta.url).toString();
        const pdf = await pdfjs.getDocument({ url: src }).promise;
        const nextPages: PdfPage[] = [];
        for (let pageNumber = 1; pageNumber <= pdf.numPages; pageNumber += 1) {
          const page = await pdf.getPage(pageNumber);
          const viewport = page.getViewport({ scale: 1 });
          nextPages.push({ pageNumber, width: viewport.width, height: viewport.height });
        }
        if (!cancelled) setPages(nextPages);
      } catch (err) {
        if (!cancelled) setError(err instanceof Error ? err.message : 'Document could not be loaded.');
      } finally {
        if (!cancelled) setLoading(false);
      }
    }
    void loadDocument();
    return () => { cancelled = true; };
  }, [asset, pdfSrc, assetKind]);

  useEffect(() => {
    let cancelled = false;
    async function renderPages() {
      if (!asset || !pdfSrc || pages.length === 0 || assetKind !== 'pdf') return;
      const pdfjs = await import('pdfjs-dist/legacy/build/pdf.mjs');
      pdfjs.GlobalWorkerOptions.workerSrc = new URL('pdfjs-dist/legacy/build/pdf.worker.mjs', import.meta.url).toString();
      const pdf = await pdfjs.getDocument({ url: pdfSrc }).promise;
      for (const info of pages) {
        if (cancelled) return;
        const canvas = canvases.current.get(info.pageNumber);
        if (!canvas) continue;
        const page = await pdf.getPage(info.pageNumber);
        // Render at device-pixel density so the canvas isn't upscaled (blurry) on
        // hi-DPI / Retina / 4K screens. Cap the ratio at 3 to bound memory at max
        // zoom; the CSS size stays logical so the %-based annotation overlay layer
        // and getBoundingClientRect() pointer math are unaffected.
        const dpr = Math.min(typeof window !== 'undefined' ? window.devicePixelRatio || 1 : 1, 3);
        const availableWidth = viewportWidth > 0 ? Math.max(0, viewportWidth - 32) : 0;
        const baseScale = availableWidth > 0 ? Math.min(1, (availableWidth * fitZoom) / info.width) : 1;
        const fitScale = (zoom / 100) * baseScale;
        const viewport = page.getViewport({ scale: fitScale * dpr });
        const ctx = canvas.getContext('2d');
        if (!ctx) continue;
        canvas.width = Math.floor(viewport.width);
        canvas.height = Math.floor(viewport.height);
        canvas.style.width = `${Math.floor(viewport.width / dpr)}px`;
        canvas.style.height = `${Math.floor(viewport.height / dpr)}px`;
        await page.render({ canvasContext: ctx, viewport }).promise;
      }
    }
    void renderPages();
    return () => { cancelled = true; };
  }, [asset, assetKind, pages, viewportWidth, zoom, fitZoom]);

  const pushCreate = useCallback(async (pageNumber: number, kind: ReadingPaperAnnotationKind, geometryJson: unknown) => {
    if (!asset || readOnly || !onCreateAnnotation) return;
    setPending(true);
    try {
      await onCreateAnnotation({ contentPaperAssetId: asset.id, pageNumber, kind, geometryJson });
      setUndoStack((prev) => [...prev, { op: 'added', contentPaperAssetId: asset.id, pageNumber, kind, geometry: geometryJson }]);
      setRedoStack([]);
    } finally {
      setPending(false);
    }
  }, [asset, onCreateAnnotation, readOnly]);

  const removeHighlight = useCallback(async (annotation: ReadingPaperAnnotationDto) => {
    if (readOnly || !onDeleteAnnotation) return;
    setPending(true);
    try {
      await onDeleteAnnotation(annotation.id);
      setUndoStack((prev) => [...prev, {
        op: 'removed',
        contentPaperAssetId: annotation.contentPaperAssetId,
        pageNumber: annotation.pageNumber,
        kind: annotation.kind,
        geometry: annotation.geometry,
      }]);
      setRedoStack([]);
    } finally {
      setPending(false);
    }
  }, [onDeleteAnnotation, readOnly]);

  // Undo reverses the last add or removal; redo repeats it.
  const stepHistory = useCallback(async (direction: 'undo' | 'redo') => {
    const stack = direction === 'undo' ? undoStack : redoStack;
    const edit = stack[stack.length - 1];
    if (readOnly || !edit || !onCreateAnnotation || !onDeleteAnnotation) return;
    const shouldExist = (edit.op === 'added') === (direction === 'redo');
    setPending(true);
    try {
      if (shouldExist) {
        await onCreateAnnotation({
          contentPaperAssetId: edit.contentPaperAssetId,
          pageNumber: edit.pageNumber,
          kind: edit.kind,
          geometryJson: edit.geometry,
        });
      } else {
        const saved = annotations.find((candidate) =>
          candidate.contentPaperAssetId === edit.contentPaperAssetId
          && candidate.pageNumber === edit.pageNumber
          && JSON.stringify(candidate.geometry) === JSON.stringify(edit.geometry));
        if (saved) await onDeleteAnnotation(saved.id);
      }
      if (direction === 'undo') {
        setUndoStack((prev) => prev.slice(0, -1));
        setRedoStack((prev) => [...prev, edit]);
      } else {
        setRedoStack((prev) => prev.slice(0, -1));
        setUndoStack((prev) => [...prev, edit]);
      }
    } finally {
      setPending(false);
    }
  }, [annotations, onCreateAnnotation, onDeleteAnnotation, readOnly, redoStack, undoStack]);

  const normalizedPoint = (event: React.PointerEvent<HTMLElement>) => {
    const rect = event.currentTarget.getBoundingClientRect();
    return {
      x: clamp01((event.clientX - rect.left) / rect.width),
      y: clamp01((event.clientY - rect.top) / rect.height),
    };
  };

  if (!asset) {
    return (
      <section className={cn('rounded-[20px] border border-border bg-surface p-6 text-center text-sm text-muted shadow-sm', className)}>
        No {documentLabel} {partCode} document is attached to this {documentNoun}.
      </section>
    );
  }

  return (
    <section className={cn('rounded-[20px] border border-border bg-surface shadow-sm', className)} aria-label={`${documentLabel} ${partCode} document`}>
      <div className="flex flex-wrap items-center justify-between gap-2 border-b border-border p-3">
        <div className="flex items-center gap-2">
          <Badge variant="muted">{documentLabel} {partCode}</Badge>
          <span className="text-sm font-semibold text-navy">{asset.title}</span>
        </div>
        <div className="flex flex-wrap items-center gap-1">
          <ToolbarButton active={tool === 'Hand'} label="Hand (move page)" onClick={() => setTool('Hand')} icon={Hand} />
          {!readOnly ? (
            <>
              <ToolbarButton active={tool === 'Text'} label="Highlighter" onClick={() => setTool((current) => (current === 'Text' ? 'Hand' : 'Text'))} icon={Highlighter} />
              <ToolbarButton disabled={undoStack.length === 0 || pending} label="Undo" onClick={() => void stepHistory('undo')} icon={Undo2} />
              <ToolbarButton disabled={redoStack.length === 0 || pending} label="Redo" onClick={() => void stepHistory('redo')} icon={Redo2} />
              <ToolbarButton disabled={pending} label="Clear PDF" onClick={() => { if (confirm('Clear highlights on this PDF?')) void onClearAsset?.(asset.id); }} icon={Eraser} />
              <ToolbarButton disabled={pending} label="Clear paper" onClick={() => { if (confirm('Clear all highlights on this paper?')) void onClearPaper?.(); }} icon={RotateCcw} />
            </>
          ) : <Badge variant="info">Read-only highlights</Badge>}
          <ToolbarButton label="Zoom out" onClick={() => setZoom((z) => Math.max(50, z - 10))} icon={Minus} />
          <button type="button" className="rounded-md px-2 py-1 text-xs font-bold text-navy" onClick={() => setZoom(100)}>{zoom}%</button>
          <ToolbarButton label="Zoom in" onClick={() => setZoom((z) => Math.min(200, z + 10))} icon={Plus} />
        </div>
      </div>
      {error ? (
        <div className="flex flex-wrap items-center justify-between gap-3 p-4" role="alert">
          <p className="text-sm text-danger-strong">
            {error}
            {technicalHold && holdActive ? ' Your timer is paused while we recover the document.' : ''}
          </p>
          <Button
            variant="ghost"
            className="h-8 px-3 text-xs"
            onClick={() => {
              setError(null);
              setRetryKey((key) => key + 1);
            }}
          >
            <RotateCcw className="mr-1.5 h-3.5 w-3.5" aria-hidden="true" /> Retry loading
          </Button>
        </div>
      ) : null}
      {loading || (asset && !pdfSrc && !error) ? (
        <p className="p-4 text-sm text-muted" role="status">
          Loading document{loadProgress !== null ? ` (${loadProgress}%)` : ''}…
        </p>
      ) : null}
      {/* Shorter below xl, so a landscape phone or tablet can still scroll the page past the document. */}
      <div ref={viewportRef} className="max-h-[60dvh] min-h-0 flex-auto space-y-4 overflow-auto bg-background-light p-4 xl:max-h-[72vh]">
        {pages.map((page) => {
          const availableWidth = viewportWidth > 0 ? Math.max(0, viewportWidth - 32) : 0;
          const baseScale = availableWidth > 0 ? Math.min(1, (availableWidth * fitZoom) / page.width) : 1;
          const fitScale = (zoom / 100) * baseScale;
          const width = page.width * fitScale;
          const height = page.height * fitScale;
          const pageAnnotations = assetAnnotations.filter((annotation) => annotation.pageNumber === page.pageNumber);
          return (
            <div
              key={page.pageNumber}
              // Hand tool: touch is left to the browser (touch-auto), so a swipe scrolls and a pinch zooms.
              className={cn('relative mx-auto bg-white shadow', tool === 'Hand' && [PAN_SURFACE_CLASS, 'touch-auto'], tool === 'Text' && !readOnly && 'cursor-crosshair touch-none select-none')}
              style={{ width, height }}
              onPointerDown={(event) => {
                if (tool === 'Hand') { if (event.pointerType !== 'touch') pan.onPointerDown(event); return; }
                if (readOnly) return;
                const point = normalizedPoint(event);
                // Clicking a highlight with the Highlighter removes it (Undo brings it back).
                const hit = pageAnnotations.find((annotation) => annotationContains(annotation, point));
                if (hit) { void removeHighlight(hit); return; }
                dragStart.current = { pageNumber: page.pageNumber, ...point };
                (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
              }}
              onPointerMove={(event) => {
                if (tool === 'Hand') { pan.onPointerMove(event); return; }
                if (!dragStart.current || dragStart.current.pageNumber !== page.pageNumber) return;
                setDraft({ pageNumber: page.pageNumber, geometry: toRect(dragStart.current, normalizedPoint(event)) });
              }}
              onPointerUp={(event) => {
                if (tool === 'Hand') { pan.onPointerUp(event); return; }
                if (!dragStart.current || dragStart.current.pageNumber !== page.pageNumber) return;
                const currentDraft = draft;
                dragStart.current = null;
                setDraft(null);
                (event.currentTarget as HTMLElement).releasePointerCapture(event.pointerId);
                if (!currentDraft || currentDraft.geometry.width < 0.002 || currentDraft.geometry.height < 0.002) return;
                void pushCreate(page.pageNumber, 'Text', currentDraft.geometry);
              }}
              onPointerCancel={(event) => { if (tool === 'Hand') pan.onPointerCancel(event); }}
            >
              {assetKind === 'pdf' ? (
                <canvas ref={(el) => { if (el) canvases.current.set(page.pageNumber, el); else canvases.current.delete(page.pageNumber); }} />
              ) : (
                <img
                  src={pdfSrc ?? undefined}
                  alt={asset.title}
                  className="block h-full w-full select-none"
                  draggable={false}
                />
              )}
              <div className="pointer-events-none absolute inset-0" aria-hidden>
                {pageAnnotations.map((annotation) => (
                  <AnnotationOverlay
                    key={annotation.id}
                    annotation={annotation}
                  />
                ))}
                {draft && draft.pageNumber === page.pageNumber ? (
                  <DraftOverlay geometry={draft.geometry} />
                ) : null}
              </div>
              <span className="absolute bottom-1 right-2 rounded bg-black/60 px-1.5 py-0.5 text-3xs font-bold text-white">
                {page.pageNumber}
              </span>
            </div>
          );
        })}
      </div>
    </section>
  );
}

/**
 * Module-agnostic alias for {@link ReadingPdfViewer}. Use this name in
 * Listening (and any future subtest) so the shared component reads naturally at
 * the call site. Behaviour is identical.
 */
export const QuestionPaperPdfViewer = ReadingPdfViewer;

function ToolbarButton({ label, icon: Icon, onClick, active, disabled }: {
  label: string;
  icon: ComponentType<{ className?: string }>;
  onClick?: () => void;
  active?: boolean;
  disabled?: boolean;
}) {
  return (
    <Button
      type="button"
      variant="ghost"
      size="sm"
      className={cn('h-8 px-2', active && 'bg-warning/20 text-warning-strong')}
      onClick={onClick}
      disabled={disabled}
      title={label}
      aria-label={label}
    >
      <Icon className="h-4 w-4" />
    </Button>
  );
}

function AnnotationOverlay({ annotation }: { annotation: ReadingPaperAnnotationDto }) {
  const geometry = annotation.geometry as Partial<RectGeometry & FreehandGeometry> | null;
  if (!geometry) return null;
  if (annotation.kind === 'Freehand' && Array.isArray(geometry.points)) {
    const points = geometry.points.map((p) => `${p.x * 100},${p.y * 100}`).join(' ');
    return (
      <svg className="absolute inset-0 h-full w-full" viewBox="0 0 100 100" preserveAspectRatio="none">
        <polyline points={points} fill="none" stroke={HIGHLIGHT_YELLOW} strokeWidth="0.7" strokeLinecap="round" strokeLinejoin="round" />
      </svg>
    );
  }
  if (typeof geometry.x !== 'number' || typeof geometry.y !== 'number'
    || typeof geometry.width !== 'number' || typeof geometry.height !== 'number') return null;
  return <DraftOverlay geometry={geometry as RectGeometry} />;
}

/** Multiply blend: the text underneath stays fully readable. */
function DraftOverlay({ geometry }: { geometry: RectGeometry }) {
  return (
    <div
      className="absolute mix-blend-multiply"
      style={{
        backgroundColor: HIGHLIGHT_YELLOW,
        left: `${geometry.x * 100}%`,
        top: `${geometry.y * 100}%`,
        width: `${geometry.width * 100}%`,
        height: `${geometry.height * 100}%`,
      }}
    />
  );
}

function annotationContains(annotation: ReadingPaperAnnotationDto, point: { x: number; y: number }): boolean {
  const geometry = annotation.geometry as Partial<RectGeometry & FreehandGeometry> | null;
  if (!geometry) return false;
  if (Array.isArray(geometry.points) && geometry.points.length > 0) {
    const xs = geometry.points.map((p) => p.x);
    const ys = geometry.points.map((p) => p.y);
    return point.x >= Math.min(...xs) && point.x <= Math.max(...xs) && point.y >= Math.min(...ys) && point.y <= Math.max(...ys);
  }
  if (typeof geometry.x !== 'number' || typeof geometry.y !== 'number'
    || typeof geometry.width !== 'number' || typeof geometry.height !== 'number') return false;
  return point.x >= geometry.x && point.x <= geometry.x + geometry.width
    && point.y >= geometry.y && point.y <= geometry.y + geometry.height;
}

function toRect(a: { x: number; y: number }, b: { x: number; y: number }): RectGeometry {
  const x = Math.min(a.x, b.x);
  const y = Math.min(a.y, b.y);
  return { x, y, width: Math.abs(a.x - b.x), height: Math.abs(a.y - b.y) };
}

function clamp01(value: number) {
  return Math.max(0, Math.min(1, value));
}

function detectAssetKind(downloadPath: string): AssetKind {
  const normalized = downloadPath.split('?')[0].toLowerCase();
  if (normalized.startsWith('data:image/')) return 'image';
  if (/\.(png|jpe?g|gif|webp|bmp|svg)$/.test(normalized)) return 'image';
  return 'pdf';
}
