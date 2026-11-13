'use client';

import { useRef, useState } from 'react';
import { Plus, Trash2 } from 'lucide-react';
import { Button } from '@/components/admin/ui/button';
import type { QaDefectInput } from '@/lib/api/aicc-qa';
import { Notice, fieldClass } from './shared';
import { Field, QA_CATEGORIES, QA_SKILLS } from './qa-lab-shared';

export interface CaseFormOutput {
  name: string;
  skill: string;
  profession?: string;
  assetType: string;
  contentJson: string;
  isClean: boolean;
  isCanary: boolean;
  notes?: string;
  correctedContentJson?: string;
  expectedDefects: QaDefectInput[];
}

interface DefectRow {
  key: number;
  category: string;
  severity: string;
  anchor: string;
  description: string;
  machineCheckable: boolean;
}

const asText = (value: unknown): string => (typeof value === 'string' ? value : '');

/**
 * One form for a golden case (planted-defect or clean) and for a manual regression case. The content is pasted JSON. Writing content needs a top-level
 * "letterType" and Speaking content a "cardType", so the reviewers can be grounded in the right rulebook. Cases are visible to admins only and are never shown to
 * builder agents.
 */
export default function QaCaseForm({
  mode,
  busy,
  onSubmit,
}: {
  mode: 'golden' | 'regression';
  busy: boolean;
  /** Resolves true when the case was saved (the form then clears itself). */
  onSubmit: (value: CaseFormOutput) => Promise<boolean>;
}) {
  const nextKey = useRef(1);
  const newRow = (): DefectRow => ({ key: nextKey.current++, category: 'clinical_error', severity: 'critical', anchor: '', description: '', machineCheckable: false });
  const [name, setName] = useState('');
  const [skill, setSkill] = useState<string>('writing');
  const [profession, setProfession] = useState('');
  const [assetType, setAssetType] = useState('');
  const [kind, setKind] = useState<'planted' | 'clean'>('planted');
  const [isCanary, setIsCanary] = useState(false);
  const [contentJson, setContentJson] = useState('');
  const [corrected, setCorrected] = useState('');
  const [notes, setNotes] = useState('');
  const [defects, setDefects] = useState<DefectRow[]>(() => [newRow()]);
  const [paste, setPaste] = useState('');
  const [error, setError] = useState<string | null>(null);

  const id = (suffix: string) => `qa-${mode}-${suffix}`;
  const clean = mode === 'golden' && kind === 'clean';

  function patch(key: number, change: Partial<DefectRow>) {
    setDefects((rows) => rows.map((row) => (row.key === key ? { ...row, ...change } : row)));
  }

  function fillFromPaste() {
    setError(null);
    try {
      const parsed: unknown = JSON.parse(paste);
      if (parsed === null || typeof parsed !== 'object' || Array.isArray(parsed)) throw new Error('not an object');
      const o = parsed as Record<string, unknown>;
      if (asText(o.name)) setName(asText(o.name));
      if (asText(o.skill)) setSkill(asText(o.skill));
      if (asText(o.profession)) setProfession(asText(o.profession));
      if (asText(o.assetType)) setAssetType(asText(o.assetType));
      const content = o.contentJson ?? o.content;
      if (typeof content === 'string') setContentJson(content);
      else if (content !== undefined) setContentJson(JSON.stringify(content, null, 2));
      const fixed = o.correctedContentJson ?? o.correctedContent;
      if (typeof fixed === 'string') setCorrected(fixed);
      else if (fixed !== undefined) setCorrected(JSON.stringify(fixed, null, 2));
      if (typeof o.isClean === 'boolean') setKind(o.isClean ? 'clean' : 'planted');
      if (typeof o.isCanary === 'boolean') setIsCanary(o.isCanary);
      if (asText(o.notes)) setNotes(asText(o.notes));
      if (Array.isArray(o.expectedDefects)) {
        setDefects(
          o.expectedDefects.map((raw): DefectRow => {
            const d = (raw ?? {}) as Record<string, unknown>;
            return {
              key: nextKey.current++,
              category: asText(d.category) || 'other',
              severity: asText(d.severity) || 'high',
              anchor: asText(d.anchor),
              description: asText(d.description),
              machineCheckable: d.machineCheckable === true,
            };
          }),
        );
      }
    } catch {
      setError('That is not a valid JSON object. Paste one object with the fields of a case.');
    }
  }

  async function submit() {
    setError(null);
    try {
      JSON.parse(contentJson);
    } catch {
      setError('The content must be valid JSON.');
      return;
    }
    if (mode === 'regression' && corrected.trim()) {
      try {
        JSON.parse(corrected);
      } catch {
        setError('The corrected content must be valid JSON.');
        return;
      }
    }

    const expectedDefects: QaDefectInput[] = clean
      ? []
      : defects
          .filter((row) => row.description.trim().length > 0)
          .map((row) => ({
            category: row.category,
            severity: row.severity,
            anchor: row.anchor.trim() || undefined,
            description: row.description.trim(),
            machineCheckable: row.machineCheckable,
          }));
    const saved = await onSubmit({
      name: name.trim(),
      skill,
      profession: profession.trim() || undefined,
      assetType: assetType.trim(),
      contentJson,
      isClean: clean,
      isCanary: !clean && mode === 'golden' && isCanary,
      notes: notes.trim() || undefined,
      correctedContentJson: mode === 'regression' && corrected.trim() ? corrected : undefined,
      expectedDefects,
    });
    if (saved) {
      setName('');
      setContentJson('');
      setCorrected('');
      setNotes('');
      setPaste('');
      setIsCanary(false);
      setDefects([newRow()]);
    }
  }

  return (
    <form
      className="space-y-4"
      onSubmit={(e) => {
        e.preventDefault();
        void submit();
      }}
    >
      {error ? <Notice tone="error">{error}</Notice> : null}

      <details className="rounded-admin-lg border border-admin-border p-3">
        <summary className="cursor-pointer text-sm font-medium">Paste a whole case as JSON</summary>
        <div className="mt-3 space-y-2">
          <p className="text-xs text-admin-fg-muted">
            One object with name, skill, profession, assetType, content (an object, or a JSON string in contentJson), isClean, isCanary
            {mode === 'regression' ? ', correctedContent' : ''} and expectedDefects (each with category, severity, anchor, description, machineCheckable).
          </p>
          <textarea
            id={id('paste')}
            aria-label="Case as JSON"
            className={`${fieldClass} font-mono`}
            rows={5}
            value={paste}
            onChange={(e) => setPaste(e.target.value)}
          />
          <Button type="button" variant="outline" size="sm" onClick={fillFromPaste} disabled={busy || paste.trim().length === 0}>
            Fill the form from this JSON
          </Button>
        </div>
      </details>

      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Name" htmlFor={id('name')}>
          <input id={id('name')} className={fieldClass} value={name} maxLength={200} onChange={(e) => setName(e.target.value)} required />
        </Field>
        <Field label="Skill" htmlFor={id('skill')}>
          <select id={id('skill')} className={fieldClass} value={skill} onChange={(e) => setSkill(e.target.value)}>
            {QA_SKILLS.map((s) => (
              <option key={s} value={s}>
                {s}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Profession" htmlFor={id('profession')} hint="For example Medicine, Nursing, Pharmacy. Blank = Medicine rules.">
          <input id={id('profession')} className={fieldClass} value={profession} maxLength={32} onChange={(e) => setProfession(e.target.value)} />
        </Field>
        <Field label="What the content is" htmlFor={id('assetType')} hint="For example case_notes, model_answer, speaking_card.">
          <input id={id('assetType')} className={fieldClass} value={assetType} maxLength={48} onChange={(e) => setAssetType(e.target.value)} required />
        </Field>
        {mode === 'golden' ? (
          <>
            <Field label="Kind" htmlFor={id('kind')}>
              <select id={id('kind')} className={fieldClass} value={kind} onChange={(e) => setKind(e.target.value as 'planted' | 'clean')}>
                <option value="planted">Planted defect(s)</option>
                <option value="clean">Clean case (no defect)</option>
              </select>
            </Field>
            <div className="flex items-end pb-1.5">
              <label className="flex items-center gap-2 text-sm">
                <input type="checkbox" checked={isCanary && !clean} disabled={clean} onChange={(e) => setIsCanary(e.target.checked)} />
                Canary: a planted defect kept to watch live reviewer detection over time
              </label>
            </div>
          </>
        ) : null}
      </div>

      <Field
        label={mode === 'regression' ? 'Fixture content (JSON of the version that held the defect)' : 'Content (JSON)'}
        htmlFor={id('content')}
        hint="Reviewers see only this content, never the list of planted defects."
      >
        <textarea id={id('content')} className={`${fieldClass} font-mono`} rows={10} value={contentJson} onChange={(e) => setContentJson(e.target.value)} required />
      </Field>

      {mode === 'regression' ? (
        <Field
          label="Corrected content (optional JSON)"
          htmlFor={id('corrected')}
          hint="When given, an evaluation also runs the corrected version as a clean case: the fixture must reproduce the defect and the correction must pass."
        >
          <textarea id={id('corrected')} className={`${fieldClass} font-mono`} rows={6} value={corrected} onChange={(e) => setCorrected(e.target.value)} />
        </Field>
      ) : null}

      {!clean ? (
        <fieldset className="space-y-2">
          <legend className="text-xs font-medium text-admin-fg-muted">Planted defects the reviewers should find</legend>
          {defects.map((row, index) => (
            <div key={row.key} className="grid gap-2 rounded-admin-lg border border-admin-border p-2 sm:grid-cols-12">
              <div className="sm:col-span-3">
                <label className="sr-only" htmlFor={id(`cat-${row.key}`)}>
                  Category of defect {index + 1}
                </label>
                <select id={id(`cat-${row.key}`)} className={fieldClass} value={row.category} onChange={(e) => patch(row.key, { category: e.target.value })}>
                  {QA_CATEGORIES.map((c) => (
                    <option key={c} value={c}>
                      {c.replace(/_/g, ' ')}
                    </option>
                  ))}
                </select>
              </div>
              <div className="sm:col-span-2">
                <label className="sr-only" htmlFor={id(`sev-${row.key}`)}>
                  Severity of defect {index + 1}
                </label>
                <select id={id(`sev-${row.key}`)} className={fieldClass} value={row.severity} onChange={(e) => patch(row.key, { severity: e.target.value })}>
                  <option value="critical">critical</option>
                  <option value="high">high</option>
                  <option value="medium">medium</option>
                  <option value="low">low</option>
                </select>
              </div>
              <div className="sm:col-span-3">
                <label className="sr-only" htmlFor={id(`anc-${row.key}`)}>
                  Location of defect {index + 1}
                </label>
                <input
                  id={id(`anc-${row.key}`)}
                  className={fieldClass}
                  placeholder="Location, e.g. notes[1] (optional)"
                  value={row.anchor}
                  maxLength={256}
                  onChange={(e) => patch(row.key, { anchor: e.target.value })}
                />
              </div>
              <div className="sm:col-span-4">
                <label className="sr-only" htmlFor={id(`desc-${row.key}`)}>
                  Description of defect {index + 1}
                </label>
                <input
                  id={id(`desc-${row.key}`)}
                  className={fieldClass}
                  placeholder="What is wrong"
                  value={row.description}
                  maxLength={500}
                  onChange={(e) => patch(row.key, { description: e.target.value })}
                />
              </div>
              <div className="flex items-center justify-between gap-2 sm:col-span-12">
                <label className="flex items-center gap-2 text-xs">
                  <input type="checkbox" checked={row.machineCheckable} onChange={(e) => patch(row.key, { machineCheckable: e.target.checked })} />
                  Machine-checkable: the code validators must catch this one (give its location, because validators report under the category &quot;other&quot;)
                </label>
                <Button
                  type="button"
                  variant="ghost"
                  size="sm"
                  aria-label={`Remove defect ${index + 1}`}
                  disabled={defects.length === 1}
                  onClick={() => setDefects((rows) => rows.filter((r) => r.key !== row.key))}
                >
                  <Trash2 className="h-4 w-4" aria-hidden="true" />
                </Button>
              </div>
            </div>
          ))}
          <Button type="button" variant="outline" size="sm" onClick={() => setDefects((rows) => [...rows, newRow()])} disabled={defects.length >= 50}>
            <Plus className="h-4 w-4" aria-hidden="true" />
            Add a defect
          </Button>
        </fieldset>
      ) : null}

      <Field label="Notes (optional)" htmlFor={id('notes')}>
        <textarea id={id('notes')} className={fieldClass} rows={2} value={notes} maxLength={2000} onChange={(e) => setNotes(e.target.value)} />
      </Field>

      <Button type="submit" disabled={busy || name.trim().length === 0 || contentJson.trim().length === 0}>
        {mode === 'golden' ? 'Save this case' : 'Save this regression case'}
      </Button>
    </form>
  );
}
