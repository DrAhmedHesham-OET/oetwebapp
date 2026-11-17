'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { aiccWritingApi, type WrReadFile } from '@/lib/api/aicc-writing';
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
  status: CardStatus;
  words: number;
  error: string | null;
  read: WrReadFile | null;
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

/** The pages of one upload (letter or case notes): adding, reordering, rotating, removing and reading them. Reading is one server call per card, in order,
 *  so one failed page can be retried alone. Nothing is sent until the person presses Read. */
export function useLetterCards(kind: CardKind, limits: CardLimits) {
  const [cards, setCards] = useState<LetterCard[]>([]);
  const [preparing, setPreparing] = useState(false);
  const [reading, setReading] = useState(false);
  const [progress, setProgress] = useState<{ done: number; total: number } | null>(null);
  /** Counts every change to the set of pages or their order, so the screen can tell the text no longer matches the pages. */
  const [changes, setChanges] = useState(0);
  const cardsRef = useRef<LetterCard[]>([]);
  const limitsRef = useRef(limits);
  const urlsRef = useRef<Set<string>>(new Set());
  /** False once the screen is gone, so a running read stops calling the paid server route and no new object URL is created. */
  const aliveRef = useRef(true);

  useEffect(() => {
    cardsRef.current = cards;
  }, [cards]);
  useEffect(() => {
    limitsRef.current = limits;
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
                quality: page.quality, qualityMessage: page.qualityMessage, status: 'waiting', words: 0, error: null, read: null,
              };
            } catch (error) {
              if (error instanceof PaperImageError && error.code === 'heic_unsupported' && file.size <= maxBytes) {
                // The browser cannot decode this HEIC photo, so there is nothing to preview or rotate. The server still reads the original.
                card = {
                  id: newKey(), file, originalName: file.name, isImage: true, previewUrl: null, canRotate: false,
                  quality: 'ok', qualityMessage: null, status: 'waiting', words: 0, error: null, read: null,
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
              quality: 'ok', qualityMessage: null, status: 'waiting', words: 0, error: null, read: null,
            };
          }

          if (!card) continue;
          added += 1;
          const next: LetterCard = card;
          setCards((prev) => [...prev, next]);
          setChanges((n) => n + 1);
        }
      } finally {
        setPreparing(false);
      }

      return problems;
    },
    [makeUrl],
  );

  const moveTo = useCallback((fromId: string, toId: string) => {
    setCards((prev) => {
      const from = prev.findIndex((c) => c.id === fromId);
      const to = prev.findIndex((c) => c.id === toId);
      if (from < 0 || to < 0 || from === to) return prev;
      const next = [...prev];
      const [moved] = next.splice(from, 1);
      next.splice(to, 0, moved);
      return next;
    });
    setChanges((n) => n + 1);
  }, []);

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
      setChanges((n) => n + 1);
    },
    [dropUrl],
  );

  const clear = useCallback(() => {
    cardsRef.current.forEach((c) => dropUrl(c.previewUrl));
    setCards([]);
    setChanges((n) => n + 1);
  }, [dropUrl]);

  /** Rotates a photo and discards what was read from it. Returns a message when it could not be rotated. */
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
      if (!cardsRef.current.some((c) => c.id === id)) {
        dropUrl(url);
        return null;
      }

      dropUrl(card.previewUrl);
      patch(id, null, {
        file: rotated, previewUrl: url, quality: page.quality, qualityMessage: page.qualityMessage, status: 'waiting', words: 0, error: null, read: null,
      });
      setChanges((n) => n + 1);
      return null;
    },
    [dropUrl, makeUrl, patch],
  );

  /** Reads the pages that are not read yet (or the named ones, or every page when forced), one call each, in order. Returns the cards as they stand. */
  const read = useCallback(
    async (opts: { ids?: string[]; force?: boolean } = {}): Promise<LetterCard[]> => {
      const snapshot = cardsRef.current;
      const todo = snapshot.filter((c) => (opts.ids ? opts.ids.includes(c.id) : opts.force ? true : c.status !== 'read'));
      const results = new Map<string, WrReadFile>();
      if (todo.length > 0) {
        setReading(true);
        setProgress({ done: 0, total: todo.length });
        try {
          let done = 0;
          for (const card of todo) {
            // The screen was closed: stop here, so no more paid reads are made for text nobody will see.
            if (!aliveRef.current) break;
            patch(card.id, card.file, { status: 'reading', error: null });
            try {
              const result = await aiccWritingApi.readPage(card.file, kind, kind === 'letter' && card.isImage);
              results.set(card.id, result);
              patch(card.id, card.file, { status: 'read', read: result, words: countWords(result.text), error: null });
            } catch (error) {
              patch(card.id, card.file, { status: 'failed', read: null, words: 0, error: errorText(error) });
            }

            done += 1;
            setProgress({ done, total: todo.length });
          }
        } finally {
          setReading(false);
          setProgress(null);
        }
      }

      return snapshot.map((c) => {
        const result = results.get(c.id);
        if (result) return { ...c, status: 'read' as const, read: result, words: countWords(result.text), error: null };
        return todo.some((t) => t.id === c.id) ? { ...c, status: 'failed' as const, read: null, words: 0 } : c;
      });
    },
    [kind, patch],
  );

  return { cards, preparing, reading, progress, changes, addFiles, move, moveTo, remove, clear, rotate, read };
}

export type LetterCardsApi = ReturnType<typeof useLetterCards>;

// ── What the pages say, once read ──────────────────────────────────────────

/** The letter text: every read page, in page order, separated by a blank line. A page that is not read is left out. */
export function composeLetterText(cards: LetterCard[]): string {
  return cards
    .filter((c) => c.read)
    .map((c) => (c.read?.text ?? '').trim())
    .filter(Boolean)
    .join('\n\n');
}

/** The writing task and the case-note lines from every read case-notes file. A file with no split is treated as note lines only. */
export function composeNotes(cards: LetterCard[]): { taskText: string; notes: string } {
  const tasks: string[] = [];
  const lines: string[] = [];
  for (const card of cards) {
    const result = card.read;
    if (!result) continue;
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
}

export function summariseReads(cards: LetterCard[]): ReadSummary {
  const summary: ReadSummary = { files: [], pages: 0, removed: [], warnings: [], signals: [], failed: cards.filter((c) => c.status === 'failed').length };
  for (const card of cards) {
    const result = card.read;
    if (!result) continue;
    summary.files.push(card.originalName);
    summary.pages += Math.max(1, result.pages.length);
    summary.removed.push(...result.removedBookletLines);
    for (const w of result.warnings) summary.warnings.push(`${card.originalName}: ${w}`);
    for (const page of result.pages) {
      if (page.legibility === 'poor') summary.warnings.push(`${card.originalName}, page ${page.page}: hard to read, so check this part of the text carefully.`);
      for (const w of page.warnings) summary.warnings.push(`${card.originalName}, page ${page.page}: ${w}`);
    }
    for (const s of result.injectionSignals) if (!summary.signals.includes(s)) summary.signals.push(s);
  }

  summary.warnings = Array.from(new Set(summary.warnings));
  return summary;
}
