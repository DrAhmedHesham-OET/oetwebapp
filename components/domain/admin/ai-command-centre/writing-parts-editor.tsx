'use client';

import { useState } from 'react';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi } from '@/lib/api/ai-command-centre';
import type { WrAnalysis, WrContent } from '@/lib/api/aicc-writing';
import { errorText, fieldClass } from './shared';
import { CaseNotesPart, ModelAnswerPart } from './writing-parts-lists';
import { PartSection, isObject, linesOf, objectOf, setText, type JsonObject, type PartContext, type PartMessage } from './writing-parts-shared';
import { Field } from './writing-ui';

interface Props {
  analysis: WrAnalysis;
  content: WrContent;
  canEdit: boolean;
  onOpenVersion: (versionId: string) => void;
  onChanged: () => void;
}

/** The writing task the candidate sees: the instruction, the writer's role, today's date and the purpose. Only `task` is replaced. */
function TaskPart({ content, ctx }: { content: WrContent; ctx: PartContext }) {
  const [t, setT] = useState({
    instruction: content.task?.instruction ?? '',
    writerRole: content.task?.writerRole ?? '',
    todayDate: content.task?.todayDate ?? '',
    purpose: content.task?.purpose ?? '',
  });
  const disabled = !ctx.canEdit;
  return (
    <PartSection
      partKey="task"
      title="Writing task"
      hint="What the candidate is asked to write. The case notes, recipient and model answer are not touched."
      ctx={ctx}
      valid={t.instruction.trim().length > 0}
      onSave={() =>
        void ctx.save('task', 'Writing task', (root) => {
          const task = objectOf(root.task);
          task.instruction = t.instruction.trim();
          setText(task, 'writerRole', t.writerRole);
          setText(task, 'todayDate', t.todayDate);
          setText(task, 'purpose', t.purpose);
          root.task = task;
        })
      }
    >
      <Field label="Task instruction">
        <textarea dir="auto" className={`${fieldClass} h-24`} maxLength={2000} value={t.instruction} disabled={disabled} onChange={(e) => setT((x) => ({ ...x, instruction: e.target.value }))} />
      </Field>
      <div className="grid gap-2 md:grid-cols-3">
        <Field label="Writing as (role)">
          <input className={fieldClass} value={t.writerRole} disabled={disabled} onChange={(e) => setT((x) => ({ ...x, writerRole: e.target.value }))} />
        </Field>
        <Field label="Today's date in the task">
          <input className={fieldClass} value={t.todayDate} disabled={disabled} onChange={(e) => setT((x) => ({ ...x, todayDate: e.target.value }))} />
        </Field>
        <Field label="Purpose">
          <input className={fieldClass} value={t.purpose} disabled={disabled} onChange={(e) => setT((x) => ({ ...x, purpose: e.target.value }))} />
        </Field>
      </div>
    </PartSection>
  );
}

/** The recipient block: who the letter goes to, whether they know the patient, and the address lines. Only `recipient` is replaced. */
function RecipientPart({ content, ctx }: { content: WrContent; ctx: PartContext }) {
  const r = content.recipient;
  const [f, setF] = useState({
    name: r?.name ?? '',
    role: r?.role ?? '',
    knows: r?.knowsPatient === true ? 'yes' : r?.knowsPatient === false ? 'no' : 'unknown',
    address: (r?.address ?? []).join('\n'),
  });
  const disabled = !ctx.canEdit;
  return (
    <PartSection
      partKey="recipient"
      title="Recipient block"
      hint="Who the letter is addressed to. The writing task, case notes and model answer are not touched."
      ctx={ctx}
      valid
      onSave={() =>
        void ctx.save('recipient', 'Recipient block', (root) => {
          const recipient = objectOf(root.recipient);
          setText(recipient, 'name', f.name);
          setText(recipient, 'role', f.role);
          if (f.knows === 'yes') recipient.knowsPatient = true;
          else if (f.knows === 'no') recipient.knowsPatient = false;
          else delete recipient.knowsPatient;
          const address = linesOf(f.address);
          if (address.length > 0) recipient.address = address;
          else delete recipient.address;
          root.recipient = recipient;
        })
      }
    >
      <div className="grid gap-2 md:grid-cols-3">
        <Field label="Name">
          <input className={fieldClass} value={f.name} disabled={disabled} onChange={(e) => setF((x) => ({ ...x, name: e.target.value }))} />
        </Field>
        <Field label="Role">
          <input className={fieldClass} value={f.role} disabled={disabled} onChange={(e) => setF((x) => ({ ...x, role: e.target.value }))} />
        </Field>
        <Field label="Does the recipient know the patient?">
          <select className={fieldClass} value={f.knows} disabled={disabled} onChange={(e) => setF((x) => ({ ...x, knows: e.target.value }))}>
            <option value="unknown">Not stated</option>
            <option value="yes">Yes</option>
            <option value="no">No</option>
          </select>
        </Field>
      </div>
      <Field label="Address lines (one per line)">
        <textarea dir="auto" className={`${fieldClass} h-24`} value={f.address} disabled={disabled} onChange={(e) => setF((x) => ({ ...x, address: e.target.value }))} />
      </Field>
    </PartSection>
  );
}

/** Direct editing of the four parts of a Writing task, each on its own (owner brief 17 Nov 2026, section 02: "each editable independently"). A save reads the
 *  latest saved version, replaces only the part you edited, keeps every other property byte for byte, and stores a NEW draft version: versions are never changed
 *  in place. Later saves build on the version this editor just created, so editing the task and then the case notes keeps both edits. The new version must be
 *  validated and reviewed again; nothing is approved automatically. */
export default function WritingPartsEditor({ analysis, content, canEdit, onOpenVersion, onChanged }: Props) {
  const [latest, setLatest] = useState({ id: analysis.versionId, number: analysis.versionNumber });
  const [busyKey, setBusyKey] = useState<string | null>(null);
  const [message, setMessage] = useState<PartMessage | null>(null);

  async function save(key: string, label: string, mutate: (root: JsonObject) => void): Promise<boolean> {
    setBusyKey(key);
    setMessage(null);
    try {
      // The stored content of the latest version, so private keys (_generation, _import) and every other part survive untouched.
      const stored = await aiCommandCentreApi.version(latest.id);
      const parsed: unknown = JSON.parse(stored.contentJson);
      if (!isObject(parsed)) throw new Error('The saved content is not a JSON object, so it cannot be edited here.');
      mutate(parsed);
      const created = await aiCommandCentreApi.addVersion(analysis.assetId, JSON.stringify(parsed));
      setLatest({ id: created.id, number: created.versionNumber });
      setMessage({ key, tone: 'ok', text: `${label} saved as version ${created.versionNumber} (a draft). Validate and review it again before it can be approved.` });
      onChanged();
      return true;
    } catch (e) {
      setMessage({ key, tone: 'error', text: errorText(e) });
      return false;
    } finally {
      setBusyKey(null);
    }
  }

  const ctx: PartContext = { canEdit, busyKey, message, save };

  return (
    <Card>
      <CardHeader>
        <CardTitle>Edit directly</CardTitle>
        <CardDescription>
          Four independent editors. Each saves only its own part as a new draft version (a saved version is never changed). Saving one part leaves the others exactly as they were. After saving,
          run the validators and review the new version again.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        <div className="flex flex-wrap items-center gap-2 text-xs text-admin-fg-muted">
          <span>Saves go on top of version {latest.number}.</span>
          {latest.id !== analysis.versionId ? (
            <Button type="button" size="sm" variant="outline" className="min-h-11" onClick={() => onOpenVersion(latest.id)}>
              Open version {latest.number}
            </Button>
          ) : null}
        </div>
        <TaskPart content={content} ctx={ctx} />
        <RecipientPart content={content} ctx={ctx} />
        <CaseNotesPart content={content} ctx={ctx} />
        <ModelAnswerPart content={content} ctx={ctx} />
      </CardContent>
    </Card>
  );
}
