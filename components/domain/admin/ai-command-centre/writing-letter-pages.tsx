'use client';

import { Camera, ChevronLeft, ChevronRight, Eye, FileText, ImageOff, RotateCcw, RotateCw, Trash2, Upload } from 'lucide-react';
import { useMemo, useRef, useState, type ChangeEvent, type ReactNode } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/admin/ui/dialog';
import type { WrReadPage } from '@/lib/api/aicc-writing';
import { Notice, fieldClass, usd } from './shared';
import { acceptAttribute, cardText, completenessNotes, type LetterCard, type LetterCardsApi, type ReadSummary } from './writing-letter-cards';
import { Field } from './writing-ui';

/** ids = only these pages (an empty list reads nothing and only rebuilds the text). secondReader = send them to the second reader (one more paid read each). */
export type ReadOptions = { ids?: string[]; force?: boolean; secondReader?: boolean };

interface Props {
  heading: string;
  hint: string;
  uploadLabel: string;
  readLabel: string;
  state: LetterCardsApi;
  /** Accepted extensions (from the server's setting). */
  formats: string[];
  /** No Content Editor role, or something else is running. */
  disabled: boolean;
  /** The pages were changed after the text was read from them. */
  stale: boolean;
  /** The estimated cost of one paid page read, shown before each paid click. Null while it is not known. */
  readEstimateUsd: number | null;
  onProblems: (problems: string[]) => void;
  onRead: (opts?: ReadOptions) => void;
}

const NO_TEXT = 'No text could be read on this page.';

function about(value: number | null): string {
  return value !== null && value > 0 ? ` (about ${usd(value)})` : '';
}

/** A photo or a PDF can need a paid reader. A Word or text file is read straight from the file, which is free. */
function paidRead(card: LetterCard): boolean {
  return card.isImage || /\.pdf$/i.test(card.file.name);
}

function StatusChip({ card }: { card: LetterCard }) {
  if (card.status === 'reading') return <Badge variant="info" size="sm">Reading...</Badge>;
  if (card.typedText !== null) return <Badge variant="info" size="sm">Typed: {card.words} words</Badge>;
  if (card.status === 'read') return <Badge variant="success" size="sm">Read: {card.words} words</Badge>;
  if (card.status === 'failed') return <Badge variant="danger" size="sm">Failed: no text</Badge>;
  if (card.needsReread) return <Badge variant="warning" size="sm">Needs reading again</Badge>;
  return <Badge variant="muted" size="sm">Waiting</Badge>;
}

function uncertainCount(card: LetterCard): number {
  if (card.typedText !== null || card.status !== 'read' || !card.read) return 0;
  return card.read.pages.reduce((n, p) => n + (p.uncertain?.length ?? 0), 0);
}

function formatSize(bytes: number): string {
  return bytes >= 1024 * 1024 ? `${(bytes / (1024 * 1024)).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;
}

/** A page's text with the places the reader could not settle highlighted. A mark that does not match the text is left out rather than put in the wrong place. */
function MarkedText({ page }: { page: WrReadPage }) {
  const parts: ReactNode[] = [];
  let at = 0;
  for (const span of page.uncertain ?? []) {
    if (span.start < at || page.text.slice(span.start, span.start + span.length) !== span.text) continue;
    parts.push(page.text.slice(at, span.start));
    parts.push(
      <mark key={span.start} className="rounded bg-amber-200 px-0.5 text-amber-950" title="The reader could not settle this. Check it against the page.">
        {span.text}
      </mark>,
    );
    at = span.start + span.length;
  }

  parts.push(page.text.slice(at));
  return <p className="whitespace-pre-wrap text-sm text-admin-fg-default">{parts}</p>;
}

/** What one page says: the typed text, the read text with its uncertain places marked, or why it has no text. */
function PageTranscript({ card }: { card: LetterCard }) {
  if (card.typedText !== null) {
    return (
      <div className="space-y-1">
        <p className="text-xs text-admin-fg-muted">Typed here ({card.words} words). This is the text used for the page.</p>
        <p className="whitespace-pre-wrap text-sm text-admin-fg-default">{card.typedText}</p>
      </div>
    );
  }

  if (card.status === 'failed') {
    const removed = card.read?.removedBookletLines ?? [];
    return (
      <div className="space-y-2">
        <p className="text-sm text-red-700 dark:text-red-300">{card.error ?? NO_TEXT} This page is not in the text.</p>
        {removed.length > 0 ? (
          <details className="rounded-admin-lg border border-admin-border p-2 text-xs">
            <summary className="cursor-pointer">
              {removed.length} line{removed.length === 1 ? '' : 's'} the reader took as printed answer-booklet text
            </summary>
            <ul className="mt-1 list-disc space-y-0.5 pl-5">
              {removed.map((r, i) => (
                <li key={`${r.family}-${i}`}>{r.line}</li>
              ))}
            </ul>
          </details>
        ) : null}
      </div>
    );
  }

  if (card.status !== 'read' || !card.read) {
    return <p className="text-sm text-admin-fg-muted">{card.needsReread ? 'The photo was turned after it was read, so it needs reading again.' : 'This page has not been read yet.'}</p>;
  }

  const pages = card.read.pages;
  const marks = uncertainCount(card);
  return (
    <div className="space-y-2">
      <p className="text-xs text-admin-fg-muted">
        {card.words} words read.{' '}
        {marks > 0 ? `${marks} highlighted place${marks === 1 ? '' : 's'} could not be settled by the reader: compare each with the page.` : 'Nothing was marked as uncertain, but still compare it with the page.'}
      </p>
      <div className="max-h-[55vh] space-y-3 overflow-y-auto">
        {pages.map((page) => (
          <div key={page.page} className="space-y-1">
            {pages.length > 1 ? <p className="text-xs font-medium text-admin-fg-muted">Page {page.page} of this file</p> : null}
            {page.text ? <MarkedText page={page} /> : <p className="text-xs text-admin-fg-muted">No text was kept on this page. {page.reasonText}</p>}
          </div>
        ))}
      </div>
    </div>
  );
}

interface PageCardProps {
  card: LetterCard;
  index: number;
  total: number;
  locked: boolean;
  dragging: boolean;
  state: LetterCardsApi;
  readEstimateUsd: number | null;
  /** Reasons to look at this page's photo again (possible skipped or truncated lines, a page that stops mid-sentence, the page order). */
  checks: string[];
  onPreview: (id: string) => void;
  onType: (id: string) => void;
  onProblems: (problems: string[]) => void;
  onRetry: (id: string) => void;
  onSecondReader: (id: string) => void;
  onDragStart: (id: string) => void;
  onDrop: (id: string) => void;
  onDragEnd: () => void;
}

function PageCard({ card, index, total, locked, dragging, state, readEstimateUsd, checks, onPreview, onType, onProblems, onRetry, onSecondReader, onDragStart, onDrop, onDragEnd }: PageCardProps) {
  const number = index + 1;
  const estimate = paidRead(card) ? readEstimateUsd : null;
  const marks = uncertainCount(card);
  const readOnce = card.status === 'read' && card.typedText === null;

  async function rotate(degrees: 90 | -90) {
    // Turning a photo that was read throws that read away: say so, and what reading it again costs, before it happens.
    if (readOnce && !window.confirm(`Turning the photo discards what was read from it, so page ${number} must be read again${about(estimate)}. Continue?`)) return;
    const problem = await state.rotate(card.id, degrees);
    if (problem) onProblems([problem]);
  }

  return (
    <li
      draggable={!locked}
      onDragStart={(e) => {
        // Firefox starts no drag unless some data is set on the drag event.
        e.dataTransfer.setData('text/plain', card.id);
        e.dataTransfer.effectAllowed = 'move';
        onDragStart(card.id);
      }}
      onDragOver={(e) => e.preventDefault()}
      onDrop={(e) => {
        e.preventDefault();
        onDrop(card.id);
      }}
      onDragEnd={() => onDragEnd()}
      className={`space-y-2 rounded-admin-lg border p-2 ${card.status === 'failed' ? 'border-red-400 dark:border-red-700' : 'border-admin-border'} ${dragging ? 'opacity-50' : ''}`}
    >
      <div className="relative flex h-36 items-center justify-center overflow-hidden rounded-admin-lg bg-admin-bg-muted/40">
        <span className="absolute left-1 top-1 z-10 rounded-full border border-admin-border bg-admin-bg-surface px-1.5 text-xs font-medium text-admin-fg-default">Page {number}</span>
        {card.previewUrl ? (
          // A blob URL of the person's own photo: next/image cannot optimise it.
          // eslint-disable-next-line @next/next/no-img-element
          <img src={card.previewUrl} alt={`Page ${number} of ${total}: ${card.originalName}`} className="max-h-full max-w-full object-contain" draggable={false} />
        ) : card.isImage ? (
          <div className="flex flex-col items-center gap-1 px-2 text-center text-xs text-admin-fg-muted">
            <ImageOff className="h-6 w-6" aria-hidden="true" />
            This browser cannot show a preview of a HEIC photo. It will still be read.
          </div>
        ) : (
          <div className="flex flex-col items-center gap-1 px-2 text-center text-xs text-admin-fg-muted">
            <FileText className="h-8 w-8" aria-hidden="true" />
            Document
          </div>
        )}
      </div>
      <div className="space-y-1 text-xs">
        <p className="truncate font-medium text-admin-fg-default" title={card.originalName}>
          {card.originalName}
        </p>
        <p className="text-admin-fg-muted">
          {formatSize(card.file.size)}
          {/* Every read of this page since the last assessment was started, so a retried page shows what all its reads cost, not only the last one. */}
          {card.spentUsd > 0
            ? ` - reading it cost ${usd(card.spentUsd)}${card.read && card.spentUsd > card.read.estimatedCostUsd + 0.000001 ? ' (retries included)' : ''}`
            : ''}
        </p>
        <div className="flex flex-wrap items-center gap-1">
          <StatusChip card={card} />
          {marks > 0 ? <Badge variant="warning" size="sm">{marks} to check</Badge> : null}
          {card.quality === 'warn' ? <Badge variant="warning" size="sm">Check photo</Badge> : null}
          {card.quality === 'retake' ? <Badge variant="danger" size="sm">Consider retaking</Badge> : null}
        </div>
        {card.qualityMessage && card.quality !== 'ok' ? <p className="text-admin-fg-muted">{card.qualityMessage}</p> : null}
        {checks.length > 0 ? (
          <ul className="list-disc space-y-0.5 pl-4 text-amber-700 dark:text-amber-300" aria-label={`Page ${number}: possible missing text`}>
            {checks.map((c) => (
              <li key={c}>{c}</li>
            ))}
          </ul>
        ) : null}
        {card.status === 'failed' ? (
          <div className="space-y-1">
            <p className="text-red-700 dark:text-red-300">{card.error ?? NO_TEXT} This page is not in the text.</p>
            <div className="flex flex-col gap-1">
              <Button size="sm" variant="outline" className="h-auto whitespace-normal py-1" disabled={locked} onClick={() => onRetry(card.id)}>
                Retry{about(estimate)}
              </Button>
              {card.fallbackUsd !== null ? (
                <Button size="sm" variant="outline" className="h-auto whitespace-normal py-1" disabled={locked} onClick={() => onSecondReader(card.id)}>
                  Try the second reader{about(card.fallbackUsd)}
                </Button>
              ) : null}
              <Button size="sm" variant="ghost" className="h-auto whitespace-normal py-1" disabled={locked} onClick={() => onType(card.id)}>
                Type this page instead (free)
              </Button>
            </div>
          </div>
        ) : null}
        {card.needsReread && card.status === 'waiting' ? (
          <div className="space-y-1">
            <p className="text-amber-700 dark:text-amber-300">The photo was turned after it was read, so the page has no text now. Reading it again is one more paid read{about(estimate)}.</p>
            <div className="flex flex-col gap-1">
              <Button size="sm" variant="outline" className="h-auto whitespace-normal py-1" disabled={locked} onClick={() => onRetry(card.id)}>
                Read again{about(estimate)}
              </Button>
              <Button size="sm" variant="ghost" className="h-auto whitespace-normal py-1" disabled={locked} onClick={() => onType(card.id)}>
                Type this page instead (free)
              </Button>
            </div>
          </div>
        ) : null}
      </div>
      <div className="grid grid-cols-3 gap-1">
        <Button size="sm" variant="ghost" aria-label={`Move page ${number} earlier`} title="Move earlier" disabled={locked || index === 0} onClick={() => state.move(card.id, -1)}>
          <ChevronLeft className="h-4 w-4" aria-hidden="true" />
        </Button>
        <Button size="sm" variant="ghost" aria-label={`Move page ${number} later`} title="Move later" disabled={locked || index === total - 1} onClick={() => state.move(card.id, 1)}>
          <ChevronRight className="h-4 w-4" aria-hidden="true" />
        </Button>
        <Button size="sm" variant="ghost" aria-label={`Remove page ${number}`} title="Remove" disabled={locked} onClick={() => state.remove(card.id)}>
          <Trash2 className="h-4 w-4" aria-hidden="true" />
        </Button>
        <Button size="sm" variant="ghost" aria-label={`Rotate page ${number} left`} title="Rotate left" disabled={locked || !card.canRotate} onClick={() => void rotate(-90)}>
          <RotateCcw className="h-4 w-4" aria-hidden="true" />
        </Button>
        <Button size="sm" variant="ghost" aria-label={`Rotate page ${number} right`} title="Rotate right" disabled={locked || !card.canRotate} onClick={() => void rotate(90)}>
          <RotateCw className="h-4 w-4" aria-hidden="true" />
        </Button>
        <Button
          size="sm"
          variant="ghost"
          aria-label={`Check page ${number}: the page beside its text`}
          title="Check the page beside its text"
          disabled={!card.previewUrl && !card.read && card.typedText === null}
          onClick={() => onPreview(card.id)}
        >
          <Eye className="h-4 w-4" aria-hidden="true" />
        </Button>
      </div>
    </li>
  );
}

/** One upload area: big upload buttons, the page cards (thumbnail, order, rotate, check, remove) and the Read button with a progress bar. Pages are read
 *  only when the person presses Read, so they can be put in order and turned the right way up first. A page that kept no words is a failed page with its
 *  reason and three ways on: retry, the second reader, or typing it. Works on a phone: buttons are full width and the cards sit two to a row. */
export default function LetterPages({ heading, hint, uploadLabel, readLabel, state, formats, disabled, stale, readEstimateUsd, onProblems, onRead }: Props) {
  const fileInput = useRef<HTMLInputElement>(null);
  const cameraInput = useRef<HTMLInputElement>(null);
  const [previewId, setPreviewId] = useState<string | null>(null);
  /** The text being typed for the open page; null while the dialog only shows the page. */
  const [typing, setTyping] = useState<string | null>(null);
  const [dragId, setDragId] = useState<string | null>(null);
  const { cards, preparing, reading, progress } = state;
  const locked = disabled || reading || preparing;
  const pending = cards.filter((c) => c.status !== 'read').length;
  const paidPending = cards.filter((c) => c.status !== 'read' && paidRead(c)).length;
  const previewIndex = cards.findIndex((c) => c.id === previewId);
  const preview = previewIndex >= 0 ? cards[previewIndex] : null;
  const checks = useMemo(() => completenessNotes(cards), [cards]);

  async function pick(e: ChangeEvent<HTMLInputElement>) {
    const files = Array.from(e.target.files ?? []);
    e.target.value = '';
    if (files.length === 0) return;
    onProblems(await state.addFiles(files));
  }

  function closeCheck() {
    setPreviewId(null);
    setTyping(null);
  }

  function openType(id: string) {
    const card = cards.find((c) => c.id === id);
    setPreviewId(id);
    setTyping(card ? cardText(card) : '');
  }

  /** Typing is free: nothing is sent. The empty read rebuilds the text box from the pages as they now stand. */
  function applyTyped(id: string, text: string) {
    state.typePage(id, text);
    setTyping(null);
    onRead({ ids: [] });
  }

  return (
    <section aria-label={heading} className="space-y-3 rounded-admin-lg border border-admin-border p-3">
      <div>
        <h3 className="text-sm font-semibold text-admin-fg-default">{heading}</h3>
        <p className="text-xs text-admin-fg-muted">{hint}</p>
      </div>

      <div className="flex flex-col gap-2 sm:flex-row sm:flex-wrap">
        <Button size="lg" className="h-auto min-h-11 w-full whitespace-normal py-2 sm:w-auto" disabled={locked} startIcon={<Upload className="h-4 w-4" aria-hidden="true" />} onClick={() => fileInput.current?.click()}>
          {uploadLabel}
        </Button>
        <Button size="lg" variant="outline" className="h-auto min-h-11 w-full whitespace-normal py-2 sm:w-auto" disabled={locked} startIcon={<Camera className="h-4 w-4" aria-hidden="true" />} onClick={() => cameraInput.current?.click()}>
          Take photo
        </Button>
      </div>
      <input ref={fileInput} type="file" className="sr-only" tabIndex={-1} aria-hidden="true" multiple accept={acceptAttribute(formats)} onChange={(e) => void pick(e)} />
      <input ref={cameraInput} type="file" className="sr-only" tabIndex={-1} aria-hidden="true" accept="image/*" capture="environment" onChange={(e) => void pick(e)} />
      {preparing ? (
        <p className="text-xs text-admin-fg-muted" role="status">
          Preparing the photos...
        </p>
      ) : null}

      {cards.length > 0 ? (
        <>
          <ol className="grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-4" aria-label={`${heading}: pages in reading order`}>
            {cards.map((card, index) => (
              <PageCard
                key={card.id}
                card={card}
                index={index}
                total={cards.length}
                locked={locked}
                dragging={dragId === card.id}
                state={state}
                readEstimateUsd={readEstimateUsd}
                checks={checks[card.id] ?? []}
                onPreview={setPreviewId}
                onType={openType}
                onProblems={onProblems}
                onRetry={(id) => onRead({ ids: [id] })}
                onSecondReader={(id) => onRead({ ids: [id], secondReader: true })}
                onDragStart={setDragId}
                onDragEnd={() => setDragId(null)}
                onDrop={(targetId) => {
                  if (dragId && dragId !== targetId) state.moveTo(dragId, targetId);
                  setDragId(null);
                }}
              />
            ))}
          </ol>
          <p className="text-xs text-admin-fg-muted">
            {cards.length} page{cards.length === 1 ? '' : 's'}. Put them in reading order (drag a card, or use the arrows) and turn any sideways photo before you read. The eye button shows a page beside its text.
          </p>
        </>
      ) : (
        <p className="text-xs text-admin-fg-muted">No pages yet. Choose several photos at once; they are read one page at a time.</p>
      )}

      <div className="space-y-2">
        <div className="flex flex-col gap-2 sm:flex-row sm:flex-wrap sm:items-center">
          <Button size="lg" variant="secondary" className="h-auto min-h-11 w-full whitespace-normal py-2 sm:w-auto" disabled={locked || cards.length === 0} loading={reading} onClick={() => onRead()}>
            {readLabel}
            {pending > 0 && cards.length > 0 ? ` (${pending} page${pending === 1 ? '' : 's'} to read${readEstimateUsd !== null && paidPending > 0 ? `, about ${usd(readEstimateUsd * paidPending)}` : ''})` : ''}
          </Button>
          {cards.length > 0 && cards.some((c) => c.status === 'read' && c.typedText === null) ? (
            <Button
              size="sm"
              variant="ghost"
              disabled={locked}
              onClick={() => {
                if (window.confirm(`Every page that was not typed is read again. Each photo or scanned page is one more paid read${about(readEstimateUsd)}. Continue?`)) onRead({ force: true });
              }}
            >
              Read every page again
            </Button>
          ) : null}
          {cards.length > 0 ? (
            <Button size="sm" variant="ghost" disabled={locked} onClick={() => state.clear()}>
              Remove all pages
            </Button>
          ) : null}
        </div>
        {readEstimateUsd !== null && cards.length > 0 ? (
          <p className="text-xs text-admin-fg-muted">
            Reading a photo or a scanned page is a paid read: about {usd(readEstimateUsd)} a page. Word and text files, and pages you type, are free. What each read cost is shown on its page afterwards.
          </p>
        ) : null}
        {progress ? (
          <>
            <div
              role="progressbar"
              aria-label="Reading the pages"
              aria-valuemin={0}
              aria-valuemax={progress.total}
              aria-valuenow={progress.done}
              className="h-2 w-full overflow-hidden rounded-full bg-admin-bg-muted/60"
            >
              <div className="h-full bg-[var(--admin-primary)]" style={{ width: `${Math.round((progress.done / progress.total) * 100)}%` }} />
            </div>
            <p className="text-xs text-admin-fg-muted" role="status">
              Reading page {Math.min(progress.done + 1, progress.total)} of {progress.total}. A handwritten page can take a minute.
            </p>
          </>
        ) : null}
        {stale && cards.length > 0 ? (
          <p className="text-xs text-amber-700 dark:text-amber-300">
            The pages were changed after the text was read. Press &quot;{readLabel}&quot; to rebuild the text in the new order (pages already read are not read again).
          </p>
        ) : null}
      </div>

      {preview ? (
        <Dialog open onOpenChange={(open) => { if (!open) closeCheck(); }}>
          <DialogContent size="xl">
            <DialogHeader>
              <DialogTitle>
                Page {previewIndex + 1}: {preview.originalName}
              </DialogTitle>
              <DialogDescription>
                Check the text against the page: the photo is the right way up, every line is in view, and each highlighted place says what the page says. Close it with the button or the Escape key.
              </DialogDescription>
            </DialogHeader>
            <div className={preview.previewUrl ? 'grid gap-3 md:grid-cols-2' : ''}>
              {preview.previewUrl ? (
                // eslint-disable-next-line @next/next/no-img-element
                <img src={preview.previewUrl} alt={`Page ${previewIndex + 1} of ${cards.length}, larger view`} className="mx-auto max-h-[70vh] max-w-full object-contain" />
              ) : null}
              <div className="space-y-2">
                {typing !== null ? (
                  <>
                    <Field label={`Type what page ${previewIndex + 1} says`} hint="Free: nothing is sent or read. This text is used for the page in place of any read.">
                      <textarea className={fieldClass} rows={14} value={typing} onChange={(e) => setTyping(e.target.value)} />
                    </Field>
                    <div className="flex flex-wrap gap-2">
                      <Button size="sm" disabled={locked || !typing.trim()} onClick={() => applyTyped(preview.id, typing)}>
                        Use this text
                      </Button>
                      {preview.typedText !== null ? (
                        <Button size="sm" variant="outline" disabled={locked} onClick={() => applyTyped(preview.id, '')}>
                          Remove the typed text
                        </Button>
                      ) : null}
                      <Button size="sm" variant="ghost" onClick={() => setTyping(null)}>
                        Cancel
                      </Button>
                    </div>
                  </>
                ) : (
                  <>
                    <PageTranscript card={preview} />
                    <Button size="sm" variant="outline" disabled={locked} onClick={() => setTyping(cardText(preview))}>
                      {preview.typedText !== null ? 'Change the typed text' : cardText(preview) ? 'Correct this page by typing (free)' : 'Type this page instead (free)'}
                    </Button>
                  </>
                )}
              </div>
            </div>
          </DialogContent>
        </Dialog>
      ) : null}
    </section>
  );
}

/** What the reading found: pages with no text, places to check, printed booklet lines that were removed, warnings, and instruction-like wording (kept as
 *  data, never obeyed). */
export function ReadNotices({ summary }: { summary: ReadSummary }) {
  if (summary.files.length === 0 && summary.failed === 0) return null;
  return (
    <div className="space-y-2 text-xs">
      {summary.failed > 0 ? (
        <Notice tone="error">
          {summary.failed} page{summary.failed === 1 ? ' has' : 's have'} no text and {summary.failed === 1 ? 'is' : 'are'} not in the text. On the page above: retry it, try the second reader when it is offered, type the page, or
          remove it.
        </Notice>
      ) : null}
      {summary.uncertain > 0 ? (
        <Notice tone="info">
          {summary.uncertain} place{summary.uncertain === 1 ? '' : 's'} could not be settled by the reader and {summary.uncertain === 1 ? 'is' : 'are'} marked [?] or [crossed out] in the text. The eye button on a page shows each one
          highlighted beside the page. A finding that rests on such a place is reported as &quot;verify against the handwriting&quot;, not as the candidate&apos;s error.
        </Notice>
      ) : null}
      {summary.costUsd > 0 ? (
        <p className="text-admin-fg-muted">
          Reading these pages has cost {usd(summary.costUsd)} since the last assessment was started, retries and second reads included. Each assessment&apos;s cost
          line counts the reads made for it, and the cost ledger has every read.
        </p>
      ) : null}
      {summary.removed.length > 0 ? (
        <details className="rounded-admin-lg border border-admin-border p-2">
          <summary className="cursor-pointer">
            {summary.removed.length} printed answer-booklet line{summary.removed.length === 1 ? ' was' : 's were'} recognised and removed, so {summary.removed.length === 1 ? 'it is' : 'they are'} not assessed as the
            candidate&apos;s writing
          </summary>
          <ul className="mt-1 list-disc space-y-0.5 pl-5">
            {summary.removed.map((r, i) => (
              <li key={`${r.family}-${i}`}>
                {r.line} <span className="text-admin-fg-muted">({r.reason})</span>
              </li>
            ))}
          </ul>
        </details>
      ) : null}
      {summary.warnings.length > 0 ? (
        <ul className="list-disc space-y-0.5 pl-5 text-admin-fg-muted">
          {summary.warnings.map((w) => (
            <li key={w}>{w}</li>
          ))}
        </ul>
      ) : null}
      {summary.signals.length > 0 ? <p className="text-admin-fg-muted">Some wording looks like an instruction. It is treated as the candidate&apos;s text, never obeyed.</p> : null}
    </div>
  );
}
