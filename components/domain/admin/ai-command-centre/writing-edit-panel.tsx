'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccWritingApi, type WrAnalysis, type WrContent, type WrEditApplyResult, type WrEditPreview } from '@/lib/api/aicc-writing';
import { Notice, errorText, fieldClass, formatTime } from './shared';
import { Field, clip } from './writing-ui';

interface Props {
  analysis: WrAnalysis;
  content: WrContent;
  canEdit: boolean;
  onOpenVersion: (versionId: string) => void;
  onChanged: () => void;
}

/** Scoped editing with an interpretation preview (F03, AT-W4) and the correction-example form (AT-W10). The model only proposes a plan: the
 *  server checks it, shows exactly which sentences change, and applies nothing until the editor confirms that exact plan. Applying creates a NEW
 *  draft version in which every untouched sentence is byte-identical; it must be validated and reviewed again, and is never approved automatically. */
export default function WritingEditPanel({ analysis, content, canEdit, onOpenVersion, onChanged }: Props) {
  const [instruction, setInstruction] = useState('');
  const [preview, setPreview] = useState<WrEditPreview | null>(null);
  const [understood, setUnderstood] = useState(false);
  const [applied, setApplied] = useState<WrEditApplyResult | null>(null);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [example, setExample] = useState({ before: '', after: '', ruleIds: '', note: '' });
  const [exampleMessage, setExampleMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);

  const hasAnswer = (content.modelAnswer?.sentences?.length ?? 0) > 0;
  const canPreview = canEdit && hasAnswer && instruction.trim().length > 0 && !busy;
  const pending = analysis.previews.filter((p) => p.status === 'pending' && p.id !== preview?.id);

  async function makePreview() {
    setBusy(true);
    setMessage(null);
    setApplied(null);
    setUnderstood(false);
    try {
      const p = await aiccWritingApi.editPreview(analysis.versionId, instruction.trim());
      setPreview(p);
      setMessage(
        p.status === 'pending'
          ? { tone: 'ok', text: 'Read the interpretation and the highlighted changes. Nothing has changed yet.' }
          : { tone: 'error', text: `The plan cannot be applied: ${p.problems.join(' ')}` },
      );
      onChanged();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  async function apply() {
    if (!preview) return;
    setBusy(true);
    setMessage(null);
    try {
      const result = await aiccWritingApi.editApply(analysis.versionId, preview.id);
      setApplied(result);
      setPreview(null);
      setUnderstood(false);
      setExample((x) => ({
        ...x,
        before: result.diff.map((d) => d.before ?? '').filter(Boolean).join(' '),
        after: result.diff.map((d) => d.after ?? '').filter(Boolean).join(' '),
      }));
      setMessage({ tone: 'ok', text: `Version ${result.version.versionNumber} was created as a draft. ${result.nextStep}` });
      onChanged();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  async function saveExample() {
    setBusy(true);
    setExampleMessage(null);
    try {
      await aiccWritingApi.saveExample({
        profession: content.profession ?? analysis.profession ?? '',
        letterType: content.letterType ?? '',
        ruleIds: example.ruleIds.split(',').map((r) => r.trim()).filter(Boolean),
        before: example.before,
        after: example.after,
        note: example.note.trim() || undefined,
        sourceVersionId: analysis.versionId,
      });
      setExampleMessage({ tone: 'ok', text: 'Proposed as an example. A Super Admin approves it before it is shown to the generator; it is never a rule.' });
    } catch (e) {
      setExampleMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Scoped edit</CardTitle>
        <CardDescription>
          Write the change in Arabic or English, for example &quot;shorten only the introduction&quot;. You see the English interpretation and the exact sentences it will change
          before anything is applied. Unrelated sentences stay identical, and the result is a new draft that must be validated and reviewed again.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        {!hasAnswer ? <p className="text-admin-fg-muted">This version has no model answer sentences to edit yet.</p> : null}
        <Field label="Instruction" hint="Paid model call: it needs the generation switch and the Writing paid-calls switch on the readiness banner.">
          <textarea
            dir="auto"
            className={`${fieldClass} h-20`}
            value={instruction}
            maxLength={1500}
            onChange={(e) => setInstruction(e.target.value)}
            disabled={!canEdit || !hasAnswer}
          />
        </Field>
        <div className="flex flex-wrap gap-2">
          <Button size="sm" disabled={!canPreview} loading={busy && !preview} onClick={() => void makePreview()}>
            Preview the edit
          </Button>
        </div>
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

        {pending.length > 0 ? (
          <div>
            <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Earlier previews of this version, not yet applied</p>
            <ul className="space-y-1">
              {pending.map((p) => (
                <li key={p.id} className="flex flex-wrap items-center gap-2">
                  <Badge variant="info" size="sm">pending</Badge>
                  <span>{clip(p.interpretationEnglish || p.instruction, 110)}</span>
                  <span className="text-xs text-admin-fg-muted">{formatTime(p.createdAt)}</span>
                  <Button
                    size="sm"
                    variant="ghost"
                    onClick={() => {
                      setPreview(p);
                      setUnderstood(false);
                      setApplied(null);
                    }}
                  >
                    Review it
                  </Button>
                </li>
              ))}
            </ul>
          </div>
        ) : null}

        {preview ? (
          <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
            <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Understood as</p>
            <p className="text-base">{preview.interpretationEnglish || 'No interpretation was given.'}</p>
            <p className="text-xs text-admin-fg-muted">
              Operation: {preview.operation || 'none'}. Body {preview.wordsBefore} to {preview.wordsAfter} words. Produced by {preview.provider} / {preview.model}.
            </p>
            {preview.problems.map((p) => (
              <Notice key={p} tone="error">
                {p}
              </Notice>
            ))}
            {preview.warnings.map((p) => (
              <Notice key={p} tone="info">
                {p}
              </Notice>
            ))}
            <ul className="space-y-2">
              {preview.spans.map((s) => (
                <li key={`${s.id}-${s.change}`} className="rounded-admin-lg border border-admin-border p-2">
                  <span className="mb-1 flex items-center gap-2">
                    <Badge variant={s.change === 'deleted' ? 'danger' : s.change === 'inserted' ? 'success' : 'warning'} size="sm">
                      {s.change}
                    </Badge>
                    <span className="font-mono text-xs">{s.id}</span>
                    <span className="text-xs text-admin-fg-muted">{s.paragraphRole}</span>
                  </span>
                  {s.currentText ? <p className="line-through decoration-red-500/60">{s.currentText}</p> : null}
                  {s.proposedText ? <p className="text-green-800 dark:text-green-300">{s.proposedText}</p> : null}
                </li>
              ))}
            </ul>
            {preview.status === 'pending' && canEdit ? (
              <div className="flex flex-wrap items-center gap-3">
                <label className="flex items-center gap-2 text-xs font-medium text-admin-fg-muted">
                  <input type="checkbox" checked={understood} onChange={(e) => setUnderstood(e.target.checked)} />
                  This is what I meant, and these are the only sentences I want changed
                </label>
                <Button size="sm" disabled={!understood || busy} loading={busy} onClick={() => void apply()}>
                  Apply this exact edit as a new version
                </Button>
              </div>
            ) : null}
          </div>
        ) : null}

        {applied ? (
          <div className="space-y-1 rounded-admin-lg border border-admin-border p-3">
            <p>
              <Badge variant={applied.untouchedIdentical ? 'success' : 'danger'}>
                {applied.untouchedIdentical ? `${applied.untouchedSentences} untouched sentence(s) are byte-identical` : 'untouched sentences DIFFER'}
              </Badge>{' '}
              Body {applied.wordsBefore} to {applied.wordsAfter} words. A correction record was kept with the diff.
            </p>
            <Button size="sm" variant="outline" onClick={() => onOpenVersion(applied.version.id)}>
              Open version {applied.version.versionNumber}
            </Button>
          </div>
        ) : null}

        <div className="space-y-2 border-t border-admin-border pt-3">
          <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Keep a correction as an example</p>
          <p className="text-xs text-admin-fg-muted">
            An example is style guidance for the generator, tagged with the profession, letter type and rule ids, and traced by its id when it is used. It is never a rule:
            promoting one to a rule is a note for the Knowledge area and activates nothing here.
          </p>
          <div className="grid gap-2 md:grid-cols-2">
            <Field label="Before">
              <textarea className={`${fieldClass} h-16`} value={example.before} onChange={(e) => setExample((x) => ({ ...x, before: e.target.value }))} maxLength={4000} />
            </Field>
            <Field label="After (approved wording)">
              <textarea className={`${fieldClass} h-16`} value={example.after} onChange={(e) => setExample((x) => ({ ...x, after: e.target.value }))} maxLength={4000} />
            </Field>
            <Field label="Rule ids touched (comma separated)">
              <input className={fieldClass} value={example.ruleIds} onChange={(e) => setExample((x) => ({ ...x, ruleIds: e.target.value }))} />
            </Field>
            <Field label="Note (optional)">
              <input className={fieldClass} value={example.note} maxLength={1000} onChange={(e) => setExample((x) => ({ ...x, note: e.target.value }))} />
            </Field>
          </div>
          <Button size="sm" variant="outline" disabled={!canEdit || busy || !example.before.trim() || !example.after.trim()} onClick={() => void saveExample()}>
            Propose as an example
          </Button>
          {exampleMessage ? <Notice tone={exampleMessage.tone}>{exampleMessage.text}</Notice> : null}
        </div>
      </CardContent>
    </Card>
  );
}
