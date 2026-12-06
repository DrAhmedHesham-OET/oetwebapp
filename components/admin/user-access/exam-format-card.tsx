'use client';

import { useCallback, useEffect, useState } from 'react';
import { FileText } from 'lucide-react';
import { Modal } from '@/components/ui/modal';
import { Button } from '@/components/admin/ui/button';
import { InlineAlert } from '@/components/ui/alert';
import { Input, Select } from '@/components/ui/form-controls';
import { readErrorMessage } from '@/lib/read-error-message';
import {
  EXAM_FORMAT_LABEL,
  changeAdminExamFormat,
  fetchAdminExamFormat,
  type AdminExamFormat,
  type AdminExamFormatChangeResult,
  type AdminExamFormatValue,
} from '@/lib/api/admin-exam-format';

interface ExamFormatCardProps {
  userId: string;
  /** Changes when the learner's packages change, so the card re-reads the server. */
  refreshKey?: string;
  disabled?: boolean;
  onChanged?: (result: AdminExamFormatChangeResult) => void;
}

const formatDateTime = (iso: string) => new Date(iso).toLocaleString('en-GB', { dateStyle: 'medium', timeStyle: 'short' });
const formatDate = (iso: string | null) => (iso ? new Date(iso).toLocaleDateString('en-GB', { dateStyle: 'medium' }) : 'No expiry');

/**
 * Change Exam Format on the learner's existing access record (owner change request 5 Dec 2026). Shows the registered profession and the
 * saved format, and switches Paper-Based <-> Computer-Based IN PLACE: nothing is cancelled, re-granted, charged or extended. The old and
 * the new format are shown before the admin confirms, and the server writes an audit entry (operator, time, change). Paper-Based is offered
 * only for Medicine and Nursing; a legacy Paper-Based learner of any profession can always move to Computer-Based.
 */
export function ExamFormatCard({ userId, refreshKey, disabled, onChanged }: ExamFormatCardProps) {
  const [state, setState] = useState<AdminExamFormat | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [open, setOpen] = useState(false);
  const [target, setTarget] = useState<AdminExamFormatValue>('computer');
  const [preview, setPreview] = useState<AdminExamFormat | null>(null);
  const [previewLoading, setPreviewLoading] = useState(false);
  const [reason, setReason] = useState('');
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [result, setResult] = useState<AdminExamFormatChangeResult | null>(null);

  const load = useCallback(async () => {
    try {
      setState(await fetchAdminExamFormat(userId));
      setLoadError(null);
    } catch (err) {
      setLoadError(readErrorMessage(err, 'Unable to load this learner’s exam format.'));
    }
  }, [userId]);

  useEffect(() => {
    void load();
  }, [load, refreshKey]);

  // The other format is the natural change; a learner with no format yet starts at Computer-Based.
  const openDialog = () => {
    if (!state) return;
    setTarget(state.currentFormat === 'computer' && state.allowedFormats.includes('paper') ? 'paper' : 'computer');
    setReason('');
    setError(null);
    setResult(null);
    setOpen(true);
  };

  useEffect(() => {
    if (!open) return;
    let cancelled = false;
    setPreviewLoading(true);
    fetchAdminExamFormat(userId, target)
      .then((next) => !cancelled && setPreview(next))
      .catch((err) => !cancelled && setError(readErrorMessage(err, 'Unable to preview this change.')))
      .finally(() => !cancelled && setPreviewLoading(false));
    return () => {
      cancelled = true;
    };
  }, [open, target, userId]);

  const info = preview?.preview ?? null;
  const canConfirm = Boolean(info?.allowed) && !previewLoading && !saving && !result;

  async function handleConfirm() {
    if (!state) return;
    setSaving(true);
    setError(null);
    try {
      const done = await changeAdminExamFormat(userId, {
        targetFormat: target,
        expectedCurrentFormat: state.currentFormat ?? 'none',
        reason: reason.trim() || undefined,
      });
      setResult(done);
      setState(done.state);
      onChanged?.(done);
    } catch (err) {
      setError(readErrorMessage(err, 'Unable to change the exam format.'));
    } finally {
      setSaving(false);
    }
  }

  const options = (state?.allowedFormats ?? ['computer']).map((format) => ({
    value: format,
    label: format === state?.currentFormat ? `${EXAM_FORMAT_LABEL[format]} (current)` : EXAM_FORMAT_LABEL[format],
  }));

  return (
    <>
      <div className="flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-border bg-background-light px-4 py-3">
        <div className="flex items-center gap-3">
          <FileText className="h-5 w-5 shrink-0 text-primary" aria-hidden />
          <div>
            <p className="text-xs font-semibold uppercase tracking-wide text-muted">Exam format</p>
            {state ? (
              <>
                <p className="text-sm font-semibold text-navy">
                  {state.currentFormatLabel} · {state.professionLabel}
                </p>
                {state.lastChange ? (
                  <p className="text-xs text-muted">
                    Last changed by {state.lastChange.operator} on {formatDateTime(state.lastChange.changedAt)}
                  </p>
                ) : null}
              </>
            ) : (
              <p className="text-sm text-muted">{loadError ?? 'Loading…'}</p>
            )}
          </div>
        </div>
        <Button type="button" variant="ghost" onClick={openDialog} disabled={disabled || !state}>
          Change Exam Format
        </Button>
      </div>

      <Modal open={open} onClose={() => setOpen(false)} title="Change Exam Format" size="md">
        <div className="space-y-4">
          {error ? (
            <InlineAlert key={error} variant="error" dismissible>
              {error}
            </InlineAlert>
          ) : null}

          {state ? (
            <div className="rounded-2xl border border-border bg-background-light p-3 text-sm">
              <p>
                <span className="text-muted">Profession: </span>
                <strong className="text-navy">{state.professionLabel}</strong>
              </p>
              <p>
                <span className="text-muted">Packages kept as they are: </span>
                {state.packages.length === 0
                  ? 'no active package'
                  : state.packages
                      .map((pkg) => `${pkg.planName} (${pkg.status}, ends ${formatDate(pkg.expiresAt)})`)
                      .join('; ')}
              </p>
            </div>
          ) : null}

          <Select
            id="change-exam-format-target"
            label="New exam format"
            value={target}
            onChange={(event) => setTarget(event.target.value as AdminExamFormatValue)}
            options={options}
            disabled={saving || Boolean(result)}
            hint={
              state && !state.allowedFormats.includes('paper')
                ? 'Paper-Based is only available for Medicine and Nursing. This profession is Computer-Based only.'
                : undefined
            }
          />

          {info ? (
            <div className="space-y-2 rounded-2xl border border-primary/30 bg-primary/5 p-3">
              <p className="text-sm font-semibold text-navy">
                Old format: {info.fromLabel} → New format: {info.toLabel}
              </p>
              {info.blockedMessage ? (
                <InlineAlert variant="warning">{info.blockedMessage}</InlineAlert>
              ) : (
                <ul className="list-disc space-y-1 pl-5 text-xs text-muted">
                  {info.effects.map((effect) => (
                    <li key={effect}>{effect}</li>
                  ))}
                </ul>
              )}
            </div>
          ) : (
            <p className="text-sm text-muted">{previewLoading ? 'Checking what this change does…' : null}</p>
          )}

          <Input
            id="change-exam-format-reason"
            label="Reason (optional, kept in the audit entry)"
            value={reason}
            onChange={(event) => setReason(event.target.value)}
            maxLength={200}
            disabled={saving || Boolean(result)}
          />

          {result ? (
            <InlineAlert variant="success" title="Exam format changed">
              <p>
                {result.from ? EXAM_FORMAT_LABEL[result.from] : 'Not set'} → {EXAM_FORMAT_LABEL[result.to]}, saved by {result.operator} on{' '}
                {formatDateTime(result.changedAt)}. The package, access dates,
                status, balances, usage history and payments were not changed, and nothing was charged or extended.
              </p>
              {result.listeningReadingTopUpFailed ? (
                <p className="mt-2 font-semibold">
                  The format is saved, but adding the website Listening and Reading exams did not complete. It is retried the next time the
                  learner saves their goals; contact engineering if it persists.
                </p>
              ) : null}
            </InlineAlert>
          ) : null}

          <div className="flex items-center justify-end gap-2 border-t border-border pt-3">
            <Button type="button" variant="ghost" onClick={() => setOpen(false)} disabled={saving}>
              {result ? 'Close' : 'Cancel'}
            </Button>
            {result ? null : (
              <Button type="button" onClick={() => void handleConfirm()} disabled={!canConfirm} loading={saving}>
                Confirm change
              </Button>
            )}
          </div>
        </div>
      </Modal>
    </>
  );
}
