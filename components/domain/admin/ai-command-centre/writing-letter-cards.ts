'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { aiccWritingApi, type WrAssessPageMeta, type WrReadFile } from '@/lib/api/aicc-writing';
import { PaperImageError, preparePaperFile, rotatePaperImage, type PreparedPaperImage } from '@/lib/writing/paper-image';
import { errorText } from './shared';
import { newKey } from './writing-ui';

export type CardKind = 'letter' | 'notes';
export type CardStatus = 'waiting' | 'reading' | 'read' | 'failed';

/** One uploaded page or document, with the file that will be sent and what the server read from it. */
export interface LetterCard {
  id: string;
  /** The file that is sent: a JPEG prepared from a photo, or the original document. */
  file: File;
  originalName: string;
  isImage: boolean;
  previewUrl: string | null;
  canRotate: boolean;
  quality: 'ok' | 'warn' | 'retake';
  qualityMessage: string | null;
  /** read = the page has text (read by the server, or typed here). failed = the read kept no words, or the call failed: the page has NO text. */
  status: CardStatus;
  words: number;
  error: string | null;
  /** What the server answered for this file, kept for a failed read too (its reason, the printed lines it removed). */
  read: WrReadFile | null;
  /** The text typed here for this page ("Type this page instead"). When set it is the page's text, whatever was read. */
  typedText: string | null;
  /** The photo was turned after it was read, so what was read no longer matches it. */
  needsReread: boolean;
  /** A second reader can be tried for this page (one more paid read, only on a click), with its estimated cost. */
  fallbackUsd: number | null;
  /** What every read of this page has cost since the last assessment was started: retries, second reads and reads made before a rotation or typing
   *  included (a retry replaces `read`, so its cost would otherwise be lost). A call that failed without an answer adds nothing: the ledger has it. */
  spentUsd: number;
}

export interface CardLimits {
  maxPages: number;
  maxBytes: number;
  /** Accepted extensions without the dot. */
  formats: string[];
}

export const DEFAULT_FORMATS = ['jpg', 'jpeg', 'png', 'heic', 'heif', 'webp', 'pdf', 'docx', 'txt'];

const IMAGE_EXTENSIONS = new Set(['jpg', 'jpeg', 'png', 'heic', 'heif', 'webp']);

const MIME_EXTENSION: Record<string, string> = {
  'image/jpeg': 'jpg',
  'image/jpg': 'jpg',
  'image/png': 'png',
  'image/webp': 'webp',
  'image/heic': 'heic',
  'image/heif': 'heif',
  'application/pdf': 'pdf',
  'text/plain': 'txt',
  'application/vnd.openxmlformats-officedocument.wordprocessingml.document': 'docx',
};

/** The value for the `accept` attribute: every extension the server accepts, plus the matching MIME types for phones. */
export function acceptAttribute(formats: string[]): string {
  const extensions = formats.map((f) => `.${f.replace(/^\./, '').toLowerCase()}`);
  return [...extensions, ...Object.keys(MIME_EXTENSION).filter((m) => m !== 'image/jpg')].join(',');
}

function extensionOf(file: File, accepted: Set<string>): string {
  const byName = /\.([A-Za-z0-9]+)$/.exec(file.name)?.[1]?.toLowerCase() ?? '';
  if (byName && accepted.has(byName)) return byName;
  const byMime = MIME_EXTENSION[(file.type || '').toLowerCase()] ?? '';
  if (byMime && accepted.has(byMime)) return byMime;
  return byName;
}

export function countWords(text: string): number {
  return text.trim().split(/\s+/).filter(Boolean).length;
}

function jpegName(name: string): string {
  return `${name.replace(/\.[A-Za-z0-9]+$/, '') || 'page'}.jpg`;
}

const REJECTED = 'is not accepted. Use a photo (JPG, PNG, HEIC or WEBP), a PDF, a Word file or a text file.';
const NO_TEXT = 'No text could be read on this page.';

/** The id of one assessment draft: sent with every page read and with the assessment, so the cost ledger ties them together. */
export function newDraftId(): string {
  return `d${newKey()}`;
}

/** What a finished read means for its card. A read that kept no words is a FAILED read with the server's reason, never "Read: 0 words". */
function readOutcome(result: WrReadFile): Pick<LetterCard, 'status' | 'read' | 'words' | 'error' | 'needsReread' | 'fallbackUsd'> {
  const words = result.words ?? countWords(result.text);
  if (words > 0) return { status: 'read', read: result, words, error: null, needsReread: false, fallbackUsd: null };
  return {
    status: 'failed',
    read: result,
    words: 0,
    error: result.reasonText || NO_TEXT,
    needsReread: false,
    fallbackUsd: result.fallbackAvailable ? (result.fallbackEstimateUsd ?? 0) : null,
  };
}

/** The pages of one upload (letter or case notes): adding, reordering, rotating, removing, reading and typing them. Reading is one server call per card, in
 *  order, so one failed page can be retried alone. Nothing is sent until the person presses Read. */
export function useLetterCards(kind: CardKind, limits: CardLimits, draftId: string) {
  const [cards, setCards] = useState<LetterCard[]>([]);
  const [preparing, setPreparing] = useState(false);
  const [reading, setReading] = useState(false);
  const [progress, setProgress] = useState<{ done: number; total: number } | null>(null);
  /** Counts every change to the set of pages, their order or their typed text, so the screen can tell the text no longer matches the pages. */
  const [changes, setChanges] = useState(0);
  const changesRef = useRef(0);
  const cardsRef = useRef<LetterCard[]>([]);
  const limitsRef = useRef(limits);
  const draftRef = useRef(draftId);
  const urlsRef = useRef<Set<string>>(new Set());
  /** False once the screen is gone, so a running read stops calling the paid server route and no new object URL is created. */
  const aliveRef = useRef(true);

  useEffect(() => {
    cardsRef.current = cards;
  }, [cards]);
  useEffect(() => {
    limitsRef.current = limits;
    draftRef.current = draftId;
  });
  useEffect(() => {
    aliveRef.current = true;
    const urls = urlsRef.current;
    return () => {
      aliveRef.current = false;
      urls.forEach((u) => URL.revokeObjectURL(u));
      urls.clear();
    };
  }, []);

  const bump = useCallback(() => {
    changesRef.current += 1;
    setChanges(changesRef.current);
  }, []);

  /** The change count as it stands now (the `changes` value of a render can be one step behind inside the same click). */
  const changeCount = useCallback(() => changesRef.current, []);

  const makeUrl = useCallback((file: File): string => {
    const url = URL.createObjectURL(file);
    urlsRef.current.add(url);
    return url;
  }, []);

  const dropUrl = useCallback((url: string | null) => {
    if (!url) return;
    URL.revokeObjectURL(url);
    urlsRef.current.delete(url);
  }, []);

  const patch = useCallback((id: string, file: File | null, changesToApply: Partial<LetterCard>) => {
    setCards((prev) => prev.map((c) => (c.id === id && (file === null || c.file === file) ? { ...c, ...changesToApply } : c)));
  }, []);

  /** Adds files in the order given. Returns the plain-English problems (a refused type, a file that is too large, the page limit). */
  const addFiles = useCallback(
    async (files: File[]): Promise<string[]> => {
      const problems: string[] = [];
      const { maxPages, maxBytes, formats } = limitsRef.current;
      const accepted = new Set(formats.map((f) => f.replace(/^\./, '').toLowerCase()));
      const maxMb = Math.round(maxBytes / (1024 * 1024));
      const base = cardsRef.current.length;
      const blank = { status: 'waiting' as const, words: 0, error: null, read: null, typedText: null, needsReread: false, fallbackUsd: null, spentUsd: 0 };
      let added = 0;
      setPreparing(true);
      try {
        for (const file of files) {
          if (!aliveRef.current) break;
          if (base + added >= maxPages) {
            problems.push(`Only ${maxPages} pages can be added at a time (a setting). The rest were not added.`);
            break;
          }
          const ext = extensionOf(file, accepted);
          if (!ext || !accepted.has(ext)) {
            problems.push(`${file.name} ${REJECTED}`);
            continue;
          }
          if (file.size === 0) {
            problems.push(`${file.name} is empty.`);
            continue;
          }
          let card: LetterCard | null = null;
          if (IMAGE_EXTENSIONS.has(ext)) {
            try {
              const [page] = await preparePaperFile(file);
              const jpeg = new File([page.blob], jpegName(file.name), { type: 'image/jpeg' });
              if (jpeg.size > maxBytes) {
                problems.push(`${file.name} is larger than ${maxMb} MB even after it was reduced.`);
                continue;
              }
              if (!aliveRef.current) break;
              card = {
                id: newKey(), file: jpeg, originalName: file.name, isImage: true, previewUrl: makeUrl(jpeg), canRotate: true,
                quality: page.quality, qualityMessage: page.qualityMessage, ...blank,
              };
            } catch (error) {
              if (error instanceof PaperImageError && error.code === 'heic_unsupported' && file.size <= maxBytes) {
                // The browser cannot decode this HEIC photo, so there is nothing to preview or rotate. The server still reads the original.
                card = {
                  id: newKey(), file, originalName: file.name, isImage: true, previewUrl: null, canRotate: false,
                  quality: 'ok', qualityMessage: null, ...blank,
                };
              } else {
                problems.push(`${file.name}: ${error instanceof Error ? error.message : 'the photo could not be opened.'}`);
                continue;
              }
            }
          } else {
            if (file.size > maxBytes) {
              problems.push(`${file.name} is larger than ${maxMb} MB (a setting).`);
              continue;
            }
            card = {
              id: newKey(), file, originalName: file.name, isImage: false, previewUrl: null, canRotate: false,
              quality: 'ok', qualityMessage: null, ...blank,
            };
          }

          if (!card) continue;
          added += 1;
          const next: LetterCard = card;
          setCards((prev) => [...prev, next]);
          bump();
        }
      } finally {
        setPreparing(false);
      }

      return problems;
    },
    [bump, makeUrl],
  );

  const moveTo = useCallback(
    (fromId: string, toId: string) => {
      setCards((prev) => {
        const from = prev.findIndex((c) => c.id === fromId);
        const to = prev.findIndex((c) => c.id === toId);
        if (from < 0 || to < 0 || from === to) return prev;
        const next = [...prev];
        const [moved] = next.splice(from, 1);
        next.splice(to, 0, moved);
        return next;
      });
      bump();
    },
    [bump],
  );

  const move = useCallback(
    (id: string, delta: -1 | 1) => {
      const list = cardsRef.current;
      const index = list.findIndex((c) => c.id === id);
      const target = list[index + delta];
      if (index >= 0 && target) moveTo(id, target.id);
    },
    [moveTo],
  );

  const remove = useCallback(
    (id: string) => {
      const card = cardsRef.current.find((c) => c.id === id);
      dropUrl(card?.previewUrl ?? null);
      setCards((prev) => prev.filter((c) => c.id !== id));
      bump();
    },
    [bump, dropUrl],
  );

  const clear = useCallback(() => {
    cardsRef.current.forEach((c) => dropUrl(c.previewUrl));
    setCards([]);
    bump();
  }, [bump, dropUrl]);

  /** Turns a photo. What was read from it no longer matches the picture, so the page is marked "needs reading again" (a typed page keeps its typed text).
   *  Reading it again is one more paid read. Returns a message when the photo could not be rotated. */
  const rotate = useCallback(
    async (id: string, degrees: 90 | -90 | 180): Promise<string | null> => {
      const card = cardsRef.current.find((c) => c.id === id);
      if (!card || !card.canRotate) return null;
      let page: PreparedPaperImage;
      try {
        page = await rotatePaperImage(card.file, degrees, card.file.name);
      } catch (error) {
        return error instanceof Error ? error.message : 'The photo could not be rotated.';
      }

      if (!aliveRef.current) return null;
      const rotated = new File([page.blob], card.file.name, { type: 'image/jpeg' });
      const url = makeUrl(rotated);
      const current = cardsRef.current.find((c) => c.id === id);
      if (!current) {
        dropUrl(url);
        return null;
      }

      dropUrl(card.previewUrl);
      const typed = current.typedText !== null;
      const wasRead = current.read !== null || current.needsReread;
      patch(id, null, {
        file: rotated, previewUrl: url, quality: page.quality, qualityMessage: page.qualityMessage,
        status: typed ? 'read' : 'waiting', words: typed ? current.words : 0, error: null, read: null, fallbackUsd: null, needsReread: !typed && wasRead,
      });
      bump();
      return null;
    },
    [bump, dropUrl, makeUrl, patch],
  );

  /** Uses text typed here as this page's text (free: nothing is sent or read). Empty text takes the typed text away again. */
  const typePage = useCallback(
    (id: string, text: string) => {
      const typed = text.trim();
      const next = cardsRef.current.map((c): LetterCard => {
        if (c.id !== id) return c;
        if (typed) return { ...c, typedText: typed, status: 'read', words: countWords(typed), error: null, needsReread: false, fallbackUsd: null };
        const back = c.read ? readOutcome(c.read) : { status: 'waiting' as const, read: null, words: 0, error: null, needsReread: false, fallbackUsd: null };
        return { ...c, typedText: null, ...back };
      });
      // The ref is set at once so a rebuild of the text in the same click sees the typed page.
      cardsRef.current = next;
      setCards(next);
      bump();
    },
    [bump],
  );

  /** Reads the pages that have no text yet (or the named ones, or every page when forced), one call each, in order. `secondReader` sends the named pages
   *  straight to the second reader (one more paid read each). Returns the cards as they stand. */
  const read = useCallback(
    async (opts: { ids?: string[]; force?: boolean; secondReader?: boolean } = {}): Promise<LetterCard[]> => {
      const snapshot = cardsRef.current;
      const todo = snapshot.filter((c) => (opts.ids ? opts.ids.includes(c.id) : opts.force ? c.typedText === null : c.status !== 'read'));
      const outcomes = new Map<string, Partial<LetterCard>>();
      if (todo.length > 0) {
        setReading(true);
        setProgress({ done: 0, total: todo.length });
        try {
          let done = 0;
          for (const card of todo) {
            // The screen was closed: stop here, so no more paid reads are made for text nobody will see.
            if (!aliveRef.current) break;
            patch(card.id, card.file, { status: 'reading', error: null });
            let outcome: Partial<LetterCard>;
            try {
              const result = await aiccWritingApi.readPage(card.file, kind, kind === 'letter' && card.isImage, {
                allowFallback: opts.secondReader === true,
                draftId: draftRef.current,
              });
              outcome = { ...readOutcome(result), typedText: null, spentUsd: card.spentUsd + (result.estimatedCostUsd ?? 0) };
            } catch (error) {
              outcome = { status: 'failed', read: null, words: 0, error: errorText(error), needsReread: false, fallbackUsd: null, typedText: null };
            }

            outcomes.set(card.id, outcome);
            patch(card.id, card.file, outcome);
            done += 1;
            setProgress({ done, total: todo.length });
          }
        } finally {
          setReading(false);
          setProgress(null);
        }
      }

      return snapshot.map((c) => {
        const outcome = outcomes.get(c.id);
        if (outcome) return { ...c, ...outcome };
        // Not reached because the screen was closed: the page still has no text.
        return todo.some((t) => t.id === c.id) ? { ...c, status: 'failed' as const, read: null, words: 0 } : c;
      });
    },
    [kind, patch],
  );

  /** An assessment was started: the reads so far belong to it (its cost line and its page records), so the next assessment starts counting from zero. */
  const settleCosts = useCallback(() => {
    const next = cardsRef.current.map((c) => (c.spentUsd === 0 ? c : { ...c, spentUsd: 0 }));
    cardsRef.current = next;
    setCards(next);
  }, []);

  return { cards, preparing, reading, progress, changes, changeCount, addFiles, move, moveTo, remove, clear, rotate, typePage, read, settleCosts };
}

export type LetterCardsApi = ReturnType<typeof useLetterCards>;

// ── What the pages say, once read ──────────────────────────────────────────

/** The text one page puts into the letter: what was typed here for it, else what was read. A page that failed or is not read has none. */
export function cardText(card: LetterCard): string {
  if (card.typedText !== null) return card.typedText.trim();
  return card.status === 'read' ? (card.read?.text ?? '').trim() : '';
}

/** The letter text: every page that has text, in page order, separated by a blank line. A page without text is NOT in it: `pagesWithoutText` names those
 *  pages, and the letter cannot be assessed until each is retried, typed or removed. */
export function composeLetterText(cards: LetterCard[]): string {
  return cards.map(cardText).filter(Boolean).join('\n\n');
}

/** The letter text as the readers returned it, without any page typed here. The report compares the assessed letter with it ("OCR words N -> confirmed M"),
 *  so a page typed in by hand shows as added words. */
export function composeMachineText(cards: LetterCard[]): string {
  return cards.map((c) => (c.read?.text ?? '').trim()).filter(Boolean).join('\n\n');
}

const CLOSING_LINE = /^\s*(?:yours\b|(?:with )?(?:kind|best|warm|warmest) regards\b|regards\b|sincerely\b)/im;

function clipWords(text: string, fromEnd: boolean): string {
  const words = text.trim().split(/\s+/).filter(Boolean);
  const part = fromEnd ? words.slice(-5) : words.slice(0, 5);
  return `${fromEnd && words.length > 5 ? '...' : ''}${part.join(' ')}${!fromEnd && words.length > 5 ? '...' : ''}`;
}

/** Reasons to look at a letter's photos again, by card id. Free: nothing is read or sent. The reader's own page checks (a large gap between lines, a wide line
 *  read as a word or two), and checks across pages: a page that stops mid-sentence while the next starts a new sentence, a last page with no closing line,
 *  and pages uploaded out of their printed page order. Case-note pages get none. */
export function completenessNotes(cards: LetterCard[]): Record<string, string[]> {
  const notes: Record<string, string[]> = {};
  const add = (id: string, note: string) => {
    if (!notes[id]) notes[id] = [];
    notes[id].push(note);
  };
  if (!cards.some((c) => c.read?.kind === 'letter')) return notes;

  for (const card of cards) {
    if (card.typedText !== null || card.status !== 'read' || !card.read) continue;
    const pages = card.read.pages;
    for (const page of pages) {
      for (const note of page.completeness ?? []) add(card.id, pages.length > 1 ? `Page ${page.page} of this file: ${note}` : note);
    }
  }

  const withText = cards.map((card, index) => ({ card, index, text: cardText(card) })).filter((x) => x.text.length > 0);
  for (let i = 0; i + 1 < withText.length; i++) {
    const here = withText[i];
    const next = withText[i + 1];
    const endsOpen = /[A-Za-z0-9,]$/.test(here.text);
    const startsNew = /^[A-Z]/.test(next.text) && !/^(?:I|Mr|Mrs|Ms|Miss|Dr)\b/.test(next.text);
    if (endsOpen && startsNew) {
      add(
        here.card.id,
        `This page stops mid-sentence ("${clipWords(here.text, true)}") but page ${next.index + 1} starts a new sentence ("${clipWords(next.text, false)}"). A line may be missing: check both photos.`,
      );
    }
  }

  const last = withText[withText.length - 1];
  if (last && !CLOSING_LINE.test(last.text)) {
    add(last.card.id, 'The last page has no closing line (for example "Yours sincerely"). If the letter has one, its last lines or a page may be missing.');
  }

  // The page number printed on each booklet page, in upload order: a smaller number after a larger one means the pages are out of order.
  let previous: number | null = null;
  for (const card of cards) {
    for (const page of card.read?.pages ?? []) {
      const printed = page.printedPage ?? null;
      if (printed === null) continue;
      if (previous !== null && printed < previous) {
        add(card.id, `This page is printed as page ${printed} but comes after printed page ${previous}. Check the page order (drag the cards).`);
      }
      previous = printed;
    }
  }

  return notes;
}

/** The page numbers (1 = the first card) that are on screen but have no text: a failed read, a page not read yet, or one that needs reading again. */
export function pagesWithoutText(cards: LetterCard[]): number[] {
  const pages: number[] = [];
  cards.forEach((card, index) => {
    if (!cardText(card)) pages.push(index + 1);
  });
  return pages;
}

/** True when any of the text came from a reader that can misread (a handwriting or OCR read), so the transcript must be checked against the pages. */
export function wasTranscribed(cards: LetterCard[]): boolean {
  return cards.some((c) => c.typedText === null && c.status === 'read' && (c.read?.pages ?? []).some((p) => p.source === 'vision' || p.source === 'ocr'));
}

/** What is kept about each page with the assessment: its number, the hash and size of the file, which reader answered and how, the words and uncertain marks,
 *  the cost of its reads (retries included), and whether its text was changed afterwards. The page image itself is never sent.
 *  `letterText` is the text being assessed and `edited` says it differs from the text built from the pages: a page counts as edited when its own text is no
 *  longer in the letter word for word. shortcut: a file with several pages (a PDF) is judged as one, so all its pages carry the same flag, and text added
 *  between two pages leaves every page unflagged (the letter's own "corrected by hand" flag still records it). */
export function pageMetas(cards: LetterCard[], letterText: string, edited: boolean): WrAssessPageMeta[] {
  const metas: WrAssessPageMeta[] = [];
  for (const card of cards) {
    const result = card.read;
    const own = cardText(card);
    const pageEdited = edited && own.length > 0 && !letterText.includes(own);
    if (card.typedText !== null) {
      metas.push({
        page: metas.length + 1, fileName: card.originalName, sha256: result?.sha256 ?? null, bytes: result?.bytes || card.file.size,
        source: 'typed', reason: result?.reason ?? null, words: countWords(card.typedText), uncertainCount: 0, costUsd: card.spentUsd, edited: pageEdited,
      });
      continue;
    }

    if (!result || card.status !== 'read') continue;
    // Only what this card cost since the last assessment is reported (an earlier assessment already carries the rest). Each page gets its own read's cost out
    // of that, and earlier reads of the card (a failed read, a retry, a read before the photo was turned) go on its first page, so nothing paid is dropped.
    const pagesCost = result.pages.reduce((sum, p) => sum + (p.estimatedCostUsd ?? 0), 0);
    let earlier = Math.max(0, card.spentUsd - pagesCost);
    let left = card.spentUsd - earlier;
    for (const page of result.pages) {
      const cost = Math.min(page.estimatedCostUsd ?? 0, Math.max(0, left));
      left -= cost;
      metas.push({
        page: metas.length + 1, fileName: card.originalName, sha256: page.sha256 ?? result.sha256 ?? null, bytes: page.bytes || result.bytes || card.file.size,
        source: page.source, reason: page.reason ?? null, words: page.words ?? countWords(page.text), uncertainCount: page.uncertain?.length ?? 0,
        costUsd: cost + earlier, edited: pageEdited,
      });
      earlier = 0;
    }
  }

  return metas;
}

/** The writing task and the case-note lines from every read case-notes file. A file with no split is treated as note lines only. */
export function composeNotes(cards: LetterCard[]): { taskText: string; notes: string } {
  const tasks: string[] = [];
  const lines: string[] = [];
  for (const card of cards) {
    if (card.typedText !== null) {
      lines.push(...card.typedText.split('\n').map((l) => l.trim()).filter(Boolean));
      continue;
    }

    const result = card.read;
    if (!result || card.status !== 'read') continue;
    if (result.split) {
      if (result.split.taskText.trim()) tasks.push(result.split.taskText.trim());
      lines.push(...result.split.noteLines.map((l) => l.trim()).filter(Boolean));
    } else {
      lines.push(...result.text.split('\n').map((l) => l.trim()).filter(Boolean));
    }
  }

  return { taskText: tasks.join('\n\n'), notes: lines.join('\n') };
}

export interface ReadSummary {
  files: string[];
  pages: number;
  removed: Array<{ line: string; family: string; reason: string }>;
  warnings: string[];
  signals: string[];
  failed: number;
  /** Places the reader could not settle ([?], struck-through text) across the pages that were read. */
  uncertain: number;
  /** What reading the pages on screen has cost since the last assessment was started (the ledger's page rate), retries and second reads included. A removed
   *  page and a call that failed without an answer are in the ledger, not here. */
  costUsd: number;
}

export function summariseReads(cards: LetterCard[]): ReadSummary {
  const summary: ReadSummary = {
    files: [], pages: 0, removed: [], warnings: [], signals: [], failed: cards.filter((c) => c.status === 'failed' && c.typedText === null).length, uncertain: 0,
    costUsd: 0,
  };
  for (const card of cards) {
    // Counted before the check below: a page turned after it was read has no read any more, but its read was paid.
    summary.costUsd += card.spentUsd;
    const result = card.read;
    if (!result) continue;
    summary.files.push(card.originalName);
    summary.pages += Math.max(1, result.pages.length);
    summary.removed.push(...result.removedBookletLines);
    for (const w of result.warnings) summary.warnings.push(`${card.originalName}: ${w}`);
    for (const page of result.pages) {
      if (page.legibility === 'poor') summary.warnings.push(`${card.originalName}, page ${page.page}: hard to read, so check this part of the text carefully.`);
      // A page inside a file that kept no words is named with its reason, even when other pages of the file were read.
      if ((page.words ?? 1) === 0 && card.status === 'read') summary.warnings.push(`${card.originalName}, page ${page.page}: no text was kept. ${page.reasonText ?? ''}`.trim());
      for (const w of page.warnings) summary.warnings.push(`${card.originalName}, page ${page.page}: ${w}`);
      if (card.status === 'read' && card.typedText === null) summary.uncertain += page.uncertain?.length ?? 0;
    }
    for (const s of result.injectionSignals) if (!summary.signals.includes(s)) summary.signals.push(s);
  }

  summary.warnings = Array.from(new Set(summary.warnings));
  return summary;
}
