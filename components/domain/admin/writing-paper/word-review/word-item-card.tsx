'use client';

import { useEffect, useId, useRef, useState } from 'react';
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
  confirmed: 'Confirmed',
  entered: 'Entered',
  illegible: 'Marked illegible',
  removed: 'Removed (not the candidate’s writing)',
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

const shorten = (value: string, max = 40) => (value.length > max ? `${value.slice(0, max - 1)}…` : value);

/** One word to decide: the enlarged crop with its highlight, the words around it, and one-click decisions. */
export function WordItemCard({ item, page, photo, onRetryPhoto, busy, error, onDecide, onReopen }: WordItemCardProps) {
  const headingId = useId();
  const [text, setText] = useState('');
  const [showFullPage, setShowFullPage] = useState(false);
  const [changing, setChanging] = useState(false);
  const [reason, setReason] = useState('');
  const confirmRef = useRef<HTMLButtonElement>(null);
  const changeRef = useRef<HTMLButtonElement>(null);
  const previousStatus = useRef(item.status);

  // Keep the keyboard where the controls went: to "Change" after a decision, back to "Confirm" after a reopen.
  useEffect(() => {
    const was = previousStatus.current;
    previousStatus.current = item.status;
    if (was === 'open' && item.status !== 'open') changeRef.current?.focus();
    else if (was !== 'open' && item.status === 'open') confirmRef.current?.focus();
  }, [item.status]);

  const open = item.status === 'open';
  const working = busy !== null;
  const mine = busy?.itemId === item.id ? busy.action : null;
  const confirmText = item.suggestion ?? item.reading;
  const canRemove = item.isLine || item.kind === 'crossed_out' || item.kind === 'source_unconfirmed';
  const canSave = item.isLine || text.trim().length > 0;
  const otherReadings = item.alternatives.filter((alternative) => alternative !== item.suggestion && alternative !== item.reading);

  const saveEntered = async () => {
    if (working || !canSave) return;
    await onDecide(item, { decision: 'enter', text: text.trim() });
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
          {item.box ? (
            <Button variant="ghost" size="sm" aria-pressed={showFullPage} onClick={() => setShowFullPage((value) => !value)}>
              {showFullPage ? 'Show close-up' : 'Show full page'}
            </Button>
          ) : null}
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
            <p className="text-xs text-admin-fg-muted">The reading in the transcript is highlighted.</p>
          </div>

          {item.suggestion ? (
            <p className="text-sm text-admin-fg-default">
              Suggested reading: <strong className="font-semibold text-admin-fg-strong" dir="ltr">{`“${item.suggestion}”`}</strong>
            </p>
          ) : null}
          {otherReadings.length > 0 ? (
            <p className="flex flex-wrap items-center gap-1.5 text-sm text-admin-fg-default">
              <span>Other readings:</span>
              {otherReadings.map((alternative, index) => (
                <Badge key={`${index}-${alternative}`} variant="outline" size="sm" dir="ltr">{alternative}</Badge>
              ))}
            </p>
          ) : null}

          {open ? (
            <div className="space-y-3">
              <Button
                ref={confirmRef}
                variant="primary"
                className="w-full sm:w-auto"
                loading={mine === 'confirm'}
                disabled={working}
                onClick={() => void onDecide(item, { decision: 'confirm' })}
              >
                {confirmText ? `Confirm “${shorten(confirmText, 28)}”` : 'Confirm as read'}
              </Button>

              <form
                className="flex flex-col gap-2 sm:flex-row sm:items-end"
                onSubmit={(event) => {
                  event.preventDefault();
                  void saveEntered();
                }}
              >
                <Input
                  label="Enter exactly what is written"
                  value={text}
                  dir="ltr"
                  spellCheck={false}
                  autoComplete="off"
                  maxLength={400}
                  wrapperClassName="flex-1"
                  disabled={working}
                  onChange={(event) => setText(event.target.value)}
                />
                <Button type="submit" variant="secondary" loading={mine === 'enter'} disabled={working || !canSave}>
                  Save
                </Button>
              </form>

              <div className="flex flex-wrap gap-2">
                <Button
                  variant="secondary"
                  size="sm"
                  loading={mine === 'illegible'}
                  disabled={working}
                  onClick={() => void onDecide(item, { decision: 'illegible' })}
                >
                  Illegible
                </Button>
                {canRemove ? (
                  <Button
                    variant="secondary"
                    size="sm"
                    loading={mine === 'remove'}
                    disabled={working}
                    onClick={() => void onDecide(item, { decision: 'remove' })}
                  >
                    Not the candidate&apos;s writing — remove
                  </Button>
                ) : null}
                {item.box ? (
                  <Button
                    variant="ghost"
                    size="sm"
                    loading={mine === 'wider'}
                    disabled={working}
                    onClick={() => void onDecide(item, { decision: 'wider' })}
                  >
                    Show wider crop
                  </Button>
                ) : null}
              </div>
            </div>
          ) : (
            <div className="space-y-2">
              <p role="status" className="flex flex-wrap items-center gap-2 text-sm text-admin-fg-strong">
                <Badge variant="success" size="sm">Saved</Badge>
                <span>
                  {DECIDED_TEXT[item.status as Exclude<WordReviewItemStatus, 'open'>] ?? 'Decided'}
                  {item.resolvedText ? <> <q dir="ltr">{item.resolvedText}</q></> : null}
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

          {error ? <p role="alert" className="text-sm text-admin-danger">{error}</p> : null}
        </div>
      </div>
    </article>
  );
}
