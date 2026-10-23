'use client';

import { useCallback, useMemo, useState } from 'react';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import {
  getReadingReasoningCoverage,
  regenerateReadingReasoning,
  saveReadingReasoning,
  type ReadingReasoningCoverage,
  type ReadingReasoningFlaggedItem,
} from '@/lib/reading-reasoning-admin-api';
import { isApiError } from '@/lib/api/client';

const REASON_LABEL: Record<string, string> = {
  source_text_unavailable: 'The paper text could not be read (missing or too short)',
  source_text_incomplete: 'The paper text lacks the passage this question relies on',
  evidence_garbled: 'The quotation still has the PDF letter-spacing',
  quote_not_in_source: 'The quotation was not found in the paper text',
  answer_not_in_evidence: 'The approved answer words are not in the quotation',
  reference_missing: 'The draft names no text (for example "Text C")',
  reference_mismatch: 'The draft cites a different text from the approved answer',
  reasoning_not_supporting_key: 'A second reading did not pick the approved option from the evidence',
  support_check_failed: 'The second reading could not be completed',
  unreadable_reply: 'The reply was not the requested structure',
  generation_failed: 'The generation call failed',
  forbidden_wording: 'The draft refers to a key or to the generator',
  too_thin: 'The meaning or reasoning is too short',
  too_long: 'A field is too long for the panel',
  key_not_in_options: 'The approved answer is not one of the stored options (data defect)',
  needs_review: 'Held for review',
};

type Draft = {
  sourceReference: string;
  sourceEvidence: string;
  meaning: string;
  whyCorrect: string;
  whyNotOthers: string;
};

const FIELDS: Array<{ key: keyof Draft; label: string; rows: number }> = [
  { key: 'sourceReference', label: 'Source reference', rows: 1 },
  { key: 'sourceEvidence', label: 'Source evidence (exact words from the paper)', rows: 3 },
  { key: 'meaning', label: 'What the passage means', rows: 2 },
  { key: 'whyCorrect', label: 'Why the correct option fits', rows: 3 },
  { key: 'whyNotOthers', label: 'Why the tempting option fails (optional)', rows: 2 },
];

const fieldClass =
  'w-full rounded-admin border border-admin-border bg-admin-bg-surface px-3 py-2 text-sm text-admin-fg-default focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--admin-primary)]';

const draftOf = (item: ReadingReasoningFlaggedItem): Draft => ({
  sourceReference: item.sourceReference,
  sourceEvidence: item.sourceEvidence,
  meaning: item.meaning,
  whyCorrect: item.whyCorrect,
  whyNotOthers: item.whyNotOthers ?? '',
});

const CATEGORY_LABEL: Record<string, string> = {
  source_missing: 'Source passage missing: upload the complete source for that part',
  source_unreadable: 'Paper unreadable (scan): upload a readable PDF for that part',
  key_conflict: 'Key and evidence disagree: check the approved key against the paper',
  validation_failed: 'Draft failed a check: retried automatically, then write it here',
  retrying: 'Provider error: retried automatically',
  other: 'Other',
};

const csvCell = (value: string | number | null) => `"${String(value ?? '').replace(/"/g, '""')}"`;

/** The exact papers and questions still held, with what each needs: the owner's exceptions list. */
function downloadExceptions(items: ReadingReasoningFlaggedItem[]) {
  const header = ['Paper', 'Paper id', 'Part', 'Question', 'Question id', 'Category', 'Reason', 'Approved answer', 'Needs', 'Detail'];
  const rows = items.map((item) =>
    [item.paperTitle, item.paperId, item.partCode, item.questionNumber, item.questionId, item.category, item.reason, item.approvedAnswer, item.ownerAction, item.detail]
      .map(csvCell)
      .join(','),
  );
  const blob = new Blob([[header.map(csvCell).join(','), ...rows].join('\r\n')], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = `reading-reasoning-exceptions-${new Date().toISOString().slice(0, 10)}.csv`;
  link.click();
  URL.revokeObjectURL(url);
}

const truncate = (text: string, max: number) => (text.length > max ? `${text.slice(0, max)}…` : text);

/**
 * Admin control of the Reading "Source Evidence & Reasoning" store (owner brief 21 Oct 2026). Generation runs in the
 * ai-worker; this panel only reports coverage, writes or corrects a held draft, and asks for a paper or question to be
 * generated again. It calls no model itself.
 */
export function ReadingReasoningPanel() {
  const [coverage, setCoverage] = useState<ReadingReasoningCoverage | null>(null);
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [drafts, setDrafts] = useState<Record<string, Draft>>({});
  const [refusals, setRefusals] = useState<Record<string, string>>({});
  const [overrides, setOverrides] = useState<Record<string, boolean>>({});

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setCoverage(await getReadingReasoningCoverage());
    } catch (e) {
      setError(e instanceof Error ? e.message : 'The report could not be loaded.');
    } finally {
      setLoading(false);
    }
  }, []);

  const groups = useMemo(() => {
    const byReason = new Map<string, ReadingReasoningFlaggedItem[]>();
    for (const item of coverage?.flagged ?? []) {
      byReason.set(item.reason, [...(byReason.get(item.reason) ?? []), item]);
    }
    return [...byReason.entries()];
  }, [coverage]);

  async function regenerate(target: { paperId?: string; questionId?: string }, label: string) {
    if (!confirm(`Generate again for ${label}? The current text stops being shown until the ai-worker writes and validates a new version.`)) return;
    setBusy(target.questionId ?? target.paperId ?? 'regenerate');
    setError(null);
    try {
      const result = await regenerateReadingReasoning(target);
      setNotice(`${result.superseded} stored version(s) closed for ${label}. ${result.note}`);
      await load();
    } catch (e) {
      setError(e instanceof Error ? e.message : 'The request failed.');
    } finally {
      setBusy(null);
    }
  }

  async function save(item: ReadingReasoningFlaggedItem) {
    const draft = drafts[item.questionId] ?? draftOf(item);
    setBusy(item.questionId);
    setError(null);
    try {
      await saveReadingReasoning(item.questionId, {
        ...draft,
        whyNotOthers: draft.whyNotOthers.trim() || null,
        overrideChecks: overrides[item.questionId] ?? false,
      });
      setRefusals((current) => {
        const next = { ...current };
        delete next[item.questionId];
        return next;
      });
      setNotice(`Part ${item.partCode} question ${item.questionNumber} of ${item.paperTitle} is approved and now shown to candidates.`);
      await load();
    } catch (e) {
      // The server's refusal (400) names the failed check; the explicit override only appears after one.
      if (isApiError(e) && e.status === 400) {
        setRefusals((current) => ({ ...current, [item.questionId]: e.message }));
      } else {
        setError(e instanceof Error ? e.message : 'The request failed.');
      }
    } finally {
      setBusy(null);
    }
  }

  const covered = coverage?.validated ?? 0;
  const total = coverage?.questions ?? 0;

  return (
    <Card>
      <CardContent className="space-y-4 p-5">
        <div className="flex flex-wrap items-start justify-between gap-3">
          <div className="space-y-1">
            <h2 className="text-sm font-semibold text-admin-fg-strong">Source Evidence &amp; Reasoning</h2>
            <p className="text-sm text-admin-fg-muted">
              Written once per question from the paper&apos;s own text, checked against it, and shown to every candidate in the post-submit review.
            </p>
          </div>
          <Button size="sm" variant="outline" disabled={loading || busy !== null} onClick={() => void load()}>
            {loading ? 'Loading…' : coverage ? 'Refresh' : 'Load report'}
          </Button>
        </div>

        {coverage ? (
          <div className="flex flex-wrap gap-2">
            <Badge variant="success">{covered.toLocaleString()} valid</Badge>
            <Badge variant={coverage.needsReview > 0 ? 'danger' : 'muted'}>{coverage.needsReview.toLocaleString()} held for review</Badge>
            <Badge variant={coverage.pending > 0 ? 'warning' : 'muted'}>{coverage.pending.toLocaleString()} not yet generated</Badge>
            <Badge variant="default">of {total.toLocaleString()} questions in {coverage.papers} papers</Badge>
            <Badge variant="muted">before: {coverage.keyOnlyLegacyExplanations.toLocaleString()} key-only explanations</Badge>
          </div>
        ) : null}

        {error ? (
          <p className="rounded-admin border border-[var(--admin-danger-tint-strong)] bg-[var(--admin-danger-tint)] px-3 py-2 text-sm text-[var(--admin-danger)]">{error}</p>
        ) : null}
        {notice ? (
          <p className="rounded-admin border border-[var(--admin-success-tint-strong)] bg-[var(--admin-success-tint)] px-3 py-2 text-sm text-[var(--admin-success)]">{notice}</p>
        ) : null}

        {coverage ? (
          <div className="space-y-3 text-sm text-admin-fg-muted">
            <div className="overflow-x-auto">
              <table className="w-full min-w-[420px] text-left">
                <thead>
                  <tr className="border-b border-admin-border text-xs uppercase tracking-wide">
                    <th className="py-2 pr-3">Reading part</th>
                    <th className="py-2 pr-3 text-right">Questions</th>
                    <th className="py-2 pr-3 text-right">Validated</th>
                    <th className="py-2 pr-3 text-right">Needs review</th>
                    <th className="py-2 text-right">Not generated</th>
                  </tr>
                </thead>
                <tbody>
                  {coverage.byPart.map((part) => (
                    <tr key={part.partCode} className="border-b border-admin-border/60">
                      <td className="py-2 pr-3 text-admin-fg-strong">Part {part.partCode}</td>
                      <td className="py-2 pr-3 text-right tabular-nums">{part.questions.toLocaleString()}</td>
                      <td className="py-2 pr-3 text-right tabular-nums">{part.validated.toLocaleString()}</td>
                      <td className="py-2 pr-3 text-right tabular-nums">{part.needsReview.toLocaleString()}</td>
                      <td className="py-2 text-right tabular-nums">{part.notGenerated.toLocaleString()}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            {coverage.byCategory.length > 0 ? (
              <div className="space-y-1">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <h3 className="font-semibold text-admin-fg-strong">What the held questions need</h3>
                  <Button size="sm" variant="outline" onClick={() => downloadExceptions(coverage.flagged)}>
                    Download exceptions (CSV)
                  </Button>
                </div>
                <ul className="list-disc space-y-1 pl-5">
                  {coverage.byCategory.map((entry) => (
                    <li key={entry.reason}>
                      <strong className="tabular-nums text-admin-fg-strong">{entry.count.toLocaleString()}</strong>{' '}
                      {CATEGORY_LABEL[entry.reason] ?? entry.reason}
                    </li>
                  ))}
                </ul>
              </div>
            ) : null}

            <details>
              <summary className="cursor-pointer font-semibold text-admin-fg-strong">Coverage by paper</summary>
              <div className="mt-3 overflow-x-auto">
                <table className="w-full min-w-[560px] text-left">
                  <thead>
                    <tr className="border-b border-admin-border text-xs uppercase tracking-wide">
                      <th className="py-2 pr-3">Paper</th>
                      <th className="py-2 pr-3 text-right">Questions</th>
                      <th className="py-2 pr-3 text-right">Valid</th>
                      <th className="py-2 pr-3 text-right">Held</th>
                      <th className="py-2 pr-3 text-right">Pending</th>
                      <th className="py-2" />
                    </tr>
                  </thead>
                  <tbody>
                    {coverage.byPaper.map((paper) => (
                      <tr key={paper.paperId} className="border-b border-admin-border/60">
                        <td className="py-2 pr-3 text-admin-fg-strong">{paper.title}</td>
                        <td className="py-2 pr-3 text-right tabular-nums">{paper.questions}</td>
                        <td className="py-2 pr-3 text-right tabular-nums">{paper.validated}</td>
                        <td className="py-2 pr-3 text-right tabular-nums">{paper.needsReview}</td>
                        <td className="py-2 pr-3 text-right tabular-nums">{paper.pending}</td>
                        <td className="py-2 text-right">
                          <Button
                            size="sm"
                            variant="outline"
                            disabled={busy !== null}
                            onClick={() => void regenerate({ paperId: paper.paperId }, paper.title)}
                          >
                            {busy === paper.paperId ? 'Closing…' : 'Regenerate'}
                          </Button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </details>

            <div className="space-y-2">
              <h3 className="font-semibold text-admin-fg-strong">Held for review</h3>
              {groups.length === 0 ? (
                <p className="text-[var(--admin-success)]">Nothing is held: every generated draft passed its checks.</p>
              ) : (
                groups.map(([reason, items]) => (
                  <details key={reason} className="rounded-admin border border-admin-border px-3 py-2">
                    <summary className="cursor-pointer text-admin-fg-strong">
                      {REASON_LABEL[reason] ?? reason} <span className="tabular-nums text-admin-fg-muted">({items.length})</span>
                    </summary>
                    <ul className="mt-3 space-y-4">
                      {items.map((item) => {
                        const draft = drafts[item.questionId] ?? draftOf(item);
                        const refusal = refusals[item.questionId];
                        return (
                          <li key={item.questionId} className="space-y-2 border-t border-admin-border/60 pt-3">
                            <p className="text-admin-fg-strong">
                              {item.paperTitle} · Part {item.partCode} · Question {item.questionNumber}
                            </p>
                            <p>{truncate(item.stem, 160)}</p>
                            <p>
                              Approved answer: <strong className="text-admin-fg-strong">{item.approvedAnswer}</strong>
                              {item.attempts > 0 ? ` · ${item.attempts} generation attempt(s)` : ''}
                            </p>
                            {item.detail ? <p>{item.detail}</p> : null}
                            <div className="grid gap-3 sm:grid-cols-2">
                              {FIELDS.map((field) => (
                                <label key={field.key} className={field.key === 'sourceReference' ? 'block sm:col-span-2' : 'block'}>
                                  <span className="mb-1 block text-xs font-semibold">{field.label}</span>
                                  <textarea
                                    className={fieldClass}
                                    rows={field.rows}
                                    value={draft[field.key]}
                                    onChange={(event) =>
                                      setDrafts((current) => ({
                                        ...current,
                                        [item.questionId]: { ...draft, [field.key]: event.target.value },
                                      }))
                                    }
                                  />
                                </label>
                              ))}
                            </div>
                            {refusal ? (
                              <div className="space-y-2">
                                <p className="rounded-admin border border-[var(--admin-danger-tint-strong)] bg-[var(--admin-danger-tint)] px-3 py-2 text-[var(--admin-danger)]">
                                  {refusal}
                                </p>
                                <label className="flex items-start gap-2">
                                  <input
                                    type="checkbox"
                                    className="mt-1"
                                    checked={overrides[item.questionId] ?? false}
                                    onChange={(event) =>
                                      setOverrides((current) => ({ ...current, [item.questionId]: event.target.checked }))
                                    }
                                  />
                                  <span>Approve anyway: I have checked this text against the paper myself.</span>
                                </label>
                              </div>
                            ) : null}
                            <div className="flex flex-wrap gap-2">
                              <Button size="sm" variant="primary" disabled={busy !== null} onClick={() => void save(item)}>
                                {busy === item.questionId ? 'Saving…' : overrides[item.questionId] ? 'Approve anyway' : 'Save and approve'}
                              </Button>
                              <Button
                                size="sm"
                                variant="outline"
                                disabled={busy !== null}
                                onClick={() =>
                                  void regenerate({ questionId: item.questionId }, `Part ${item.partCode} question ${item.questionNumber}`)
                                }
                              >
                                Regenerate
                              </Button>
                            </div>
                          </li>
                        );
                      })}
                    </ul>
                  </details>
                ))
              )}
            </div>
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}
