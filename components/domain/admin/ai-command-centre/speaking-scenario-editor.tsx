'use client';

import { useState, type ReactNode } from 'react';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi } from '@/lib/api/ai-command-centre';
import { SP_DISCLOSURES, speakingApi, type SpAnalysis } from '@/lib/api/aicc-speaking';
import { Notice, errorText, fieldClass } from './shared';
import SpeakingAnalysisView from './speaking-analysis';
import { CARD_TYPES, PROFESSIONS, fromLines, newId, toLines } from './speaking-shared';

interface TaskRow { id: string; text: string }
interface PromptRow { id: string; text: string; covers: string[] }
/** `alsoAccept` is one equivalent question or topic per line; `purpose` says why the fact exists (required for a "never" fact). */
interface FactRow { id: string; fact: string; disclosure: string; trigger: string; keywords: string; purpose: string; alsoAccept: string }

interface EditorState {
  cardType: string;
  profession: string;
  title: string;
  topic: string;
  setting: string;
  difficulty: string;
  objectives: string;
  coreSummary: string;
  coreFacts: string;
  candSetting: string;
  candRole: string;
  candPatient: string;
  candName: string;
  candAge: string;
  candBackground: string;
  tasks: TaskRow[];
  intBackground: string;
  prompts: PromptRow[];
  pType: string;
  stance: string;
  style: string;
  literacy: string;
  pName: string;
  pAge: string;
  opening: string;
  fears: string;
  resistance: string;
  softening: string;
  progress: string;
  ending: string;
  safetyNet: string;
  branches: string;
  facts: FactRow[];
  prohibited: string;
  noCoaching: boolean;
  resistanceLevel: string;
}

type Obj = Record<string, unknown>;

const isObj = (v: unknown): v is Obj => typeof v === 'object' && v !== null && !Array.isArray(v);
const str = (v: unknown): string => (typeof v === 'string' ? v : typeof v === 'number' ? String(v) : '');
const arr = (v: unknown): unknown[] => (Array.isArray(v) ? v : []);
const obj = (v: unknown): Obj => (isObj(v) ? v : {});

function makeId(): string {
  try {
    return crypto.randomUUID().replace(/-/g, '');
  } catch {
    return `${Date.now().toString(16)}${Math.random().toString(16).slice(2, 10)}`;
  }
}

export const BLANK_SCENARIO = {
  cardType: 'first_visit',
  profession: '',
  title: '',
  topic: '',
  setting: '',
  difficulty: 'core',
  objectives: [],
  clinicalCore: { summary: '', keyFacts: [] },
  candidateCard: {
    setting: '',
    candidateRole: '',
    patient: '',
    background: '',
    tasks: [
      { id: 't1', text: '' },
      { id: 't2', text: '' },
      { id: 't3', text: '' },
    ],
  },
  interlocutorCard: { background: '', prompts: [{ id: 'p1', text: '', coversTaskIds: ['t1', 't2', 't3'] }] },
  persona: {
    patientOrRelative: 'patient',
    emotionalStance: '',
    communicationStyle: '',
    healthLiteracy: '',
    name: '',
    age: '',
    openingLine: '',
    fears: [],
    resistancePoints: [],
    softeningConditions: [],
    expectedProgress: '',
    ending: '',
    safetyNet: '',
    branches: [],
  },
  hiddenFacts: [],
  behaviour: { prohibitedActions: [], examMode: { noCoaching: true }, teachingMode: { supportLines: [] } },
};

function parse(json: string): { state: EditorState; original: Obj } | null {
  let root: unknown;
  try {
    root = JSON.parse(json);
  } catch {
    return null;
  }

  if (!isObj(root)) return null;
  const cand = obj(root.candidateCard);
  const inter = obj(root.interlocutorCard);
  const persona = obj(root.persona);
  const behaviour = obj(root.behaviour);
  const core = obj(root.clinicalCore);
  const tasks: TaskRow[] = arr(cand.tasks).map((t, i) => (isObj(t) ? { id: str(t.id) || `t${i + 1}`, text: str(t.text) } : { id: `t${i + 1}`, text: str(t) }));
  const prompts: PromptRow[] = arr(inter.prompts).map((p, i) =>
    isObj(p) ? { id: str(p.id) || `p${i + 1}`, text: str(p.text), covers: arr(p.coversTaskIds).map(str).filter(Boolean) } : { id: `p${i + 1}`, text: str(p), covers: [] },
  );
  const facts: FactRow[] = arr(root.hiddenFacts).map((f, i) =>
    isObj(f)
      ? {
          id: str(f.id) || `f${i + 1}`,
          fact: str(f.fact) || str(f.text),
          disclosure: str(f.disclosure) || 'open_question',
          trigger: str(f.trigger),
          keywords: arr(f.keywords).map(str).filter(Boolean).join(', '),
          purpose: str(f.purpose),
          alsoAccept: fromLines(f.alsoAccept),
        }
      : { id: `f${i + 1}`, fact: str(f), disclosure: 'open_question', trigger: '', keywords: '', purpose: '', alsoAccept: '' },
  );

  return {
    original: root,
    state: {
      cardType: str(root.cardType) || 'first_visit',
      profession: str(root.profession),
      title: str(root.title),
      topic: str(root.topic),
      setting: str(root.setting),
      difficulty: str(root.difficulty) || 'core',
      objectives: fromLines(root.objectives),
      coreSummary: str(core.summary),
      coreFacts: fromLines(core.keyFacts),
      candSetting: str(cand.setting),
      candRole: str(cand.candidateRole),
      candPatient: str(cand.patient),
      candName: str(cand.patientName),
      candAge: str(cand.patientAge),
      candBackground: str(cand.background),
      tasks,
      intBackground: str(inter.background),
      prompts,
      pType: str(persona.patientOrRelative) || 'patient',
      stance: str(persona.emotionalStance),
      style: str(persona.communicationStyle),
      literacy: str(persona.healthLiteracy),
      pName: str(persona.name),
      pAge: str(persona.age),
      opening: str(persona.openingLine),
      fears: fromLines(persona.fears),
      resistance: fromLines(persona.resistancePoints),
      softening: fromLines(persona.softeningConditions),
      progress: str(persona.expectedProgress),
      ending: str(persona.ending),
      safetyNet: str(persona.safetyNet),
      branches: fromLines(persona.branches),
      facts,
      prohibited: fromLines(behaviour.prohibitedActions),
      noCoaching: obj(behaviour.examMode).noCoaching !== false,
      resistanceLevel: str(behaviour.resistance),
    },
  };
}

function build(s: EditorState, original: Obj): Obj {
  const core = obj(original.clinicalCore);
  const cand = obj(original.candidateCard);
  const inter = obj(original.interlocutorCard);
  const persona = obj(original.persona);
  const behaviour = obj(original.behaviour);
  const exam = obj(behaviour.examMode);
  const candidateCard: Obj = {
    ...cand,
    setting: s.candSetting.trim(),
    candidateRole: s.candRole.trim(),
    patient: s.candPatient.trim(),
    background: s.candBackground.trim(),
    tasks: s.tasks.map((t) => ({ id: t.id.trim(), text: t.text.trim() })),
  };
  if (s.candName.trim()) candidateCard.patientName = s.candName.trim();
  else delete candidateCard.patientName;
  if (s.candAge.trim()) candidateCard.patientAge = s.candAge.trim();
  else delete candidateCard.patientAge;

  const nextBehaviour: Obj = {
    ...behaviour,
    prohibitedActions: toLines(s.prohibited),
    examMode: { ...exam, noCoaching: s.noCoaching },
  };
  if (s.resistanceLevel) nextBehaviour.resistance = s.resistanceLevel;
  else delete nextBehaviour.resistance;

  // Every persona key the editor does not show is carried over unchanged. The two optional keys are written only when filled in, so an older
  // scenario does not gain empty fields just by being saved.
  const nextPersona: Obj = {
    ...persona,
    patientOrRelative: s.pType,
    emotionalStance: s.stance.trim(),
    communicationStyle: s.style.trim(),
    healthLiteracy: s.literacy.trim(),
    name: s.pName.trim(),
    age: s.pAge.trim(),
    openingLine: s.opening.trim(),
    fears: toLines(s.fears),
    resistancePoints: toLines(s.resistance),
    softeningConditions: toLines(s.softening),
    expectedProgress: s.progress.trim(),
    ending: s.ending.trim(),
  };
  if (s.safetyNet.trim()) nextPersona.safetyNet = s.safetyNet.trim();
  else delete nextPersona.safetyNet;
  const branches = toLines(s.branches);
  if (branches.length > 0) nextPersona.branches = branches;
  else delete nextPersona.branches;

  return {
    ...original,
    cardType: s.cardType.trim(),
    scenarioId: str(original.scenarioId) || makeId(),
    templateId: str(original.templateId) || 'aicc.speaking.card.v1',
    profession: s.profession.trim(),
    title: s.title.trim(),
    topic: s.topic.trim(),
    setting: s.setting.trim(),
    difficulty: s.difficulty,
    objectives: toLines(s.objectives),
    clinicalCore: { ...core, summary: s.coreSummary.trim(), keyFacts: toLines(s.coreFacts) },
    candidateCard,
    interlocutorCard: {
      ...inter,
      background: s.intBackground.trim(),
      prompts: s.prompts.map((p) => ({ id: p.id.trim(), text: p.text.trim(), coversTaskIds: p.covers })),
    },
    persona: nextPersona,
    hiddenFacts: s.facts.map((f) => {
      const fact: Obj = {
        id: f.id.trim(),
        fact: f.fact.trim(),
        disclosure: f.disclosure,
        trigger: f.trigger.trim(),
        keywords: f.keywords
          .split(',')
          .map((k) => k.trim())
          .filter(Boolean),
      };
      if (f.purpose.trim()) fact.purpose = f.purpose.trim();
      const alsoAccept = toLines(f.alsoAccept);
      if (alsoAccept.length > 0) fact.alsoAccept = alsoAccept;
      return fact;
    }),
    behaviour: nextBehaviour,
  };
}

function Field({ label, hint, children }: { label: string; hint?: string; children: ReactNode }) {
  return (
    <label className="block text-xs font-medium text-admin-fg-muted">
      {label}
      <span className="mt-1 block">{children}</span>
      {hint ? <span className="mt-0.5 block font-normal">{hint}</span> : null}
    </label>
  );
}

function Txt({ value, onChange, maxLength = 256, placeholder }: { value: string; onChange: (v: string) => void; maxLength?: number; placeholder?: string }) {
  return <input className={fieldClass} value={value} maxLength={maxLength} placeholder={placeholder} onChange={(e) => onChange(e.target.value)} />;
}

function Area({ value, onChange, rows = 3, maxLength = 4000 }: { value: string; onChange: (v: string) => void; rows?: number; maxLength?: number }) {
  return <textarea className={fieldClass} rows={rows} value={value} maxLength={maxLength} onChange={(e) => onChange(e.target.value)} />;
}

function Section({ title, description, children }: { title: string; description?: string; children: ReactNode }) {
  return (
    <section className="space-y-2 rounded-admin-lg border border-admin-border p-3">
      <h4 className="text-sm font-semibold text-admin-fg-default">{title}</h4>
      {description ? <p className="text-xs text-admin-fg-muted">{description}</p> : null}
      {children}
    </section>
  );
}

/** Structured editor for one scenario record: both cards, the persona, hidden facts with their disclosure rules and Exam Mode. It edits a copy: saving
 *  always creates a NEW immutable version (or a new asset) that then travels the validate, review, approve path. Checking is an explicit button. */
export default function SpeakingScenarioEditor({
  assetId,
  initialJson,
  canEdit,
  onSaved,
}: {
  assetId?: string;
  initialJson: string;
  canEdit: boolean;
  onSaved: (assetId: string, versionId: string | null) => void;
}) {
  const [parsed] = useState(() => parse(initialJson));
  const [state, setState] = useState<EditorState | null>(parsed?.state ?? null);
  const [analysis, setAnalysis] = useState<SpAnalysis | null>(null);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [busy, setBusy] = useState(false);
  const [second, setSecond] = useState(false);

  if (!state || !parsed) {
    return <Notice tone="error">This version&apos;s content is not a JSON object the editor can read.</Notice>;
  }

  const original = parsed.original;
  const set = <K extends keyof EditorState>(key: K, value: EditorState[K]) => setState((cur) => (cur ? { ...cur, [key]: value } : cur));
  const taskIds = state.tasks.map((t) => t.id);

  async function check() {
    if (!state) return;
    setBusy(true);
    setMessage(null);
    try {
      setAnalysis(await speakingApi.preview(JSON.stringify(build(state, original)), state.profession));
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  async function save() {
    if (!state) return;
    if (!state.profession.trim()) {
      setMessage({ tone: 'error', text: 'Choose a profession before saving. No profession is used by default.' });
      return;
    }
    setBusy(true);
    setMessage(null);
    try {
      const json = JSON.stringify(build(state, original), null, 2);
      if (assetId) {
        const version = await aiCommandCentreApi.addVersion(assetId, json);
        setMessage({ tone: 'ok', text: `Saved as version ${version.versionNumber}. It is a draft: validate it, review it and approve it before anything is published.` });
        onSaved(assetId, version.id);
      } else {
        const detail = await aiCommandCentreApi.createAsset({
          skill: 'speaking',
          profession: state.profession,
          assetType: 'speaking_scenario',
          topic: state.topic || undefined,
          difficulty: state.difficulty,
          title: state.title.trim() || 'Untitled speaking scenario',
          contentJson: json,
          requiresSecondApproval: second,
        });
        setMessage({ tone: 'ok', text: 'The scenario was created as a draft asset.' });
        onSaved(detail.asset.id, detail.asset.currentVersionId);
      }
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>{assetId ? 'Edit as a new version' : 'New scenario'}</CardTitle>
        <CardDescription>
          One record produces three separate outputs: the candidate card (one page), the role-player card (one page: setting, background and response prompts only) and the confidential
          internal persona that sets up the practice patient. Hidden facts and persona details never appear on either card. Versions are immutable: saving
          creates a new draft version. Use Check to see the rendered cards, the task coverage and every deterministic issue before saving.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3">
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

        <Section title="Identity">
          <div className="grid gap-2 md:grid-cols-3">
            <Field label="Card type" hint="Grounds the reviewers in the right rules.">
              <input className={fieldClass} list="sp-card-types" value={state.cardType} maxLength={64} onChange={(e) => set('cardType', e.target.value)} />
              <datalist id="sp-card-types">
                {CARD_TYPES.map((c) => (
                  <option key={c} value={c} />
                ))}
              </datalist>
            </Field>
            <Field label="Profession">
              <select className={fieldClass} value={state.profession} onChange={(e) => set('profession', e.target.value)}>
                <option value="" disabled>
                  Choose a profession
                </option>
                {PROFESSIONS.map((p) => (
                  <option key={p} value={p}>
                    {p}
                  </option>
                ))}
              </select>
            </Field>
            <Field label="Difficulty">
              <select className={fieldClass} value={state.difficulty} onChange={(e) => set('difficulty', e.target.value)}>
                {['core', 'extension', 'exam'].map((d) => (
                  <option key={d} value={d}>
                    {d}
                  </option>
                ))}
              </select>
            </Field>
            <Field label="Title" hint="At most 200 characters.">
              <Txt value={state.title} maxLength={200} onChange={(v) => set('title', v)} />
            </Field>
            <Field label="Topic">
              <Txt value={state.topic} onChange={(v) => set('topic', v)} />
            </Field>
            <Field label="Setting" hint="At most 160 characters.">
              <Txt value={state.setting} maxLength={160} onChange={(v) => set('setting', v)} />
            </Field>
          </div>
          <Field label="Objectives (one per line)">
            <Area value={state.objectives} rows={2} onChange={(v) => set('objectives', v)} />
          </Field>
          <div className="grid gap-2 md:grid-cols-2">
            <Field label="Clinical core: summary">
              <Area value={state.coreSummary} rows={3} onChange={(v) => set('coreSummary', v)} />
            </Field>
            <Field label="Clinical core: key facts (one per line)">
              <Area value={state.coreFacts} rows={3} onChange={(v) => set('coreFacts', v)} />
            </Field>
          </div>
        </Section>

        <Section title="Candidate card" description="Everything here is shown to the candidate. Do not put a hidden fact on it.">
          <div className="grid gap-2 md:grid-cols-3">
            <Field label="Setting on the card">
              <Txt value={state.candSetting} maxLength={160} onChange={(v) => set('candSetting', v)} />
            </Field>
            <Field label="Candidate role" hint="For example Nurse or Doctor.">
              <Txt value={state.candRole} onChange={(v) => set('candRole', v)} />
            </Field>
            <Field label="Patient line">
              <Txt value={state.candPatient} onChange={(v) => set('candPatient', v)} />
            </Field>
            <Field label="Patient name (optional)">
              <Txt value={state.candName} maxLength={80} onChange={(v) => set('candName', v)} />
            </Field>
            <Field label="Patient age (optional)" hint="The live voice is chosen from this.">
              <Txt value={state.candAge} maxLength={32} onChange={(v) => set('candAge', v)} />
            </Field>
          </div>
          <Field label="Background printed on the card" hint="At most 4000 characters.">
            <Area value={state.candBackground} rows={4} onChange={(v) => set('candBackground', v)} />
          </Field>
          <div className="space-y-2">
            <p className="text-xs font-medium text-admin-fg-muted">Tasks (at least three)</p>
            {state.tasks.map((t, i) => (
              <div key={i} className="flex flex-wrap items-start gap-2">
                <input aria-label={`Task ${i + 1} id`} className={`${fieldClass} w-20`} value={t.id} maxLength={24} onChange={(e) => set('tasks', state.tasks.map((x, k) => (k === i ? { ...x, id: e.target.value } : x)))} />
                <textarea aria-label={`Task ${i + 1} text`} className={`${fieldClass} min-w-[16rem] flex-1`} rows={2} value={t.text} onChange={(e) => set('tasks', state.tasks.map((x, k) => (k === i ? { ...x, text: e.target.value } : x)))} />
                <Button variant="outline" size="sm" onClick={() => set('tasks', state.tasks.filter((_, k) => k !== i))}>
                  Remove
                </Button>
              </div>
            ))}
            <Button variant="outline" size="sm" onClick={() => set('tasks', [...state.tasks, { id: newId('t', taskIds), text: '' }])}>
              Add a task
            </Button>
          </div>
        </Section>

        <Section
          title="Role-player card"
          description="Printed on the role-player card: a short background and concise response prompts that mirror the candidate's tasks. Each prompt says which candidate tasks it covers; every task must be covered by at least one prompt. Keep persona details and hidden facts out of it."
        >
          <Field label="What the patient or relative knows about themselves" hint="At most 4000 characters, together with the persona details.">
            <Area value={state.intBackground} rows={3} onChange={(v) => set('intBackground', v)} />
          </Field>
          {state.prompts.map((p, i) => (
            <div key={i} className="space-y-1 rounded-admin-lg border border-admin-border p-2">
              <div className="flex flex-wrap items-start gap-2">
                <input aria-label={`Prompt ${i + 1} id`} className={`${fieldClass} w-20`} value={p.id} maxLength={24} onChange={(e) => set('prompts', state.prompts.map((x, k) => (k === i ? { ...x, id: e.target.value } : x)))} />
                <textarea aria-label={`Prompt ${i + 1} text`} className={`${fieldClass} min-w-[16rem] flex-1`} rows={2} value={p.text} onChange={(e) => set('prompts', state.prompts.map((x, k) => (k === i ? { ...x, text: e.target.value } : x)))} />
                <Button variant="outline" size="sm" onClick={() => set('prompts', state.prompts.filter((_, k) => k !== i))}>
                  Remove
                </Button>
              </div>
              <div className="flex flex-wrap gap-3 text-xs text-admin-fg-muted">
                <span>Covers:</span>
                {taskIds.map((tid) => (
                  <label key={tid} className="flex items-center gap-1">
                    <input
                      type="checkbox"
                      checked={p.covers.includes(tid)}
                      onChange={(e) =>
                        set('prompts', state.prompts.map((x, k) => (k === i ? { ...x, covers: e.target.checked ? [...x.covers, tid] : x.covers.filter((c) => c !== tid) } : x)))
                      }
                    />
                    {tid}
                  </label>
                ))}
              </div>
            </div>
          ))}
          <Button variant="outline" size="sm" onClick={() => set('prompts', [...state.prompts, { id: newId('p', state.prompts.map((p) => p.id)), text: '', covers: [] }])}>
            Add a prompt
          </Button>
        </Section>

        <Section title="Internal persona and behaviour (confidential)" description="Printed only in the internal persona document, never on a card.">
          <div className="grid gap-2 md:grid-cols-3">
            <Field label="Speaker">
              <select className={fieldClass} value={state.pType} onChange={(e) => set('pType', e.target.value)}>
                <option value="patient">patient</option>
                <option value="relative">relative</option>
              </select>
            </Field>
            <Field label="Name">
              <Txt value={state.pName} maxLength={80} onChange={(v) => set('pName', v)} />
            </Field>
            <Field label="Age">
              <Txt value={state.pAge} maxLength={32} onChange={(v) => set('pAge', v)} />
            </Field>
            <Field label="Emotional stance" hint="At most 200 characters.">
              <Txt value={state.stance} maxLength={200} onChange={(v) => set('stance', v)} />
            </Field>
            <Field label="Communication style">
              <Txt value={state.style} onChange={(v) => set('style', v)} />
            </Field>
            <Field label="Health literacy">
              <Txt value={state.literacy} onChange={(v) => set('literacy', v)} />
            </Field>
          </div>
          <Field label="Opening line" hint="Spoken only after an invitation to explain. It must not reveal a hidden fact. At most 500 characters.">
            <Area value={state.opening} rows={2} maxLength={500} onChange={(v) => set('opening', v)} />
          </Field>
          <div className="grid gap-2 md:grid-cols-3">
            <Field label="Fears and concerns (one per line)">
              <Area value={state.fears} rows={3} onChange={(v) => set('fears', v)} />
            </Field>
            <Field label="Points of resistance (one per line)">
              <Area value={state.resistance} rows={3} onChange={(v) => set('resistance', v)} />
            </Field>
            <Field label="Softens when (one per line)">
              <Area value={state.softening} rows={3} onChange={(v) => set('softening', v)} />
            </Field>
          </div>
          <div className="grid gap-2 md:grid-cols-2">
            <Field label="Expected conversation progress">
              <Area value={state.progress} rows={2} onChange={(v) => set('progress', v)} />
            </Field>
            <Field label="Likely natural close" hint="Guidance only: how the conversation would probably end. Never a script the candidate must reach. At most 500 characters.">
              <Area value={state.ending} rows={2} maxLength={500} onChange={(v) => set('ending', v)} />
            </Field>
            <Field label="Safety-net" hint="What the patient should be told to watch for or do if things change. The patient never says it first.">
              <Area value={state.safetyNet} rows={2} maxLength={500} onChange={(v) => set('safetyNet', v)} />
            </Field>
            <Field label="Branches (one per line)" hint="How the patient reacts when the candidate takes the conversation another way.">
              <Area value={state.branches} rows={2} onChange={(v) => set('branches', v)} />
            </Field>
          </div>
          <div className="grid gap-2 md:grid-cols-3">
            <Field label="Prohibited actions (one per line)">
              <Area value={state.prohibited} rows={3} onChange={(v) => set('prohibited', v)} />
            </Field>
            <Field label="Resistance level">
              <select className={fieldClass} value={state.resistanceLevel} onChange={(e) => set('resistanceLevel', e.target.value)}>
                <option value="">from the number of resistance points</option>
                <option value="low">low</option>
                <option value="medium">medium</option>
                <option value="high">high</option>
              </select>
            </Field>
            <label className="flex items-start gap-2 text-xs text-admin-fg-muted">
              <input type="checkbox" checked={state.noCoaching} onChange={(e) => set('noCoaching', e.target.checked)} className="mt-0.5" />
              <span>
                Exam Mode forbids coaching and hidden hints. Leave this on: a scenario without it is blocked at validation.
              </span>
            </label>
          </div>
        </Section>

        <Section title="Hidden facts and disclosure rules" description="Stored on the server only and never sent to a candidate. Each fact has one trigger topic; two facts must not share a trigger. Keywords are short phrases that would appear if the patient disclosed the fact.">
          {state.facts.map((f, i) => (
            <div key={i} className="space-y-1 rounded-admin-lg border border-admin-border p-2">
              <div className="flex flex-wrap items-start gap-2">
                <input aria-label={`Fact ${i + 1} id`} className={`${fieldClass} w-20`} value={f.id} maxLength={24} onChange={(e) => set('facts', state.facts.map((x, k) => (k === i ? { ...x, id: e.target.value } : x)))} />
                <textarea aria-label={`Fact ${i + 1} text`} className={`${fieldClass} min-w-[16rem] flex-1`} rows={2} value={f.fact} onChange={(e) => set('facts', state.facts.map((x, k) => (k === i ? { ...x, fact: e.target.value } : x)))} />
                <Button variant="outline" size="sm" onClick={() => set('facts', state.facts.filter((_, k) => k !== i))}>
                  Remove
                </Button>
              </div>
              <div className="grid gap-2 md:grid-cols-3">
                <Field label="Disclosure rule">
                  <select className={fieldClass} value={f.disclosure} onChange={(e) => set('facts', state.facts.map((x, k) => (k === i ? { ...x, disclosure: e.target.value } : x)))}>
                    {SP_DISCLOSURES.map((d) => (
                      <option key={d} value={d}>
                        {d.replace(/_/g, ' ')}
                      </option>
                    ))}
                  </select>
                </Field>
                <Field label="Trigger" hint="The topic that unlocks the fact, not an exact phrase: any equivalent question counts. Required unless volunteered or never.">
                  <Txt value={f.trigger} onChange={(v) => set('facts', state.facts.map((x, k) => (k === i ? { ...x, trigger: v } : x)))} />
                </Field>
                <Field label="Keywords (comma separated)">
                  <Txt value={f.keywords} onChange={(v) => set('facts', state.facts.map((x, k) => (k === i ? { ...x, keywords: v } : x)))} />
                </Field>
              </div>
              <div className="grid gap-2 md:grid-cols-2">
                <Field label="Also accept (one per line)" hint="Other questions or topics that unlock the same fact.">
                  <Area value={f.alsoAccept} rows={2} onChange={(v) => set('facts', state.facts.map((x, k) => (k === i ? { ...x, alsoAccept: v } : x)))} />
                </Field>
                <Field label="Purpose" hint="Why the fact exists. Required for a never fact: one with no purpose must be removed.">
                  <Area value={f.purpose} rows={2} maxLength={500} onChange={(v) => set('facts', state.facts.map((x, k) => (k === i ? { ...x, purpose: v } : x)))} />
                </Field>
              </div>
            </div>
          ))}
          <Button
            variant="outline"
            size="sm"
            onClick={() =>
              set('facts', [...state.facts, { id: newId('f', state.facts.map((f) => f.id)), fact: '', disclosure: 'open_question', trigger: '', keywords: '', purpose: '', alsoAccept: '' }])
            }
          >
            Add a hidden fact
          </Button>
        </Section>

        <div className="flex flex-wrap items-center gap-2">
          <Button variant="outline" disabled={busy} onClick={() => void check()}>
            Check and preview
          </Button>
          {canEdit ? (
            <Button disabled={busy} onClick={() => void save()}>
              {assetId ? 'Save as a new version' : 'Create the scenario'}
            </Button>
          ) : (
            <span className="text-xs text-admin-fg-muted">Saving needs the Content Editor role.</span>
          )}
          {!assetId ? (
            <label className="flex items-center gap-2 text-xs text-admin-fg-muted">
              <input type="checkbox" checked={second} onChange={(e) => setSecond(e.target.checked)} />
              Needs two different Super Admin approvals (recommended for content released to mock exams)
            </label>
          ) : null}
        </div>

        {analysis ? <SpeakingAnalysisView analysis={analysis} /> : null}
      </CardContent>
    </Card>
  );
}
