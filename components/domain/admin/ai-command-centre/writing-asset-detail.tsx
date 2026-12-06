'use client';

import { useMemo, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi, type AccAssetVersion } from '@/lib/api/ai-command-centre';
import { aiccWritingApi, parseWrContent, type WrAnalysis, type WrContent, type WrNoteEvidence, type WrSentenceEvidence } from '@/lib/api/aicc-writing';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, statusLabel, tableClass, tdClass, thClass, useAccData } from './shared';
import { VersionWorkflow } from './asset-action-bar';
import TeachingPdfButtons from './teaching-pdf-buttons';
import WritingEditPanel from './writing-edit-panel';
import WritingExportPanel from './writing-export-panel';
import WritingPartsEditor from './writing-parts-editor';
import WritingPublish from './writing-publish';
import { EvidenceChip, RelevanceChip, RuleClassBadge, SeverityBadge, WordBand, clip } from './writing-ui';

interface Props {
  versionId: string;
  versions: AccAssetVersion[];
  canEdit: boolean;
  isSuper: boolean;
  onSelectVersion: (versionId: string) => void;
  onModelAnswer: (target: { versionId: string; title: string }) => void;
}

const SEVERITIES = ['critical', 'high', 'medium', 'low'] as const;
const ISSUE_PAGE = 40;

/** The patient block of the candidate sheet, from the fact skeleton (the same rule as the Case Notes PDF): the date of birth wins over the age. */
function candidatePatient(content: WrContent): Array<[string, string]> {
  // Notes that open with their own patient heading already carry these details, so they are not shown twice.
  if ((content.caseNotes ?? []).some((n) => n.kind === 'heading' && /patient/i.test(n.text ?? ''))) return [];
  const p = content.factSkeleton?.patient;
  if (!p) return [];
  const out: Array<[string, string]> = [];
  const title = (p.title ?? '').trim();
  let name = (p.name ?? '').trim();
  if (name && title && !name.toLowerCase().startsWith(title.toLowerCase())) name = `${title} ${name}`;
  if (name) out.push(['Name', name]);
  const born = (p.dateOfBirth ?? '').trim();
  if (born) {
    const iso = /^\d{4}-\d{2}-\d{2}$/.test(born) ? new Date(`${born}T00:00:00Z`) : null;
    out.push([
      'Date of birth',
      iso && !Number.isNaN(iso.getTime()) ? iso.toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' }) : born,
    ]);
  } else if (p.age !== null && p.age !== undefined && String(p.age).trim()) {
    out.push(['Age', `${String(p.age).trim()} years`]);
  }
  const sex = (p.sex ?? '').trim();
  if (sex) out.push(['Sex', sex]);
  return out;
}

/** One Writing version, drawn from the server's own analysis: numbered case notes with relevance, the model answer with sentence ids, the evidence
 *  map (click a sentence to light up the lines it rests on), the validator findings by rule class, the blind relevance check, scoped editing and exports. */
export default function WritingAssetDetail({ versionId, versions, canEdit, isSuper, onSelectVersion, onModelAnswer }: Props) {
  const analysis = useAccData<WrAnalysis>(() => aiccWritingApi.analysis(versionId), versionId);
  const a = analysis.data && analysis.data.versionId === versionId ? analysis.data : null;
  const content: WrContent = useMemo(() => (a ? parseWrContent(a.contentJson) : {}), [a]);
  const [selected, setSelected] = useState<string | null>(null);
  const [classFilter, setClassFilter] = useState('');
  const [severityFilter, setSeverityFilter] = useState('');
  const [showAll, setShowAll] = useState(false);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [deciding, setDeciding] = useState<number | null>(null);
  const [decisionNote, setDecisionNote] = useState('');
  const [decisionMessage, setDecisionMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [correcting, setCorrecting] = useState<string | null>(null);
  const [correctionMessage, setCorrectionMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);

  // The saved status comes from the version list too, so the PDFs stay reachable when the analysis cannot be loaded.
  const savedStatus = a?.status ?? versions.find((v) => v.id === versionId)?.status ?? null;
  const sentences = useMemo(() => content.modelAnswer?.sentences ?? [], [content]);
  const notes = useMemo(() => content.caseNotes ?? [], [content]);
  const headingCount = notes.filter((n) => n.kind === 'heading').length;
  const patient = useMemo(() => candidatePatient(content), [content]);
  const professionLabel = content.profession ?? a?.profession ?? '';
  const writerRole = (content.task?.writerRole ?? content.factSkeleton?.writer?.role ?? content.factSkeleton?.writerRole ?? '').trim();
  const decisionByLine = useMemo(() => new Map((a?.relevanceDecisions ?? []).map((d) => [d.line, d] as const)), [a]);
  const evidenceBySentence = useMemo(
    () => new Map<string, WrSentenceEvidence>((a?.evidence.sentences ?? []).map((s): [string, WrSentenceEvidence] => [s.id, s])),
    [a],
  );
  const evidenceByNote = useMemo(() => new Map<number, WrNoteEvidence>((a?.evidence.notes ?? []).map((n): [number, WrNoteEvidence] => [n.n, n])), [a]);
  const selectedRefs = new Set(sentences.find((s) => s.id === selected)?.sourceRefs ?? []);

  // Paragraph runs: consecutive sentences with the same role and paragraph number.
  const runs = useMemo(() => {
    const out: number[][] = [];
    sentences.forEach((s, i) => {
      const prev = i > 0 ? sentences[i - 1] : undefined;
      if (prev && prev.paragraphRole === s.paragraphRole && prev.paragraph === s.paragraph) out[out.length - 1].push(i);
      else out.push([i]);
    });
    return out;
  }, [sentences]);

  const issues = (a?.issues ?? []).filter((i) => (!classFilter || i.ruleClass === classFilter) && (!severityFilter || i.severity === severityFilter));
  const shownIssues = showAll ? issues : issues.slice(0, ISSUE_PAGE);

  async function validate() {
    setBusy(true);
    setMessage(null);
    try {
      const r = await aiCommandCentreApi.validate(versionId);
      setMessage({ tone: 'ok', text: `Validation finished: ${statusLabel(r.status)} (${r.issues} finding(s) recorded).` });
      analysis.reload();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  async function decide(line: number, decision: 'keep_author' | 'accept_reviewer') {
    setDeciding(line);
    setDecisionMessage(null);
    try {
      await aiccWritingApi.relevanceDecision(versionId, { line, decision, note: decisionNote.trim() || undefined });
      setDecisionNote('');
      setDecisionMessage({
        tone: 'ok',
        text:
          decision === 'keep_author'
            ? `Line ${line}: decision recorded. The author's label is kept.`
            : `Line ${line}: decision recorded. To apply the reviewer's label, change it in the case-note editor below; that creates a new version.`,
      });
      analysis.reload();
    } catch (e) {
      setDecisionMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setDeciding(null);
    }
  }

  // "Apply this correction": free (no model call), saved as a new draft version; this version and its approval do not change.
  async function applyCorrection(correctionId: string) {
    setCorrecting(correctionId);
    setCorrectionMessage(null);
    try {
      const r = await aiccWritingApi.applyCorrection(versionId, correctionId);
      setCorrectionMessage({ tone: 'ok', text: `Version ${r.version.versionNumber} was created as a draft. ${r.nextStep}` });
      onSelectVersion(r.version.id);
    } catch (e) {
      setCorrectionMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setCorrecting(null);
    }
  }

  const hasAnswer = sentences.length > 0;
  const corrections = a?.corrections ?? [];
  const newest = versions.length === 0 || versions.every((v) => v.versionNumber <= (a?.versionNumber ?? 0));

  return (
    <div className="space-y-4">
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
      {!a && analysis.loading ? <p className="text-sm text-admin-fg-muted">Loading the analysis...</p> : null}
      {analysis.error && a ? <Notice tone="error">The analysis could not be refreshed: {analysis.error} The last loaded analysis is shown.</Notice> : null}

      {/* A failed analysis never leaves an empty page: the reason is shown here, the version can still be switched, and the PDFs below still print. */}
      {!a && !analysis.loading ? (
        <Card>
          <CardHeader>
            <CardTitle>The analysis of this version could not be loaded</CardTitle>
            <CardDescription>
              The saved version is unchanged. You can try again, open another version, or print the Case Notes and Model Answer PDFs below, which are built from the saved
              version itself.
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-3 text-sm">
            <Notice tone="error">{analysis.error ?? 'The server returned no analysis for this version.'}</Notice>
            <div className="flex flex-wrap items-center gap-2">
              <label className="text-xs font-medium text-admin-fg-muted" htmlFor="wr-version-fallback">
                Version
              </label>
              <select id="wr-version-fallback" className={`${fieldClass} w-auto`} value={versionId} onChange={(e) => onSelectVersion(e.target.value)}>
                {versions.map((v) => (
                  <option key={v.id} value={v.id}>
                    v{v.versionNumber} ({statusLabel(v.status)})
                  </option>
                ))}
              </select>
              <StatusBadge status={savedStatus} />
              <Button size="sm" variant="outline" onClick={() => analysis.reload()}>
                Try again
              </Button>
            </div>
          </CardContent>
        </Card>
      ) : null}

      {/* The owner's one-screen workflow for this exact version: state, review (with its estimated cost), findings, approve, stage, publish. It needs only the
          version id, so it stays usable when the analysis above could not be loaded. Re-selecting the open version tells the list to read its statuses again. */}
      <VersionWorkflow
        versionId={versionId}
        refreshKey={savedStatus ?? ''}
        onChanged={() => {
          analysis.reload();
          onSelectVersion(versionId);
        }}
      />

      {a ? (
        <>
          <Card>
            <CardHeader>
              <CardTitle>{a.assetTitle}</CardTitle>
              <CardDescription>
                {content.profession ?? a.profession ?? 'profession not set'} / {content.letterType ?? 'letter type not set'}
                {content.setting ? ` / ${content.setting}` : ''}
              </CardDescription>
            </CardHeader>
            <CardContent className="space-y-3 text-sm">
              <div className="flex flex-wrap items-center gap-2">
                <label className="text-xs font-medium text-admin-fg-muted" htmlFor="wr-version">
                  Version
                </label>
                <select id="wr-version" className={`${fieldClass} w-auto`} value={versionId} onChange={(e) => onSelectVersion(e.target.value)}>
                  {versions.map((v) => (
                    <option key={v.id} value={v.id}>
                      v{v.versionNumber} ({statusLabel(v.status)})
                    </option>
                  ))}
                </select>
                <StatusBadge status={a.status} />
                <Badge variant={a.origin === 'imported' ? 'info' : 'muted'}>{a.origin}</Badge>
                {/* Neutral on purpose: an intact file says the stored text was not altered, nothing about its quality or approval. */}
                <Badge variant={a.hashVerified ? 'muted' : 'danger'}>{a.hashVerified ? 'File intact' : 'content hash MISMATCH'}</Badge>
                {hasAnswer ? <WordBand wordCount={a.evidence.wordCount} /> : <Badge variant="warning">no model answer yet</Badge>}
              </div>
              <div className="flex flex-wrap gap-2">
                {SEVERITIES.map((s) => (
                  <span key={s} className="inline-flex items-center gap-1">
                    <SeverityBadge severity={s} /> {a.issueCounts[s] ?? 0}
                  </span>
                ))}
                <span className="text-xs text-admin-fg-muted">
                  findings from the deterministic validators (the same ones the code-validation stage runs); the independent model review and its findings are in the version workflow above.
                </span>
              </div>
              {content._generation?.rules?.ids ? (
                <details className="text-xs">
                  <summary className="cursor-pointer text-admin-fg-muted">
                    {content._generation.rules.count ?? content._generation.rules.ids.length} rules applied (the profession&apos;s rules for this letter type plus the rules for
                    every letter type, rulebook {content._generation.rules.rulebookVersion ?? 'unknown'})
                  </summary>
                  <p className="mt-1 break-words font-mono text-admin-fg-muted">{content._generation.rules.ids.join(', ') || 'none'}</p>
                </details>
              ) : null}
              <div className="flex flex-wrap gap-2">
                {canEdit && a.status === 'draft' ? (
                  <Button size="sm" loading={busy} onClick={() => void validate()}>
                    Run the validators
                  </Button>
                ) : null}
                {canEdit && !hasAnswer ? (
                  <Button size="sm" variant="outline" onClick={() => onModelAnswer({ versionId, title: a.assetTitle })}>
                    Create a model answer for these notes
                  </Button>
                ) : null}
                <Button size="sm" variant="ghost" onClick={() => analysis.reload()}>
                  Refresh
                </Button>
              </div>
              {content.task?.instruction ? (
                <div className="rounded-admin-lg border border-admin-border p-3">
                  <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Writing task</p>
                  <p>{content.task.instruction}</p>
                  <p className="mt-1 text-xs text-admin-fg-muted">
                    {content.task.writerRole ? `Writing as: ${content.task.writerRole}. ` : ''}
                    {content.task.todayDate ? `Date: ${content.task.todayDate}. ` : ''}
                    {content.recipient?.name || content.recipient?.role ? `To: ${[content.recipient?.name, content.recipient?.role].filter(Boolean).join(', ')}. ` : ''}
                    {content.recipient?.knowsPatient === true ? 'The recipient already knows the patient.' : content.recipient?.knowsPatient === false ? 'The recipient does not know the patient.' : ''}
                  </p>
                </div>
              ) : null}
            </CardContent>
          </Card>

          <Card>
            <CardHeader>
              <CardTitle>Candidate view</CardTitle>
              <CardDescription>
                What the candidate is given: no line numbers, no relevance labels and no model answer, so the candidate must choose the relevant information. The Case Notes PDF
                prints this same sheet.
              </CardDescription>
            </CardHeader>
            <CardContent className="space-y-3 text-sm">
              <div>
                <p className="font-medium">Writing practice task{professionLabel ? `: ${professionLabel}` : ''}</p>
                {/* The standard exam durations; the server keeps the same two values for the PDF and the website import (AiccWrWebsiteJson). */}
                <p className="text-xs text-admin-fg-muted">Reading time: 5 minutes. Writing time: 40 minutes.</p>
              </div>
              <div className="rounded-admin-lg border border-admin-border p-3">
                <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Case notes</p>
                {writerRole ? <p>{/^you are/i.test(writerRole) ? writerRole : `Your role: ${writerRole}`}</p> : null}
                {content.task?.todayDate ? <p>Today&apos;s date: {content.task.todayDate}</p> : null}
                {patient.length > 0 ? (
                  <div className="mt-2">
                    <p className="font-medium">Patient details</p>
                    {patient.map(([label, value]) => (
                      <p key={label}>
                        {label}: {value}
                      </p>
                    ))}
                  </div>
                ) : null}
                <ul className="mt-2 space-y-1">
                  {notes.map((n) =>
                    n.kind === 'heading' ? (
                      <li key={n.n} className="pt-2 font-medium">
                        {n.text}
                      </li>
                    ) : (
                      <li key={n.n} className="ml-4 list-disc">
                        {n.text}
                      </li>
                    ),
                  )}
                </ul>
                {notes.length === 0 ? <p className="text-admin-fg-muted">There are no case notes.</p> : null}
              </div>
              <div className="rounded-admin-lg border border-admin-border p-3">
                <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Writing task</p>
                {content.task?.instruction ? <p>{content.task.instruction}</p> : <p className="text-admin-fg-muted">There is no task instruction yet.</p>}
                {content.recipient?.name || content.recipient?.role || (content.recipient?.address ?? []).length > 0 ? (
                  <p className="mt-2 whitespace-pre-line">
                    <span className="font-medium">Write to:</span>
                    {'\n'}
                    {[content.recipient?.name, content.recipient?.role, ...(content.recipient?.address ?? [])].filter(Boolean).join('\n')}
                  </p>
                ) : null}
                {content.task?.purpose ? <p className="mt-2">Purpose of the letter: {content.task.purpose}</p> : null}
                <p className="mt-2 text-xs text-admin-fg-muted">
                  In your answer: expand the relevant notes into complete sentences, do not use note form, do not include irrelevant information, use letter format. The body of
                  the letter should be about {a.evidence.wordCount.min} to {a.evidence.wordCount.max} words long.
                </p>
              </div>
            </CardContent>
          </Card>

          <Card>
            <CardHeader>
              <CardTitle>Evidence map</CardTitle>
              <CardDescription>
                Click a model-answer sentence to highlight the case-note lines it cites. A line is included (cited), excluded (left out, with the reason) or missing (essential but
                not cited).
              </CardDescription>
            </CardHeader>
            <CardContent className="space-y-3 text-sm">
              {hasAnswer ? (
                <div className="flex flex-wrap gap-2">
                  <Badge variant="success">{a.evidence.included} included</Badge>
                  <Badge variant="muted">{a.evidence.excluded} excluded</Badge>
                  <Badge variant={a.evidence.missing > 0 ? 'danger' : 'muted'}>{a.evidence.missing} missing essential</Badge>
                  <Badge variant={a.evidence.unsupportedSentences.length > 0 ? 'danger' : 'muted'}>{a.evidence.unsupportedSentences.length} sentence(s) with no source</Badge>
                  <Badge variant={a.evidence.includedIrrelevant.length > 0 ? 'warning' : 'muted'}>{a.evidence.includedIrrelevant.length} irrelevant line(s) used</Badge>
                </div>
              ) : null}
              <div className="grid gap-4 lg:grid-cols-2">
                <div>
                  <p className="mb-1 text-xs font-medium uppercase tracking-wide text-admin-fg-muted">
                    Case notes ({notes.length - headingCount} fact line(s){headingCount > 0 ? `, ${headingCount} section heading(s)` : ''})
                  </p>
                  <ol className="space-y-1">
                    {notes.map((n) => {
                      // A section heading is layout, not a patient fact: it has no relevance label and is never cited.
                      if (n.kind === 'heading')
                        return (
                          <li key={n.n} className="px-2 pt-2 text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">
                            <span className="mr-2 font-mono">{n.n}</span>
                            {n.text}
                          </li>
                        );
                      const ev = evidenceByNote.get(n.n);
                      const lit = selectedRefs.has(n.n);
                      return (
                        <li
                          key={n.n}
                          className={`rounded-admin-lg border px-2 py-1 ${lit ? 'border-[var(--admin-primary)] bg-[var(--admin-primary-tint)]' : 'border-admin-border'}`}
                        >
                          <span className="mr-2 font-mono text-xs text-admin-fg-muted">{n.n}</span>
                          {n.text}
                          <span className="ml-2 inline-flex flex-wrap items-center gap-1 align-middle">
                            <RelevanceChip value={n.relevance ?? 'unlabelled'} />
                            {ev ? <EvidenceChip status={ev.status} /> : null}
                          </span>
                          {ev && ev.status === 'excluded' ? <span className="block text-xs text-admin-fg-muted">{ev.reason}</span> : null}
                          {ev && ev.usedBySentences.length > 0 ? <span className="block text-xs text-admin-fg-muted">cited by {ev.usedBySentences.join(', ')}</span> : null}
                        </li>
                      );
                    })}
                  </ol>
                  {notes.length === 0 ? <p className="text-admin-fg-muted">There are no case notes.</p> : null}
                </div>

                <div>
                  <p className="mb-1 text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Model answer</p>
                  {hasAnswer ? (
                    <div className="space-y-2">
                      {content.modelAnswer?.date ? <p className="text-admin-fg-muted">{content.modelAnswer.date}</p> : null}
                      {(content.modelAnswer?.recipientBlock?.length ?? 0) > 0 ? (
                        <p className="whitespace-pre-line text-admin-fg-muted">{content.modelAnswer?.recipientBlock?.join('\n')}</p>
                      ) : null}
                      {content.modelAnswer?.salutation ? <p>{content.modelAnswer.salutation}</p> : null}
                      {content.modelAnswer?.reLine ? <p className="font-medium">{content.modelAnswer.reLine}</p> : null}
                      {runs.map((run) => (
                        <p key={run[0]} className="leading-relaxed">
                          {run.map((i) => {
                            const s = sentences[i];
                            const ev = evidenceBySentence.get(s.id);
                            const bad = ev ? !ev.supported || ev.invalidRefs.length > 0 : false;
                            return (
                              <button
                                key={`${s.id}-${i}`}
                                type="button"
                                aria-pressed={selected === s.id}
                                onClick={() => setSelected(selected === s.id ? null : s.id)}
                                className={`mr-1 rounded px-1 text-left align-baseline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--admin-primary)] ${
                                  selected === s.id ? 'bg-[var(--admin-primary-tint)]' : bad ? 'bg-red-50 dark:bg-red-950' : 'hover:bg-admin-bg-surface'
                                }`}
                                title={`${s.id}, ${s.paragraphRole}, cites ${(s.sourceRefs ?? []).join(', ') || 'no lines'}`}
                              >
                                <span className="mr-1 font-mono text-[10px] text-admin-fg-muted">{s.id}</span>
                                {s.text}
                              </button>
                            );
                          })}
                          <span className="ml-1 text-[10px] uppercase tracking-wide text-admin-fg-muted">{sentences[run[0]].paragraphRole}</span>
                        </p>
                      ))}
                      {content.modelAnswer?.closing ? <p>{content.modelAnswer.closing}</p> : null}
                      {content.modelAnswer?.signOff ? <p>{content.modelAnswer.signOff}</p> : null}
                      {selected ? (
                        <p className="rounded-admin-lg border border-admin-border p-2 text-xs">
                          {selected} cites {(sentences.find((s) => s.id === selected)?.sourceRefs ?? []).join(', ') || 'no case-note line'}.
                          {(evidenceBySentence.get(selected)?.flags ?? []).length > 0 ? ` Flags: ${evidenceBySentence.get(selected)?.flags.join(', ')}.` : ''}
                        </p>
                      ) : null}
                    </div>
                  ) : (
                    <p className="text-admin-fg-muted">There is no model answer in this version yet.</p>
                  )}
                </div>
              </div>
            </CardContent>
          </Card>

          <Card>
            <CardHeader>
              <CardTitle>Validator findings</CardTitle>
              <CardDescription>{a.ruleClassNote}</CardDescription>
            </CardHeader>
            <CardContent className="space-y-3">
              <p className="text-xs text-admin-fg-muted">
                Platform rulebook check: {a.engineCheck.note}
                {a.engineCheck.ran
                  ? ` Validator ${a.engineCheck.validatorVersion}, rulebook ${a.engineCheck.rulebookVersion}, rule pack ${a.engineCheck.rulePack}. ${a.engineCheck.findings} finding(s).`
                  : ''}
              </p>
              <p className="text-xs text-admin-fg-muted">
                What this check does not cover: clinical accuracy, the relevance of each case-note line and the independent review are still required. A result of 0 findings is
                not an approval.
              </p>
              <div className="flex flex-wrap gap-2">
                <select aria-label="Rule class" className={`${fieldClass} w-auto`} value={classFilter} onChange={(e) => setClassFilter(e.target.value)}>
                  <option value="">All rule classes</option>
                  <option value="OFFICIAL_CRITERION">Official criterion</option>
                  <option value="HOUSE_STYLE">House style</option>
                  <option value="AUTHORING_INTEGRITY">Authoring integrity</option>
                </select>
                <select aria-label="Severity" className={`${fieldClass} w-auto`} value={severityFilter} onChange={(e) => setSeverityFilter(e.target.value)}>
                  <option value="">All severities</option>
                  {SEVERITIES.map((s) => (
                    <option key={s} value={s}>
                      {s}
                    </option>
                  ))}
                </select>
                <span className="self-center text-xs text-admin-fg-muted">{issues.length} finding(s)</span>
              </div>
              {corrections.length > 0 ? (
                <div className="space-y-2 rounded-admin-lg border border-admin-border p-3 text-sm">
                  <p className="font-medium">Corrections with one exact wording</p>
                  <p className="text-xs text-admin-fg-muted">
                    Applying one is free (no model call) and saves a new draft version. This version and its approval do not change; the new version must be validated and
                    reviewed again.
                  </p>
                  {correctionMessage ? <Notice tone={correctionMessage.tone}>{correctionMessage.text}</Notice> : null}
                  {corrections.map((c) => (
                    <div key={c.id} className="space-y-1 border-t border-admin-border pt-2">
                      <p>
                        {c.label} <span className="font-mono text-xs text-admin-fg-muted">({c.ruleId})</span>
                      </p>
                      {c.edits.map((e) => (
                        <p key={e.sentenceId} className="text-xs">
                          <span className="font-mono text-admin-fg-muted">{e.sentenceId}</span> {clip(e.before, 160)} <span className="text-admin-fg-muted">becomes</span>{' '}
                          {clip(e.after, 160)}
                        </p>
                      ))}
                      {canEdit && newest ? (
                        <Button size="sm" variant="outline" disabled={correcting !== null} loading={correcting === c.id} onClick={() => void applyCorrection(c.id)}>
                          Apply this correction
                        </Button>
                      ) : (
                        <p className="text-xs text-admin-fg-muted">
                          {!canEdit ? 'Applying a correction needs the Content Editor role.' : 'A newer version of this task exists: open it to apply corrections there.'}
                        </p>
                      )}
                    </div>
                  ))}
                </div>
              ) : null}
              {issues.length === 0 ? <p className="text-sm text-admin-fg-muted">No findings match.</p> : null}
              <div className="overflow-x-auto">
                <table className={tableClass}>
                  <tbody>
                    {shownIssues.map((i, idx) => (
                      <tr key={`${i.anchor}-${idx}`}>
                        <td className={`${tdClass} w-40`}>
                          <span className="flex flex-col items-start gap-1">
                            <SeverityBadge severity={i.severity} />
                            <RuleClassBadge ruleClass={i.ruleClass} />
                          </span>
                        </td>
                        <td className={tdClass}>
                          {i.explanation}
                          <span className="mt-1 block font-mono text-xs text-admin-fg-muted">
                            {i.category} at {i.anchor}
                            {i.quote ? `: "${clip(i.quote, 100)}"` : ''}
                          </span>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              {issues.length > ISSUE_PAGE ? (
                <Button size="sm" variant="ghost" onClick={() => setShowAll((v) => !v)}>
                  {showAll ? 'Show fewer' : `Show all ${issues.length}`}
                </Button>
              ) : null}
            </CardContent>
          </Card>

          <Card>
            <CardHeader>
              <CardTitle>Blind relevance check</CardTitle>
              <CardDescription>
                A reviewer that never saw the author&apos;s labels classifies each line; where it disagrees, a person decides. A major disagreement is two or more steps apart
                (for example essential against irrelevant).
              </CardDescription>
            </CardHeader>
            <CardContent className="space-y-2 text-sm">
              {!a.relevance ? <p className="text-admin-fg-muted">No blind relevance report has been recorded for this version.</p> : null}
              {a.relevance ? (
                <>
                  <div className="flex flex-wrap items-center gap-2">
                    <Badge variant={a.relevance.status === 'completed' ? 'success' : a.relevance.status === 'skipped' ? 'warning' : 'danger'}>{a.relevance.status}</Badge>
                    {a.relevance.provider ? <span className="text-xs text-admin-fg-muted">{a.relevance.provider} / {a.relevance.model}</span> : null}
                    {a.relevance.status === 'completed' ? (
                      <span>
                        {a.relevance.agreed} of {a.relevance.compared} labelled lines agree; {a.relevance.disagreements.length} to inspect
                      </span>
                    ) : null}
                  </div>
                  {a.relevance.skippedReason ? <Notice tone="info">{a.relevance.skippedReason}</Notice> : null}
                  {a.relevance.disagreements.length > 0 ? (
                    <p className="text-xs text-admin-fg-muted">
                      A major disagreement stays a medium finding above until a person records a decision on its line. A decision is a record beside this version: it does not
                      change a label. To use the reviewer&apos;s label, change it in the case-note editor below, which creates a new version.
                    </p>
                  ) : null}
                  {canEdit && a.relevance.disagreements.length > 0 ? (
                    <div>
                      <label className="text-xs font-medium text-admin-fg-muted" htmlFor="wr-decision-note">
                        Note for the next decision (optional)
                      </label>
                      <input
                        id="wr-decision-note"
                        className={fieldClass}
                        value={decisionNote}
                        onChange={(e) => setDecisionNote(e.target.value)}
                        placeholder="Why this label is right for this reader"
                      />
                    </div>
                  ) : null}
                  {decisionMessage ? <Notice tone={decisionMessage.tone}>{decisionMessage.text}</Notice> : null}
                  {a.relevance.disagreements.length > 0 ? (
                    <div className="overflow-x-auto">
                      <table className={tableClass}>
                        <thead>
                          <tr>
                            <th className={thClass}>Line</th>
                            <th className={thClass}>Author</th>
                            <th className={thClass}>Blind reviewer</th>
                            <th className={thClass}>Level</th>
                            <th className={thClass}>Why</th>
                            <th className={thClass}>Human decision</th>
                          </tr>
                        </thead>
                        <tbody>
                          {a.relevance.disagreements.map((d) => {
                            const made = decisionByLine.get(d.n);
                            return (
                              <tr key={d.n}>
                                <td className={tdClass}>
                                  {d.n}
                                  <span className="block text-xs text-admin-fg-muted">{clip(notes.find((n) => n.n === d.n)?.text, 80)}</span>
                                </td>
                                <td className={tdClass}>
                                  <RelevanceChip value={d.authored} />
                                </td>
                                <td className={tdClass}>
                                  <RelevanceChip value={d.blind} />
                                </td>
                                <td className={tdClass}>
                                  <Badge variant={d.level === 'major' ? 'danger' : d.level === 'minor' ? 'warning' : 'muted'} size="sm">
                                    {d.level}
                                  </Badge>
                                </td>
                                <td className={tdClass}>{d.reason ?? ''}</td>
                                <td className={tdClass}>
                                  {made ? (
                                    <span>
                                      {made.decision === 'accept_reviewer' ? "Accept the reviewer's label" : "Keep the author's label"}
                                      <span className="block text-xs text-admin-fg-muted">
                                        {made.decidedByName || made.decidedBy}, {formatTime(made.decidedAt)}
                                        {made.note ? `: ${made.note}` : ''}
                                      </span>
                                    </span>
                                  ) : d.level === 'major' ? (
                                    <Badge variant="danger" size="sm">
                                      needs a decision
                                    </Badge>
                                  ) : (
                                    <span className="text-xs text-admin-fg-muted">none recorded</span>
                                  )}
                                  {canEdit ? (
                                    <span className="mt-1 flex flex-wrap gap-1">
                                      <Button size="sm" variant="outline" disabled={deciding !== null} loading={deciding === d.n} onClick={() => void decide(d.n, 'keep_author')}>
                                        Keep
                                      </Button>
                                      <Button size="sm" variant="outline" disabled={deciding !== null} onClick={() => void decide(d.n, 'accept_reviewer')}>
                                        Accept reviewer
                                      </Button>
                                    </span>
                                  ) : null}
                                </td>
                              </tr>
                            );
                          })}
                        </tbody>
                      </table>
                    </div>
                  ) : null}
                </>
              ) : null}
            </CardContent>
          </Card>

          {/* Keyed by version so the four editors start from the version on screen. */}
          <WritingPartsEditor key={a.versionId} analysis={a} content={content} canEdit={canEdit} onOpenVersion={onSelectVersion} onChanged={() => analysis.reload()} />
          <WritingEditPanel analysis={a} content={content} canEdit={canEdit} onOpenVersion={onSelectVersion} onChanged={() => analysis.reload()} />
          <WritingExportPanel analysis={a} isSuper={isSuper} />
          {/* Keyed by version: the sign-off form and the confirmations start empty for the version on screen. */}
          <WritingPublish
            key={a.versionId}
            assetId={a.assetId}
            versionId={a.versionId}
            versionStatus={a.status}
            isSuper={isSuper}
            onChanged={() => {
              analysis.reload();
              onSelectVersion(versionId);
            }}
          />
        </>
      ) : null}

      {/* Outside the analysis block on purpose: these PDFs are built from the saved version, so a failed analysis never hides them. */}
      {savedStatus ? (
        <Card>
          <CardHeader>
            <CardTitle>Case Notes, Model Answer and review PDFs</CardTitle>
            <CardDescription>
              Built from the saved version itself, so they stay available when the analysis above cannot be loaded. The internal review pack is the one file that also needs
              the analysis.
            </CardDescription>
          </CardHeader>
          <CardContent className="text-sm">
            <TeachingPdfButtons key={versionId} skill="writing" versionId={versionId} status={savedStatus} />
          </CardContent>
        </Card>
      ) : null}
    </div>
  );
}
