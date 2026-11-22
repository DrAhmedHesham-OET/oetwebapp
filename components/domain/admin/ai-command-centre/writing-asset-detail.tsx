'use client';

import { useMemo, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi, type AccAssetVersion } from '@/lib/api/ai-command-centre';
import { aiccWritingApi, parseWrContent, type WrAnalysis, type WrContent, type WrNoteEvidence, type WrSentenceEvidence } from '@/lib/api/aicc-writing';
import { Notice, StatusBadge, errorText, fieldClass, tableClass, tdClass, thClass, useAccData } from './shared';
import StopReviewButton from './stop-review-button';
import WritingEditPanel from './writing-edit-panel';
import WritingExportPanel from './writing-export-panel';
import WritingPartsEditor from './writing-parts-editor';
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

  const sentences = useMemo(() => content.modelAnswer?.sentences ?? [], [content]);
  const notes = useMemo(() => content.caseNotes ?? [], [content]);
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
      setMessage({ tone: 'ok', text: `Validation finished: ${r.status.replace(/_/g, ' ')} (${r.issues} finding(s) recorded).` });
      analysis.reload();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  const hasAnswer = sentences.length > 0;

  return (
    <div className="space-y-4">
      {analysis.error ? <Notice tone="error">{analysis.error}</Notice> : null}
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
      {!a && analysis.loading ? <p className="text-sm text-admin-fg-muted">Loading the analysis...</p> : null}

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
                      v{v.versionNumber} ({v.status.replace(/_/g, ' ')})
                    </option>
                  ))}
                </select>
                <StatusBadge status={a.status} />
                <Badge variant={a.origin === 'imported' ? 'info' : 'muted'}>{a.origin}</Badge>
                <Badge variant={a.hashVerified ? 'success' : 'danger'}>{a.hashVerified ? 'content hash verified' : 'content hash MISMATCH'}</Badge>
                {hasAnswer ? <WordBand wordCount={a.evidence.wordCount} /> : <Badge variant="warning">no model answer yet</Badge>}
              </div>
              <div className="flex flex-wrap gap-2">
                {SEVERITIES.map((s) => (
                  <span key={s} className="inline-flex items-center gap-1">
                    <SeverityBadge severity={s} /> {a.issueCounts[s] ?? 0}
                  </span>
                ))}
                <span className="text-xs text-admin-fg-muted">
                  findings from the deterministic validators (the same ones the code-validation stage runs); model reviews are separate and live in the Review centre.
                </span>
              </div>
              <div className="flex flex-wrap gap-2">
                {canEdit && a.status === 'draft' ? (
                  <Button size="sm" loading={busy} onClick={() => void validate()}>
                    Run the validators
                  </Button>
                ) : null}
                {canEdit && a.status === 'in_review' ? <StopReviewButton versionId={versionId} onStopped={() => analysis.reload()} /> : null}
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
                  <p className="mb-1 text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Case notes ({notes.length})</p>
                  <ol className="space-y-1">
                    {notes.map((n) => {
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
                    <div className="overflow-x-auto">
                      <table className={tableClass}>
                        <thead>
                          <tr>
                            <th className={thClass}>Line</th>
                            <th className={thClass}>Author</th>
                            <th className={thClass}>Blind reviewer</th>
                            <th className={thClass}>Level</th>
                            <th className={thClass}>Why</th>
                          </tr>
                        </thead>
                        <tbody>
                          {a.relevance.disagreements.map((d) => (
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
                            </tr>
                          ))}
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
        </>
      ) : null}
    </div>
  );
}
