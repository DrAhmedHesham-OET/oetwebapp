'use client';

import { useEffect, useId, useRef, useState, type ReactNode, type Ref } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Input } from '@/components/admin/ui/input';
import type {
  WordReviewDecision,
  WordReviewDecisionRequest,
  WordReviewItemDto,
  WordReviewItemSource,
  WordReviewItemStatus,
  WordReviewPageRef,
} from '@/lib/writing/word-review-types';
import type { PagePhoto } from './use-page-photos';
import { WordCrop } from './word-crop';

/** The one request in flight for the whole letter; every control is disabled while it runs, so answers never cross. */
export interface WordReviewBusy {
  itemId: string;
  action: WordReviewDecision | 'reopen';
}

export interface WordItemCardProps {
  item: WordReviewItemDto;
  page: WordReviewPageRef | null;
  photo: PagePhoto | undefined;
  onRetryPhoto: () => void;
  busy: WordReviewBusy | null;
  error: string | null;
  /** Saves the decision; resolves true when it was saved. */
  onDecide: (item: WordReviewItemDto, request: WordReviewDecisionRequest) => Promise<boolean>;
  /** Reopens a decided word; resolves true when it was reopened. */
  onReopen: (item: WordReviewItemDto, reason: string) => Promise<boolean>;
}

const DECIDED_TEXT: Record<Exclude<WordReviewItemStatus, 'open'>, string> = {
  confirmed: 'Transcription confirmed as written',
  entered: 'Corrected to',
  struck: 'Excluded as crossed out',
  illegible: 'Marked illegible',
  removed: 'Removed (printed or not the candidate’s text)',
  memory: 'Settled from the verified library',
  auto: 'Settled automatically',
};

const SOURCE_TEXT: Record<WordReviewItemSource, string> = {
  owner: 'Decided by you',
  memory_exact: 'Exact match in the verified library',
  writer_memory: 'Same writer in the verified library',
  global_memory: 'Verified library',
  crop_reread: 'Re-read of the enlarged crop',
};

/** A description such as "struck out" is not a reading of the word; older tasks stored one as a suggestion. */
const STRIKE_NOTE = /^\W*(?:struck|strike|crossed)/i;

const shorten = (value: string, max = 40) => (value.length > max ? `${value.slice(0, max - 1)}…` : value);

/** One of the five choices: a plain title, one sentence saying exactly what it does, and nothing that looks like the default. */
function ActionButton({
  title,
  description,
  onClick,
  loading,
  disabled,
  pressed,
  innerRef,
}: {
  title: string;
  description: ReactNode;
  onClick: () => void;
  loading?: boolean;
  disabled?: boolean;
  pressed?: boolean;
  innerRef?: Ref<HTMLButtonElement>;
}) {
  return (
    <Button
      ref={innerRef}
      type="button"
      variant="secondary"
      className="h-auto w-full justify-start whitespace-normal px-3 py-2 text-left"
      loading={loading}
      disabled={disabled}
      aria-pressed={pressed}
      onClick={onClick}
    >
      <span className="flex min-w-0 flex-col items-start gap-0.5">
        <span className="text-sm font-semibold text-admin-fg-strong">{title}</span>
        <span className="text-xs font-normal text-admin-fg-muted">{description}</span>
      </span>
    </Button>
  );
}

/** One word to decide: the enlarged crop, the words around it, and the five decisions. Every decision saves with one click, and "Correct" needs one field. */
export function WordItemCard({ item, page, photo, onRetryPhoto, busy, error, onDecide, onReopen }: WordItemCardProps) {
  const headingId = useId();
  const [text, setText] = useState('');
  const [correcting, setCorrecting] = useState(false);
  const [note, setNote] = useState('');
  const [showFullPage, setShowFullPage] = useState(false);
  const [changing, setChanging] = useState(false);
  const [reason, setReason] = useState('');
  const firstActionRef = useRef<HTMLButtonElement>(null);
  const changeRef = useRef<HTMLButtonElement>(null);
  const previousStatus = useRef(item.status);

  // Keep the keyboard where the controls went: to "Change" after a decision, back to the first choice after a reopen.
  useEffect(() => {
    const was = previousStatus.current;
    previousStatus.current = item.status;
    if (was === 'open' && item.status !== 'open') changeRef.current?.focus();
    else if (was !== 'open' && item.status === 'open') firstActionRef.current?.focus();
  }, [item.status]);

  const open = item.status === 'open';
  const working = busy !== null;
  const mine = busy?.itemId === item.id ? busy.action : null;
  const canSave = text.trim().length > 0;
  const span = item.reading ? `“${shorten(item.reading, 60)}”` : 'this span';
  const otherReadings = Array.from(
    new Set(
      [item.suggestion, ...item.alternatives].filter(
        (reading): reading is string =>
          !!reading && reading !== item.reading && !(item.kind === 'crossed_out' && STRIKE_NOTE.test(reading)),
      ),
    ),
  );

  const decide = (decision: WordReviewDecision) => {
    if (working) return;
    void onDecide(item, { decision, note: note.trim() || undefined });
  };

  const saveCorrection = async () => {
    if (working || !canSave) return;
    await onDecide(item, { decision: 'enter', text: text.trim(), note: note.trim() || undefined });
  };

  const reopen = async () => {
    if (working) return;
    if (await onReopen(item, reason.trim())) {
      setChanging(false);
      setReason('');
    }
  };

  return (
    <article aria-labelledby={headingId} className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-4">
      <header className="flex flex-wrap items-center gap-2">
        <h4 id={headingId} className="text-sm font-semibold text-admin-fg-strong">
          Page {item.page}{item.line > 0 ? `, line ${item.line}` : ''}
        </h4>
        <Badge variant="muted" size="sm">{item.kindLabel}</Badge>
        {item.highRisk ? <Badge variant="danger" size="sm">High risk</Badge> : null}
      </header>

      <div className="mt-3 grid gap-4 lg:grid-cols-2">
        <div className="min-w-0 space-y-2">
          <WordCrop item={item} page={page} photo={photo} showFullPage={showFullPage} onRetryPhoto={onRetryPhoto} />
          <div className="flex flex-wrap gap-2">
            {item.box ? (
              <Button
                variant="ghost"
                size="sm"
                loading={mine === 'wider'}
                disabled={working || !open}
                onClick={() => decide('wider')}
              >
                Show wider context
              </Button>
            ) : null}
            {item.box ? (
              <Button variant="ghost" size="sm" aria-pressed={showFullPage} onClick={() => setShowFullPage((value) => !value)}>
                {showFullPage ? 'Show close-up' : 'Show full page'}
              </Button>
            ) : null}
          </div>
        </div>

        <div className="min-w-0 space-y-3">
          <div className="space-y-1">
            <p className="text-sm text-admin-fg-default" dir="ltr">
              <span aria-hidden="true">{'… '}</span>
              {item.contextBefore}{' '}
              <mark className="rounded bg-[var(--admin-warning-tint)] px-1 font-semibold text-admin-fg-strong">
                {item.reading || '(nothing read)'}
              </mark>{' '}
              {item.contextAfter}
              <span aria-hidden="true">{' …'}</span>
            </p>
            <p className="text-xs text-admin-fg-muted">The transcript currently reads the highlighted words.</p>
          </div>

          {open ? (
            <div className="space-y-2">
              <p id={`${headingId}-choices`} className="text-sm font-semibold text-admin-fg-strong">What is this?</p>
              <div role="group" aria-labelledby={`${headingId}-choices`} className="space-y-2">
                <ActionButton
                  innerRef={firstActionRef}
                  title="1. Confirm correct transcription"
                  description={<>The transcript shows exactly what the candidate wrote, and it is not crossed out. Nothing changes.</>}
                  loading={mine === 'confirm'}
                  disabled={working}
                  onClick={() => decide('confirm')}
                />

                <ActionButton
                  title="2. Correct transcription"
                  description="The handwriting was misread. You type exactly what is written, keeping any spelling mistake."
                  pressed={correcting}
                  disabled={working}
                  onClick={() => setCorrecting((value) => !value)}
                />
                {correcting ? (
                  <form
                    className="space-y-2 rounded-admin border border-admin-border bg-admin-bg-subtle p-3"
                    onSubmit={(event) => {
                      event.preventDefault();
                      void saveCorrection();
                    }}
                  >
                    {otherReadings.length > 0 ? (
                      <p className="flex flex-wrap items-center gap-1.5 text-xs text-admin-fg-muted">
                        <span>Other readings seen (tap to fill in):</span>
                        {otherReadings.map((reading) => (
                          <Button
                            key={reading}
                            type="button"
                            variant="outline"
                            size="sm"
                            className="h-6 px-2 text-xs"
                            dir="ltr"
                            disabled={working}
                            onClick={() => setText(reading)}
                          >
                            {shorten(reading, 30)}
                          </Button>
                        ))}
                      </p>
                    ) : null}
                    <Input
                      label="Enter exactly what the candidate wrote"
                      value={text}
                      dir="ltr"
                      spellCheck={false}
                      autoComplete="off"
                      maxLength={400}
                      required
                      hint="Type what the pen shows, not what would be correct. A misspelling stays a misspelling."
                      disabled={working}
                      onChange={(event) => setText(event.target.value)}
                    />
                    <Button type="submit" variant="primary" size="sm" loading={mine === 'enter'} disabled={working || !canSave}>
                      Save correction
                    </Button>
                  </form>
                ) : null}

                <ActionButton
                  title="3. Exclude crossed-out text"
                  description={<>The candidate deliberately struck this through on the paper. {span} is left out of the assessed text; the original stays in the audit trail.</>}
                  loading={mine === 'crossed_out'}
                  disabled={working}
                  onClick={() => decide('crossed_out')}
                />

                <ActionButton
                  title="4. Mark illegible"
                  description="Even after careful reading, nobody can tell what was written. Nothing is guessed or filled in."
                  loading={mine === 'illegible'}
                  disabled={working}
                  onClick={() => decide('illegible')}
                />

                <ActionButton
                  title="5. Remove printed or non-candidate text"
                  description="Printed booklet text, a page number, an instruction or SAMPLE. It is removed before grading."
                  loading={mine === 'remove'}
                  disabled={working}
                  onClick={() => decide('remove')}
                />
              </div>

              <details className="text-sm">
                <summary className="cursor-pointer text-xs text-admin-fg-muted">Add a note (optional)</summary>
                <div className="mt-2">
                  <Input
                    label="Note, kept in the audit trail"
                    value={note}
                    maxLength={300}
                    disabled={working}
                    onChange={(event) => setNote(event.target.value)}
                  />
                </div>
              </details>
            </div>
          ) : (
            <div className="space-y-2">
              <p role="status" className="flex flex-wrap items-center gap-2 text-sm text-admin-fg-strong">
                <Badge variant="success" size="sm">Saved</Badge>
                <span>
                  {DECIDED_TEXT[item.status as Exclude<WordReviewItemStatus, 'open'>] ?? 'Decided'}
                  {item.status === 'entered' && item.resolvedText ? <> <q dir="ltr">{item.resolvedText}</q></> : null}
                </span>
              </p>
              {item.source ? <p className="text-xs text-admin-fg-muted">{SOURCE_TEXT[item.source] ?? item.source}</p> : null}
              {item.note ? <p className="text-xs text-admin-fg-muted">Note: {item.note}</p> : null}
              {changing ? (
                <form
                  className="space-y-2"
                  onSubmit={(event) => {
                    event.preventDefault();
                    void reopen();
                  }}
                >
                  <Input
                    label="Reason (optional)"
                    value={reason}
                    maxLength={300}
                    disabled={working}
                    onChange={(event) => setReason(event.target.value)}
                  />
                  <div className="flex flex-wrap gap-2">
                    <Button type="submit" variant="secondary" size="sm" loading={mine === 'reopen'} disabled={working}>
                      Reopen this word
                    </Button>
                    <Button type="button" variant="ghost" size="sm" disabled={working} onClick={() => setChanging(false)}>
                      Cancel
                    </Button>
                  </div>
                </form>
              ) : (
                <Button ref={changeRef} variant="ghost" size="sm" disabled={working} onClick={() => setChanging(true)}>
                  Change
                </Button>
              )}
            </div>
          )}

          {error ? <p role="alert" className="text-sm text-danger-strong">{error}</p> : null}
        </div>
      </div>
    </article>
  );
}
