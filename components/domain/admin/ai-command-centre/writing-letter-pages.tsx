'use client';

import { Camera, ChevronLeft, ChevronRight, Eye, FileText, ImageOff, RotateCcw, RotateCw, Trash2, Upload } from 'lucide-react';
import { useRef, useState, type ChangeEvent } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/admin/ui/dialog';
import { Notice } from './shared';
import { acceptAttribute, type LetterCard, type LetterCardsApi, type ReadSummary } from './writing-letter-cards';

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
  onProblems: (problems: string[]) => void;
  onRead: (opts?: { ids?: string[]; force?: boolean }) => void;
}

function StatusChip({ card }: { card: LetterCard }) {
  if (card.status === 'reading') return <Badge variant="info" size="sm">Reading...</Badge>;
  if (card.status === 'read') return <Badge variant="success" size="sm">Read: {card.words} words</Badge>;
  if (card.status === 'failed') return <Badge variant="danger" size="sm">Failed</Badge>;
  return <Badge variant="muted" size="sm">Waiting</Badge>;
}

function formatSize(bytes: number): string {
  return bytes >= 1024 * 1024 ? `${(bytes / (1024 * 1024)).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;
}

interface PageCardProps {
  card: LetterCard;
  index: number;
  total: number;
  locked: boolean;
  dragging: boolean;
  state: LetterCardsApi;
  onPreview: (id: string) => void;
  onProblems: (problems: string[]) => void;
  onRetry: (id: string) => void;
  onDragStart: (id: string) => void;
  onDrop: (id: string) => void;
  onDragEnd: () => void;
}

function PageCard({ card, index, total, locked, dragging, state, onPreview, onProblems, onRetry, onDragStart, onDrop, onDragEnd }: PageCardProps) {
  const number = index + 1;

  async function rotate(degrees: 90 | -90) {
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
      className={`space-y-2 rounded-admin-lg border border-admin-border p-2 ${dragging ? 'opacity-50' : ''}`}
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
        <p className="text-admin-fg-muted">{formatSize(card.file.size)}</p>
        <div className="flex flex-wrap items-center gap-1">
          <StatusChip card={card} />
          {card.quality === 'warn' ? <Badge variant="warning" size="sm">Check photo</Badge> : null}
          {card.quality === 'retake' ? <Badge variant="danger" size="sm">Consider retaking</Badge> : null}
        </div>
        {card.qualityMessage && card.quality !== 'ok' ? <p className="text-admin-fg-muted">{card.qualityMessage}</p> : null}
        {card.status === 'failed' && card.error ? (
          <div className="space-y-1">
            <p className="text-red-700 dark:text-red-300">{card.error}</p>
            <Button size="sm" variant="outline" disabled={locked} onClick={() => onRetry(card.id)}>
              Retry this page
            </Button>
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
        <Button size="sm" variant="ghost" aria-label={`Preview page ${number}`} title="Preview" disabled={!card.previewUrl} onClick={() => onPreview(card.id)}>
          <Eye className="h-4 w-4" aria-hidden="true" />
        </Button>
      </div>
    </li>
  );
}

/** One upload area: big upload buttons, the page cards (thumbnail, order, rotate, preview, remove) and the Read button with a progress bar. Pages are read
 *  only when the person presses Read, so they can be put in order and turned the right way up first. Works on a phone: buttons are full width and the
 *  cards sit two to a row. */
export default function LetterPages({ heading, hint, uploadLabel, readLabel, state, formats, disabled, stale, onProblems, onRead }: Props) {
  const fileInput = useRef<HTMLInputElement>(null);
  const cameraInput = useRef<HTMLInputElement>(null);
  const [previewId, setPreviewId] = useState<string | null>(null);
  const [dragId, setDragId] = useState<string | null>(null);
  const { cards, preparing, reading, progress } = state;
  const locked = disabled || reading || preparing;
  const pending = cards.filter((c) => c.status !== 'read').length;
  const previewIndex = cards.findIndex((c) => c.id === previewId);
  const preview = previewIndex >= 0 ? cards[previewIndex] : null;

  async function pick(e: ChangeEvent<HTMLInputElement>) {
    const files = Array.from(e.target.files ?? []);
    e.target.value = '';
    if (files.length === 0) return;
    onProblems(await state.addFiles(files));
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
                onPreview={setPreviewId}
                onProblems={onProblems}
                onRetry={(id) => onRead({ ids: [id] })}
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
            {cards.length} page{cards.length === 1 ? '' : 's'}. Put them in reading order (drag a card, or use the arrows) and turn any sideways photo before you read.
          </p>
        </>
      ) : (
        <p className="text-xs text-admin-fg-muted">No pages yet. Choose several photos at once; they are read one page at a time.</p>
      )}

      <div className="space-y-2">
        <div className="flex flex-col gap-2 sm:flex-row sm:flex-wrap sm:items-center">
          <Button size="lg" variant="secondary" className="h-auto min-h-11 w-full whitespace-normal py-2 sm:w-auto" disabled={locked || cards.length === 0} loading={reading} onClick={() => onRead()}>
            {readLabel}
            {pending > 0 && cards.length > 0 ? ` (${pending} page${pending === 1 ? '' : 's'} to read)` : ''}
          </Button>
          {cards.length > 0 && cards.some((c) => c.status === 'read') ? (
            <Button size="sm" variant="ghost" disabled={locked} onClick={() => onRead({ force: true })}>
              Read every page again
            </Button>
          ) : null}
          {cards.length > 0 ? (
            <Button size="sm" variant="ghost" disabled={locked} onClick={() => state.clear()}>
              Remove all pages
            </Button>
          ) : null}
        </div>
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
        <Dialog open onOpenChange={(open) => { if (!open) setPreviewId(null); }}>
          <DialogContent size="xl">
            <DialogHeader>
              <DialogTitle>
                Page {previewIndex + 1}: {preview.originalName}
              </DialogTitle>
              <DialogDescription>Check the photo is the right way up and every line is in view. Close it with the button or the Escape key.</DialogDescription>
            </DialogHeader>
            {preview.previewUrl ? (
              // eslint-disable-next-line @next/next/no-img-element
              <img src={preview.previewUrl} alt={`Page ${previewIndex + 1} of ${cards.length}, larger view`} className="mx-auto max-h-[70vh] max-w-full object-contain" />
            ) : null}
          </DialogContent>
        </Dialog>
      ) : null}
    </section>
  );
}

/** What the reading found: failed pages, printed booklet lines that were removed, warnings, and instruction-like wording (kept as data, never obeyed). */
export function ReadNotices({ summary }: { summary: ReadSummary }) {
  if (summary.files.length === 0 && summary.failed === 0) return null;
  return (
    <div className="space-y-2 text-xs">
      {summary.failed > 0 ? (
        <Notice tone="error">
          {summary.failed} page{summary.failed === 1 ? '' : 's'} could not be read and {summary.failed === 1 ? 'is' : 'are'} not in the text. Use Retry on the page above.
        </Notice>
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
