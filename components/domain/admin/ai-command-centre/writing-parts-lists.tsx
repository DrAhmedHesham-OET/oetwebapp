'use client';

import { useState } from 'react';
import { Button } from '@/components/admin/ui/button';
import type { WrContent } from '@/lib/api/aicc-writing';
import { Notice, fieldClass } from './shared';
import { PartSection, linesOf, objectOf, setText, type JsonObject, type PartContext } from './writing-parts-shared';
import { Field, newKey } from './writing-ui';

const RELEVANCE = ['essential', 'supporting', 'background', 'irrelevant', 'unlabelled'];

interface NoteRow {
  key: string;
  /** The line's number in the saved version, or null for a line added here. */
  origN: number | null;
  /** The original line object, so any property this editor does not show survives the save. */
  base: JsonObject;
  text: string;
  relevance: string;
}

/** The numbered case-note lines: edit the text and the relevance label, add, delete and reorder. The lines are renumbered from 1 on save. Only `caseNotes` is replaced. */
export function CaseNotesPart({ content, ctx }: { content: WrContent; ctx: PartContext }) {
  const [rows, setRows] = useState<NoteRow[]>(() =>
    (content.caseNotes ?? []).map((n) => ({ key: newKey(), origN: n.n, base: { ...n } as JsonObject, text: n.text ?? '', relevance: n.relevance ?? 'unlabelled' })),
  );
  const disabled = !ctx.canEdit;
  const shifted = rows.some((r, i) => r.origN !== null && r.origN !== i + 1);

  function patch(key: string, change: Partial<NoteRow>) {
    setRows((list) => list.map((r) => (r.key === key ? { ...r, ...change } : r)));
  }

  async function saveNotes() {
    // The lines as they were when Save was pressed: the saved version holds exactly these, in this order.
    const snapshot = rows;
    const saved = await ctx.save('notes', 'Case notes', (root) => {
      root.caseNotes = snapshot.map((r, i) => ({ ...r.base, n: i + 1, text: r.text.trim(), relevance: r.relevance }));
    });
    if (!saved) return;
    // Rebase the saved lines to the numbers they were saved with, so the "numbers change" notice clears and a second save does not renumber again. A line that
    // was moved while saving keeps its saved number (the notice then still applies); a line added while saving is not in the snapshot and is left as it is.
    const savedNumbers = new Map<string, number>(snapshot.map((r, i): [string, number] => [r.key, i + 1]));
    setRows((list) =>
      list.map((r) => {
        const n = savedNumbers.get(r.key);
        return n === undefined ? r : { ...r, origN: n, base: { ...r.base, n } };
      }),
    );
  }

  function move(index: number, by: -1 | 1) {
    setRows((list) => {
      const target = index + by;
      if (target < 0 || target >= list.length) return list;
      const next = [...list];
      [next[index], next[target]] = [next[target], next[index]];
      return next;
    });
  }

  return (
    <PartSection
      partKey="notes"
      title="Case notes"
      hint="Numbered lines with a relevance label. The lines are renumbered from 1 when you save. The writing task, recipient and model answer are not touched."
      ctx={ctx}
      valid={rows.length > 0 && rows.every((r) => r.text.trim().length > 0)}
      onSave={() => void saveNotes()}
    >
      <ol className="space-y-2">
        {rows.map((r, i) => (
          <li key={r.key} className="flex flex-col gap-2 rounded-admin-lg border border-admin-border p-2 md:flex-row md:items-start">
            <span className="w-8 shrink-0 font-mono text-xs text-admin-fg-muted">{i + 1}</span>
            <textarea
              dir="auto"
              aria-label={`Case note line ${i + 1}`}
              className={`${fieldClass} min-h-11 flex-1`}
              rows={2}
              maxLength={2000}
              value={r.text}
              disabled={disabled}
              onChange={(e) => patch(r.key, { text: e.target.value })}
            />
            <select aria-label={`Relevance of line ${i + 1}`} className={`${fieldClass} md:w-40`} value={r.relevance} disabled={disabled} onChange={(e) => patch(r.key, { relevance: e.target.value })}>
              {RELEVANCE.map((v) => (
                <option key={v} value={v}>
                  {v}
                </option>
              ))}
            </select>
            {!disabled ? (
              <span className="flex gap-1">
                <Button type="button" size="sm" variant="outline" className="min-h-11" aria-label={`Move line ${i + 1} up`} disabled={i === 0} onClick={() => move(i, -1)}>
                  Up
                </Button>
                <Button type="button" size="sm" variant="outline" className="min-h-11" aria-label={`Move line ${i + 1} down`} disabled={i === rows.length - 1} onClick={() => move(i, 1)}>
                  Down
                </Button>
                <Button type="button" size="sm" variant="ghost" className="min-h-11" aria-label={`Delete line ${i + 1}`} onClick={() => setRows((list) => list.filter((x) => x.key !== r.key))}>
                  Delete
                </Button>
              </span>
            ) : null}
          </li>
        ))}
      </ol>
      {rows.length === 0 ? <p className="text-sm text-admin-fg-muted">There are no case notes.</p> : null}
      {!disabled ? (
        <Button
          type="button"
          size="sm"
          variant="outline"
          className="min-h-11"
          onClick={() => setRows((list) => [...list, { key: newKey(), origN: null, base: {}, text: '', relevance: 'unlabelled' }])}
        >
          Add a line
        </Button>
      ) : null}
      {shifted ? (
        <Notice tone="info">
          Lines were moved or deleted, so their numbers change. The model answer cites case-note lines by number and is not changed here: after saving, check its source references. The validators flag
          any reference that points at a line that no longer exists.
        </Notice>
      ) : null}
    </PartSection>
  );
}

/** The model answer: the date, address block, salutation, Re line, closing and sign-off, and the text of every sentence. A sentence keeps its id, paragraph role, paragraph number and source references. */
export function ModelAnswerPart({ content, ctx }: { content: WrContent; ctx: PartContext }) {
  const answer = content.modelAnswer;
  const sentences = answer?.sentences ?? [];
  const [form, setForm] = useState({
    date: answer?.date ?? '',
    recipientBlock: (answer?.recipientBlock ?? []).join('\n'),
    salutation: answer?.salutation ?? '',
    reLine: answer?.reLine ?? '',
    closing: answer?.closing ?? '',
    signOff: answer?.signOff ?? '',
  });
  const [texts, setTexts] = useState<string[]>(() => sentences.map((s) => s.text ?? ''));
  const disabled = !ctx.canEdit;
  const words = texts.join(' ').split(/\s+/).filter(Boolean).length;

  if (sentences.length === 0) {
    return (
      <PartSection partKey="answer" title="Model answer" hint="This version has no model answer yet." ctx={ctx} valid={false} onSave={() => undefined}>
        <p className="text-sm text-admin-fg-muted">Use &quot;Create a model answer for these notes&quot; above to have one written, then edit it here.</p>
      </PartSection>
    );
  }

  return (
    <PartSection
      partKey="answer"
      title="Model answer"
      hint="Each sentence keeps its id, paragraph role and source references. The case notes, task and recipient are not touched."
      ctx={ctx}
      valid={texts.every((t) => t.trim().length > 0)}
      onSave={() =>
        void ctx.save('answer', 'Model answer', (root) => {
          const target = objectOf(root.modelAnswer);
          setText(target, 'date', form.date);
          const block = linesOf(form.recipientBlock);
          if (block.length > 0) target.recipientBlock = block;
          else delete target.recipientBlock;
          setText(target, 'salutation', form.salutation);
          setText(target, 'reLine', form.reLine);
          setText(target, 'closing', form.closing);
          setText(target, 'signOff', form.signOff);
          const stored = Array.isArray(target.sentences) ? target.sentences : [];
          if (stored.length !== sentences.length) {
            throw new Error('The saved version has a different number of sentences. Open the latest version and edit again.');
          }

          stored.forEach((item, i) => {
            const sentence = objectOf(item);
            if (sentence.id !== sentences[i].id) throw new Error('The sentences of the saved version are in a different order. Open the latest version and edit again.');
            sentence.text = texts[i].trim();
          });
          root.modelAnswer = target;
        })
      }
    >
      <div className="grid gap-2 md:grid-cols-2">
        <Field label="Date">
          <input className={fieldClass} value={form.date} disabled={disabled} onChange={(e) => setForm((f) => ({ ...f, date: e.target.value }))} />
        </Field>
        <Field label="Salutation">
          <input className={fieldClass} value={form.salutation} disabled={disabled} onChange={(e) => setForm((f) => ({ ...f, salutation: e.target.value }))} />
        </Field>
        <Field label="Recipient address block (one line per line)">
          <textarea dir="auto" className={`${fieldClass} h-24`} value={form.recipientBlock} disabled={disabled} onChange={(e) => setForm((f) => ({ ...f, recipientBlock: e.target.value }))} />
        </Field>
        <Field label="Re line">
          <textarea dir="auto" className={`${fieldClass} h-24`} value={form.reLine} disabled={disabled} onChange={(e) => setForm((f) => ({ ...f, reLine: e.target.value }))} />
        </Field>
      </div>
      <ol className="space-y-2">
        {sentences.map((s, i) => (
          <li key={`${s.id}-${i}`} className="space-y-1">
            <span className="block text-xs text-admin-fg-muted">
              <span className="font-mono">{s.id}</span> - {s.paragraphRole} - cites {(s.sourceRefs ?? []).join(', ') || 'no case-note line'}
            </span>
            <textarea
              dir="auto"
              aria-label={`Sentence ${s.id}`}
              className={`${fieldClass} min-h-11`}
              rows={2}
              value={texts[i] ?? ''}
              disabled={disabled}
              onChange={(e) => setTexts((list) => list.map((t, j) => (j === i ? e.target.value : t)))}
            />
          </li>
        ))}
      </ol>
      <p className="text-xs text-admin-fg-muted">About {words} words in the sentences. The validators count the exact body figure against the band after you save.</p>
      <div className="grid gap-2 md:grid-cols-2">
        <Field label="Closing line">
          <input className={fieldClass} value={form.closing} disabled={disabled} onChange={(e) => setForm((f) => ({ ...f, closing: e.target.value }))} />
        </Field>
        <Field label="Sign-off">
          <input className={fieldClass} value={form.signOff} disabled={disabled} onChange={(e) => setForm((f) => ({ ...f, signOff: e.target.value }))} />
        </Field>
      </div>
    </PartSection>
  );
}
