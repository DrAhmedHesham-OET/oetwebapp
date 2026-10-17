/**
 * Paper-Based Writing Assessment: client-side preparation of handwriting photos
 * (docs/WRITING-PAPER-BASED.md sections 1 and 7).
 *
 * Decodes a chosen photo / PDF, downscales it so the long edge is at most 2600 px, re-encodes it as JPEG and
 * runs a cheap on-device quality check so a learner can retake an unreadable page straight away. The server
 * re-checks every page and has the final say, so the check is deliberately conservative: a false 'ok' costs
 * nothing (the server catches it), a false 'retake' blocks a good page and is worse.
 *
 * Browser only. Everything that touches `document`, canvas or pdf.js happens inside functions, never at import,
 * so importing this module during SSR is safe.
 */
import type { WritingPaperPageQuality } from './paper-types';

// ─── Limits ──────────────────────────────────────────────────────────────────

/** Refuse any chosen file above this size (a phone photo is 2-8 MB; 40 MB is a runaway RAW/scan). */
const MAX_INPUT_BYTES = 40 * 1024 * 1024;
/** Longest edge of the uploaded page. 2600 px keeps pen strokes legible on a full A4 page. */
const MAX_LONG_EDGE_PX = 2600;
/** JPEG quality of every re-encode (PNG sources too). */
const JPEG_QUALITY = 0.9;
/** PDF pages rendered when the caller gives no limit (the server limit is 5 pages). */
const DEFAULT_MAX_PDF_PAGES = 5;
/** PDF render scale: 2x of the 72 dpi page box, clamped so the long edge stays within MAX_LONG_EDGE_PX. */
const PDF_RENDER_SCALE = 2;

// ─── Quality thresholds (all measured on a copy with the long edge at most ANALYSIS_MAX_EDGE_PX) ──

/** Quality analysis runs on a downscaled copy; this is its longest edge. */
const ANALYSIS_MAX_EDGE_PX = 800;
/**
 * A pixel counts as "ink" when it is this much darker than the page (median luminance). Kept low because
 * downscaling lightens thin pen strokes.
 */
const INK_CONTRAST = 35;
/** Fraction of ink pixels below which the page looks blank (about 0.05 %; one short line already exceeds it). */
const BLANK_INK_FRACTION = 0.0005;
/** A blank page must also be flat: Laplacian variance below this. Faint writing has more edge energy than this. */
const BLANK_MAX_BLUR_VARIANCE = 40;
/** Laplacian variance below which the page is unreadably blurred => 'retake' (sharp handwriting is typically 150+). */
const BLUR_RETAKE_VARIANCE = 12;
/** Laplacian variance below which the page is borderline soft => 'warn'. */
const BLUR_WARN_VARIANCE = 40;
/** Mean luminance (0-255) below which the photo is dark => 'warn'. */
const DARK_MEAN_WARN = 70;
/** Mean luminance below which the photo is essentially black => 'retake'. */
const DARK_MEAN_RETAKE = 25;
/** The darkest 0.1 % of pixels is still brighter than this => the ink is washed out => 'warn'. */
const WASHED_OUT_DARKEST = 205;
/** Share of the darkest pixels used for the washed-out test. */
const WASHED_OUT_PERCENTILE = 0.001;
/** A pixel at or above this luminance is "near white" (blown out). */
const NEAR_WHITE_LEVEL = 252;
/** Glare: at least this share of near-white pixels while the page itself (median) is clearly not white => 'warn'. */
const GLARE_NEAR_WHITE_FRACTION = 0.08;
/** Glare only applies when the median luminance is below this (a white scan is legitimately all near-white). */
const GLARE_MAX_PAGE_LEVEL = 225;
/** Edge test: width of each border band as a share of the image side. */
const EDGE_BAND_FRACTION = 0.03;
/** Edge test: a pixel is "strong detail" when its absolute Laplacian response exceeds this. */
const EDGE_DETAIL_LEVEL = 60;
/** Edge test: share of strong-detail pixels in a border band that counts as content touching that edge. */
const EDGE_BAND_DENSITY = 0.04;
/** Short edge (px) of the decoded photo below which the resolution is low => 'warn'. */
const MIN_SHORT_EDGE_PX = 700;

// ─── Public types ────────────────────────────────────────────────────────────

export type PaperImageErrorCode =
  | 'heic_unsupported'
  | 'decode_failed'
  | 'pdf_failed'
  | 'too_large'
  | 'unsupported_type';

export class PaperImageError extends Error {
  code: PaperImageErrorCode;

  constructor(code: PaperImageErrorCode, message: string) {
    super(message);
    this.name = 'PaperImageError';
    this.code = code;
  }
}

export interface PreparedPaperImage {
  blob: Blob;
  fileName: string;
  width: number;
  height: number;
  quality: 'ok' | 'warn' | 'retake';
  qualityMessage: string | null;
}

// ─── Learner-facing copy ─────────────────────────────────────────────────────

const MSG_RETAKE_BLUR = 'We could not read part of your page clearly. Please retake this photo before submitting.';
const MSG_RETAKE_BLANK = 'This page looks blank. Please retake the photo so your handwriting is visible.';
const MSG_RETAKE_DARK = 'This photo is too dark to read. Please retake it in better light.';
const MSG_WARN_BLUR = 'This photo looks a little soft. If you can, retake it so every line is sharp.';
const MSG_WARN_DARK = 'This photo is quite dark. Move to better light if you can.';
const MSG_WARN_WASHED = 'This photo looks washed out. Avoid bright light shining directly on the page.';
const MSG_WARN_GLARE = 'There may be glare on the page. Tilt your phone slightly to avoid reflections.';
const MSG_WARN_EDGE = 'Make sure the full page and every handwritten line are visible.';
const MSG_WARN_RESOLUTION = 'This image is small. Move a little closer so the page fills the picture.';

const MSG_HEIC =
  'This photo format is not supported on this device. Please take the photo with your camera app set to JPEG, or choose a JPG/PNG file.';
const MSG_UNSUPPORTED = 'Please choose a JPG, PNG, WebP or HEIC photo, or a PDF.';
const MSG_TOO_LARGE = 'This file is too large. Please choose a file under 40 MB, or take the photo again.';
const MSG_DECODE = 'We could not open this image. Please take the photo again or choose a different file.';
const MSG_PDF = 'We could not read this PDF. Please upload photos of your pages instead, or choose a different PDF.';

// ─── File classification ─────────────────────────────────────────────────────

type FileKind = 'image' | 'heic' | 'pdf';

function classifyFile(file: File): FileKind | null {
  const type = (file.type || '').toLowerCase();
  const name = (file.name || '').toLowerCase();
  if (type === 'application/pdf' || /\.pdf$/.test(name)) return 'pdf';
  if (type === 'image/heic' || type === 'image/heif' || type === 'image/heic-sequence' || type === 'image/heif-sequence') return 'heic';
  if (/\.(heic|heif)$/.test(name)) return 'heic';
  if (type === 'image/jpeg' || type === 'image/jpg' || type === 'image/png' || type === 'image/webp') return 'image';
  if (/\.(jpe?g|png|webp)$/.test(name)) return 'image';
  return null;
}

// ─── Decoding and canvas helpers ─────────────────────────────────────────────

interface DecodedImage {
  source: CanvasImageSource;
  width: number;
  height: number;
  release: () => void;
}

async function decodeImage(blob: Blob): Promise<DecodedImage> {
  if (typeof createImageBitmap === 'function') {
    try {
      const bitmap = await createImageBitmap(blob, { imageOrientation: 'from-image' });
      if (bitmap.width > 0 && bitmap.height > 0) {
        return { source: bitmap, width: bitmap.width, height: bitmap.height, release: () => bitmap.close() };
      }
      bitmap.close();
    } catch {
      // Older Safari rejects the options bag; the <img> path below still applies the EXIF orientation.
    }
  }

  return new Promise<DecodedImage>((resolve, reject) => {
    const url = URL.createObjectURL(blob);
    const img = new Image();
    img.onload = () => {
      if (img.naturalWidth > 0 && img.naturalHeight > 0) {
        resolve({
          source: img,
          width: img.naturalWidth,
          height: img.naturalHeight,
          release: () => URL.revokeObjectURL(url),
        });
      } else {
        URL.revokeObjectURL(url);
        reject(new Error('empty image'));
      }
    };
    img.onerror = () => {
      URL.revokeObjectURL(url);
      reject(new Error('image decode failed'));
    };
    img.src = url;
  });
}

function createCanvas(width: number, height: number): { canvas: HTMLCanvasElement; ctx: CanvasRenderingContext2D } {
  const canvas = document.createElement('canvas');
  canvas.width = width;
  canvas.height = height;
  const ctx = canvas.getContext('2d');
  if (!ctx) throw new PaperImageError('decode_failed', MSG_DECODE);
  // A transparent source (PNG, PDF) would otherwise turn black in JPEG.
  ctx.fillStyle = '#ffffff';
  ctx.fillRect(0, 0, width, height);
  ctx.imageSmoothingEnabled = true;
  ctx.imageSmoothingQuality = 'high';
  return { canvas, ctx };
}

function freeCanvas(canvas: HTMLCanvasElement) {
  // Safari keeps large canvas backing stores alive until they are resized.
  canvas.width = 0;
  canvas.height = 0;
}

function canvasToJpeg(canvas: HTMLCanvasElement): Promise<Blob> {
  return new Promise((resolve, reject) => {
    canvas.toBlob(
      (blob) => (blob ? resolve(blob) : reject(new PaperImageError('decode_failed', MSG_DECODE))),
      'image/jpeg',
      JPEG_QUALITY,
    );
  });
}

// ─── Quality assessment ──────────────────────────────────────────────────────

interface QualityVerdict {
  quality: WritingPaperPageQuality;
  message: string | null;
}

const QUALITY_OK: QualityVerdict = { quality: 'ok', message: null };

/**
 * Cheap on-device read of how usable the page is. Any failure (no canvas read access, memory) yields 'ok':
 * the server check is authoritative.
 * @param decodedShortEdge short edge of the original decoded image in px, or null when it does not apply (PDF pages).
 */
function assessQuality(source: HTMLCanvasElement, decodedShortEdge: number | null): QualityVerdict {
  try {
    const scale = Math.min(1, ANALYSIS_MAX_EDGE_PX / Math.max(source.width, source.height));
    const w = Math.max(8, Math.round(source.width * scale));
    const h = Math.max(8, Math.round(source.height * scale));
    const small = document.createElement('canvas');
    small.width = w;
    small.height = h;
    const ctx = small.getContext('2d', { willReadFrequently: true });
    if (!ctx) return QUALITY_OK;
    ctx.fillStyle = '#ffffff';
    ctx.fillRect(0, 0, w, h);
    ctx.imageSmoothingEnabled = true;
    ctx.imageSmoothingQuality = 'high';
    ctx.drawImage(source, 0, 0, w, h);
    const rgba = ctx.getImageData(0, 0, w, h).data;
    small.width = 0;
    small.height = 0;

    const total = w * h;
    const gray = new Uint8Array(total);
    const hist = new Int32Array(256);
    let sum = 0;
    for (let i = 0, p = 0; i < total; i += 1, p += 4) {
      const g = (rgba[p] * 299 + rgba[p + 1] * 587 + rgba[p + 2] * 114) / 1000;
      const level = g < 0 ? 0 : g > 255 ? 255 : Math.round(g);
      gray[i] = level;
      hist[level] += 1;
      sum += level;
    }
    const mean = sum / total;

    const percentile = (fraction: number) => {
      const target = fraction * total;
      let cumulative = 0;
      for (let level = 0; level < 256; level += 1) {
        cumulative += hist[level];
        if (cumulative >= target) return level;
      }
      return 255;
    };
    const median = percentile(0.5);
    const darkest = percentile(WASHED_OUT_PERCENTILE);

    let nearWhite = 0;
    for (let level = NEAR_WHITE_LEVEL; level < 256; level += 1) nearWhite += hist[level];

    const inkLevel = median - INK_CONTRAST;
    let ink = 0;
    for (let level = 0; level < inkLevel && level < 256; level += 1) ink += hist[level];

    // Laplacian variance (focus) and strong-detail density in the four border bands (page cropped too tight).
    const bandX = Math.max(2, Math.round(w * EDGE_BAND_FRACTION));
    const bandY = Math.max(2, Math.round(h * EDGE_BAND_FRACTION));
    let lapSum = 0;
    let lapSumSq = 0;
    let lapCount = 0;
    const bandDetail = { left: 0, right: 0, top: 0, bottom: 0 };
    for (let y = 1; y < h - 1; y += 1) {
      const row = y * w;
      for (let x = 1; x < w - 1; x += 1) {
        const i = row + x;
        const lap = 4 * gray[i] - gray[i - 1] - gray[i + 1] - gray[i - w] - gray[i + w];
        lapSum += lap;
        lapSumSq += lap * lap;
        lapCount += 1;
        if (lap > EDGE_DETAIL_LEVEL || lap < -EDGE_DETAIL_LEVEL) {
          if (x < bandX) bandDetail.left += 1;
          if (x >= w - bandX) bandDetail.right += 1;
          if (y < bandY) bandDetail.top += 1;
          if (y >= h - bandY) bandDetail.bottom += 1;
        }
      }
    }
    const lapMean = lapCount > 0 ? lapSum / lapCount : 0;
    const blurVariance = lapCount > 0 ? lapSumSq / lapCount - lapMean * lapMean : 0;

    // 1. Retake: only the clear-cut failures.
    const inkFraction = ink / total;
    if (inkFraction < BLANK_INK_FRACTION && blurVariance < BLANK_MAX_BLUR_VARIANCE && mean >= DARK_MEAN_RETAKE) {
      return { quality: 'retake', message: MSG_RETAKE_BLANK };
    }
    if (mean < DARK_MEAN_RETAKE) return { quality: 'retake', message: MSG_RETAKE_DARK };
    if (blurVariance < BLUR_RETAKE_VARIANCE) return { quality: 'retake', message: MSG_RETAKE_BLUR };

    // 2. Warn: borderline, the learner decides.
    if (blurVariance < BLUR_WARN_VARIANCE) return { quality: 'warn', message: MSG_WARN_BLUR };
    if (mean < DARK_MEAN_WARN) return { quality: 'warn', message: MSG_WARN_DARK };
    if (darkest > WASHED_OUT_DARKEST) return { quality: 'warn', message: MSG_WARN_WASHED };
    if (nearWhite / total >= GLARE_NEAR_WHITE_FRACTION && median < GLARE_MAX_PAGE_LEVEL) {
      return { quality: 'warn', message: MSG_WARN_GLARE };
    }
    const detailDensity = (count: number, band: number, side: number) => count / Math.max(1, band * side);
    if (
      detailDensity(bandDetail.left, bandX, h) > EDGE_BAND_DENSITY &&
      detailDensity(bandDetail.right, bandX, h) > EDGE_BAND_DENSITY &&
      detailDensity(bandDetail.top, bandY, w) > EDGE_BAND_DENSITY &&
      detailDensity(bandDetail.bottom, bandY, w) > EDGE_BAND_DENSITY
    ) {
      return { quality: 'warn', message: MSG_WARN_EDGE };
    }
    if (decodedShortEdge !== null && decodedShortEdge < MIN_SHORT_EDGE_PX) {
      return { quality: 'warn', message: MSG_WARN_RESOLUTION };
    }
    return QUALITY_OK;
  } catch {
    return QUALITY_OK;
  }
}

/** Assess, encode and release a finished page canvas. */
async function finishPage(
  canvas: HTMLCanvasElement,
  fileName: string,
  decodedShortEdge: number | null,
): Promise<PreparedPaperImage> {
  try {
    const verdict = assessQuality(canvas, decodedShortEdge);
    const blob = await canvasToJpeg(canvas);
    return {
      blob,
      fileName,
      width: canvas.width,
      height: canvas.height,
      quality: verdict.quality,
      qualityMessage: verdict.message,
    };
  } finally {
    freeCanvas(canvas);
  }
}

function pageFileName(stamp: number, index: number) {
  return `paper-page-${stamp}-${index}.jpg`;
}

// ─── Images ──────────────────────────────────────────────────────────────────

async function prepareImage(file: File, isHeic: boolean, stamp: number): Promise<PreparedPaperImage> {
  let decoded: DecodedImage;
  try {
    decoded = await decodeImage(file);
  } catch {
    throw isHeic ? new PaperImageError('heic_unsupported', MSG_HEIC) : new PaperImageError('decode_failed', MSG_DECODE);
  }

  try {
    const scale = Math.min(1, MAX_LONG_EDGE_PX / Math.max(decoded.width, decoded.height));
    const width = Math.max(1, Math.round(decoded.width * scale));
    const height = Math.max(1, Math.round(decoded.height * scale));
    const { canvas, ctx } = createCanvas(width, height);
    ctx.drawImage(decoded.source, 0, 0, width, height);
    return await finishPage(canvas, pageFileName(stamp, 1), Math.min(decoded.width, decoded.height));
  } finally {
    decoded.release();
  }
}

// ─── PDF ─────────────────────────────────────────────────────────────────────

interface PdfViewport {
  width: number;
  height: number;
}
interface PdfPage {
  getViewport(params: { scale: number }): PdfViewport;
  render(params: { canvasContext: CanvasRenderingContext2D; viewport: PdfViewport }): { promise: Promise<void> };
  cleanup?: () => void;
}
interface PdfDocument {
  numPages: number;
  getPage(pageNumber: number): Promise<PdfPage>;
  destroy?: () => Promise<void> | void;
}

async function preparePdf(file: File, maxPages: number, stamp: number): Promise<PreparedPaperImage[]> {
  let pdf: PdfDocument | null = null;
  try {
    // Same dynamic import and worker wiring as components/domain/writing/WritingStimulusViewer.tsx.
    const pdfjs = await import('pdfjs-dist/legacy/build/pdf.mjs');
    pdfjs.GlobalWorkerOptions.workerSrc = new URL(
      'pdfjs-dist/legacy/build/pdf.worker.mjs',
      import.meta.url,
    ).toString();
    const data = new Uint8Array(await file.arrayBuffer());
    pdf = (await pdfjs.getDocument({ data }).promise) as unknown as PdfDocument;

    const pageCount = Math.min(pdf.numPages, Math.max(1, Math.floor(maxPages)));
    const pages: PreparedPaperImage[] = [];
    for (let pageNumber = 1; pageNumber <= pageCount; pageNumber += 1) {
      const page = await pdf.getPage(pageNumber);
      const base = page.getViewport({ scale: 1 });
      const scale = Math.min(PDF_RENDER_SCALE, MAX_LONG_EDGE_PX / Math.max(base.width, base.height));
      const viewport = page.getViewport({ scale });
      const { canvas, ctx } = createCanvas(Math.max(1, Math.floor(viewport.width)), Math.max(1, Math.floor(viewport.height)));
      await page.render({ canvasContext: ctx, viewport }).promise;
      page.cleanup?.();
      pages.push(await finishPage(canvas, pageFileName(stamp, pageNumber), null));
    }
    if (pages.length === 0) throw new PaperImageError('pdf_failed', MSG_PDF);
    return pages;
  } catch (error) {
    if (error instanceof PaperImageError) throw error;
    throw new PaperImageError('pdf_failed', MSG_PDF);
  } finally {
    try {
      await pdf?.destroy?.();
    } catch {
      // Releasing the parsed document is best-effort.
    }
  }
}

// ─── Public API ──────────────────────────────────────────────────────────────

/**
 * Prepare one chosen file for upload. An image yields one page; a PDF yields one page per rendered PDF page
 * (up to `maxPdfPages`, default 5). Throws {@link PaperImageError} with a learner-safe message.
 */
export async function preparePaperFile(
  file: File,
  options: { maxPdfPages?: number } = {},
): Promise<PreparedPaperImage[]> {
  const kind = classifyFile(file);
  if (!kind) throw new PaperImageError('unsupported_type', MSG_UNSUPPORTED);
  if (file.size > MAX_INPUT_BYTES) throw new PaperImageError('too_large', MSG_TOO_LARGE);

  const stamp = Date.now();
  if (kind === 'pdf') return preparePdf(file, options.maxPdfPages ?? DEFAULT_MAX_PDF_PAGES, stamp);
  return [await prepareImage(file, kind === 'heic', stamp)];
}

/** Rotate an already prepared page by 90 / -90 / 180 degrees and re-run the quality check. */
export async function rotatePaperImage(
  blob: Blob,
  degrees: 90 | -90 | 180,
  fileName?: string,
): Promise<PreparedPaperImage> {
  let decoded: DecodedImage;
  try {
    decoded = await decodeImage(blob);
  } catch {
    throw new PaperImageError('decode_failed', MSG_DECODE);
  }

  try {
    const quarterTurn = degrees !== 180;
    const width = quarterTurn ? decoded.height : decoded.width;
    const height = quarterTurn ? decoded.width : decoded.height;
    const { canvas, ctx } = createCanvas(width, height);
    ctx.translate(width / 2, height / 2);
    ctx.rotate((degrees * Math.PI) / 180);
    ctx.drawImage(decoded.source, -decoded.width / 2, -decoded.height / 2, decoded.width, decoded.height);
    return await finishPage(canvas, fileName ?? pageFileName(Date.now(), 1), Math.min(width, height));
  } finally {
    decoded.release();
  }
}
