'use client';

/**
 * Permanent admin guide for the AI Pipelines page (owner directive 2026-10-10): how to run every part of the AI
 * infrastructure without a developer. It lives on the page itself, so it cannot drift into a document nobody
 * opens. The flowcharts are drawn from the SAVED order when the page passes it in, so the picture is always the
 * real configuration, never a stale screenshot. "Download PDF" prints just this guide (browser Save as PDF).
 */

import { useEffect, useRef, useState, type ReactNode } from 'react';
import { ArrowDown, ArrowRight, Download } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import type { PipelineStage } from '@/lib/api/ai-pipelines';

const FRIENDLY_NAMES: Record<string, string> = {
  'writing-claude-sub': 'Claude Max subscription',
  anthropic: 'Claude API (Anthropic, paid)',
  'writing-claude-sub-2': 'Claude Max subscription (account 2)',
  'writing-codex-sub': 'ChatGPT / Codex subscription',
  'gemini-text': 'Google Gemini API',
  'z-ai': 'Z.AI GLM',
  openai: 'OpenAI GPT Live',
  gemini: 'Gemini Live',
};

type Tone = 'start' | 'step' | 'backup' | 'result' | 'warn' | 'off';

const TONE_CLASS: Record<Tone, string> = {
  start: 'border-admin-border bg-admin-bg-subtle',
  step: 'border-[var(--admin-primary)] bg-[var(--admin-primary-tint)]',
  backup: 'border-[var(--admin-warning-tint-strong)] bg-[var(--admin-warning-tint)]',
  result: 'border-[var(--admin-success-tint-strong)] bg-[var(--admin-success-tint)]',
  warn: 'border-[var(--admin-danger)] bg-[var(--admin-danger-tint)]',
  off: 'border-dashed border-admin-border bg-transparent opacity-70',
};

interface FlowNode {
  title: string;
  detail?: string;
  tone: Tone;
  /** Text on the arrow that leads INTO this node. */
  arrow?: string;
}

/** A left-to-right (top-to-bottom on small screens) flowchart with a label on every arrow. */
function Flow({ nodes, label }: { nodes: FlowNode[]; label: string }) {
  return (
    <ol className="flex flex-col gap-2 md:flex-row md:flex-wrap md:items-stretch" aria-label={label}>
      {nodes.map((node, i) => (
        <li key={`${node.title}-${i}`} className="flex flex-col items-stretch gap-2 md:flex-row md:items-center">
          {i > 0 && (
            <span className="flex items-center justify-center gap-1 text-2xs text-admin-fg-muted md:flex-col" aria-hidden="true">
              <ArrowRight className="hidden h-4 w-4 md:block" />
              <ArrowDown className="h-4 w-4 md:hidden" />
              {node.arrow ? <span className="max-w-[7rem] text-center leading-tight">{node.arrow}</span> : null}
            </span>
          )}
          <div className={`min-w-[9rem] max-w-[15rem] rounded-admin-lg border p-3 text-sm ${TONE_CLASS[node.tone]}`}>
            <p className="font-semibold text-admin-fg-strong">{node.title}</p>
            {node.detail ? <p className="mt-1 text-2xs leading-snug text-admin-fg-default">{node.detail}</p> : null}
          </div>
        </li>
      ))}
    </ol>
  );
}

function Mock({ children, caption }: { children: ReactNode; caption: string }) {
  return (
    <figure className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-3">
      {children}
      <figcaption className="mt-2 text-2xs text-admin-fg-muted">{caption}</figcaption>
    </figure>
  );
}

function MockRow({ n, name, status, hot }: { n: number; name: string; status: string; hot?: boolean }) {
  return (
    <div className={`flex items-center justify-between gap-2 rounded-admin-md border px-2 py-1.5 text-sm ${hot ? 'border-[var(--admin-primary)] bg-[var(--admin-primary-tint)]' : 'border-admin-border'}`}>
      <span className="font-medium text-admin-fg-strong">{n}. {name}</span>
      <span className="text-2xs text-admin-fg-muted">{status}</span>
    </div>
  );
}

function Steps({ items }: { items: ReactNode[] }) {
  return (
    <ol className="space-y-2">
      {items.map((item, i) => (
        <li key={i} className="flex gap-3 text-sm text-admin-fg-default">
          <span className="mt-0.5 flex h-6 w-6 shrink-0 items-center justify-center rounded-full bg-[var(--admin-primary)] text-xs font-semibold text-admin-primary-fg">{i + 1}</span>
          <span className="min-w-0">{item}</span>
        </li>
      ))}
    </ol>
  );
}

function Callout({ tone = 'info', title, children }: { tone?: 'info' | 'warn' | 'ok'; title: string; children: ReactNode }) {
  const cls = tone === 'warn'
    ? 'border-[var(--admin-warning-tint-strong)] bg-[var(--admin-warning-tint)]'
    : tone === 'ok'
      ? 'border-[var(--admin-success-tint-strong)] bg-[var(--admin-success-tint)]'
      : 'border-admin-border bg-admin-bg-subtle';
  return (
    <div className={`rounded-admin-lg border p-3 text-sm ${cls}`} role="note">
      <p className="font-semibold text-admin-fg-strong">{title}</p>
      <div className="mt-1 space-y-1 text-admin-fg-default">{children}</div>
    </div>
  );
}

function Section({ id, title, children }: { id: string; title: string; children: ReactNode }) {
  return (
    <details id={`guide-${id}`} className="group rounded-admin-lg border border-admin-border bg-admin-bg-surface">
      <summary className="flex cursor-pointer list-none items-center justify-between gap-2 p-4 text-base font-semibold text-admin-fg-strong marker:hidden">
        <span>{title}</span>
        <span className="text-xs font-normal text-admin-fg-muted group-open:hidden print:hidden">Open</span>
        <span className="hidden text-xs font-normal text-admin-fg-muted group-open:inline print:hidden">Close</span>
      </summary>
      <div className="space-y-4 border-t border-admin-border p-4">{children}</div>
    </details>
  );
}

function Mark({ n }: { n: number }) {
  return (
    <span
      aria-hidden="true"
      className="inline-flex h-5 w-5 shrink-0 items-center justify-center rounded-full border border-[var(--admin-danger)] bg-[var(--admin-danger-tint)] text-2xs font-bold text-danger-strong"
    >
      {n}
    </span>
  );
}

/**
 * An annotated replica of one pipeline card (Speaking grading). It is drawn from the same elements as the real
 * page, so it can never show a stale layout the way a screenshot would; the numbers match the legend below it.
 */
function ScreenTour() {
  return (
    <div className="space-y-3">
      <div className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-4 text-sm">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <p className="flex items-center gap-2 text-base font-semibold text-admin-fg-strong">
            Speaking grading <Mark n={1} />
          </p>
          <span className="flex items-center gap-2">
            <Badge variant="muted">v12</Badge>
            <Mark n={2} />
          </span>
        </div>
        <div className="mt-3 grid gap-2 sm:grid-cols-2">
          <div>
            <p className="text-2xs font-semibold uppercase tracking-wider text-admin-fg-muted">Next run starts on</p>
            <p className="mt-1 flex items-center gap-2 font-medium text-admin-fg-strong">Claude API (Anthropic) <Mark n={3} /></p>
          </div>
          <div>
            <p className="text-2xs font-semibold uppercase tracking-wider text-admin-fg-muted">Last served by</p>
            <p className="mt-1 flex items-center gap-2 text-admin-fg-default">Claude API (claude-opus-5-5) <Mark n={4} /></p>
          </div>
        </div>
        <div className="mt-3 flex flex-wrap items-center gap-2 rounded-admin-lg border border-[var(--admin-success-tint-strong)] bg-[var(--admin-success-tint)] p-2">
          <span className="font-semibold text-admin-fg-strong">Model check</span>
          <Badge variant="success">Claude API uses claude-opus-5-5</Badge>
          <Mark n={5} />
        </div>
        <div className="mt-3 space-y-1.5">
          <MockRow n={1} name="Claude API (Anthropic)" status="Ready · claude-opus-5-5 · 1 attempt · 900 s" hot />
          <MockRow n={2} name="Claude Max subscription" status="Ready · Subscription" />
          <MockRow n={3} name="Google Gemini API" status="Ready · final fallback" />
        </div>
        <p className="mt-2 flex items-center gap-2 text-2xs text-admin-fg-muted">
          Each row: grip / arrows to reorder, on/off switch, model, attempts, seconds <Mark n={6} />
        </p>
        <div className="mt-3 flex flex-wrap items-center gap-2">
          <span className="rounded-admin-md bg-[var(--admin-primary)] px-3 py-1.5 text-xs font-semibold text-admin-primary-fg">Save order</span>
          <Mark n={7} />
          <span className="rounded-admin-md border border-admin-border px-3 py-1.5 text-xs">Restore built-in order</span>
          <span className="rounded-admin-md border border-admin-border px-3 py-1.5 text-xs">History</span>
          <Mark n={8} />
        </div>
      </div>
      <ol className="grid gap-1.5 text-sm text-admin-fg-default sm:grid-cols-2">
        <li className="flex gap-2"><Mark n={1} /><span>The pipeline. Each card is one of the five.</span></li>
        <li className="flex gap-2"><Mark n={2} /><span>Version. Every save makes a new version; History lists them.</span></li>
        <li className="flex gap-2"><Mark n={3} /><span>Where the next submission starts: the first step that is on and ready.</span></li>
        <li className="flex gap-2"><Mark n={4} /><span>The provider and exact model that last answered, read from the call record.</span></li>
        <li className="flex gap-2"><Mark n={5} /><span>Green = the Claude API step sends the approved model. Amber lists any other model seen in the last 7 days.</span></li>
        <li className="flex gap-2"><Mark n={6} /><span>The ordered steps. Top is tried first; drag or use the arrows; the switch turns a step on or off here only.</span></li>
        <li className="flex gap-2"><Mark n={7} /><span>Nothing changes until you press Save order. Discard abandons edits.</span></li>
        <li className="flex gap-2"><Mark n={8} /><span>Undo tools: factory order, or any earlier version from History.</span></li>
      </ol>
    </div>
  );
}

function nameOf(provider: string, names: Record<string, string> | undefined): string {
  return names?.[provider] ?? FRIENDLY_NAMES[provider] ?? provider;
}

/** The saved order of one stage as flowchart nodes: trigger, each step (off steps dashed), the safe outcome. */
function stageFlow(
  stage: PipelineStage | undefined,
  fallbackOrder: Array<{ provider: string; model?: string }>,
  trigger: FlowNode,
  success: FlowNode,
  failure: FlowNode,
  names: Record<string, string> | undefined,
  live: boolean,
): FlowNode[] {
  interface FlowHop {
    provider: string;
    model: string | undefined;
    enabled: boolean;
    attempts: number;
    seconds: number;
    status: string;
  }
  const hops: FlowHop[] = stage
    ? stage.hops.map((h) => ({ provider: h.provider, model: h.model ?? undefined, enabled: h.enabled, attempts: h.attempts, seconds: h.budgetSeconds, status: h.status }))
    : fallbackOrder.map((h) => ({ provider: h.provider, model: h.model, enabled: true, attempts: 1, seconds: 0, status: 'ready' }));

  const nodes: FlowNode[] = [trigger];
  let firstEnabledSeen = false;
  hops.forEach((h) => {
    if (!h.enabled) {
      nodes.push({ title: nameOf(h.provider, names), detail: 'Switched OFF in this pipeline: skipped, never called.', tone: 'off', arrow: 'skipped' });
      return;
    }
    const unusable = h.status !== 'ready';
    const first = !firstEnabledSeen && !unusable;
    if (!unusable) firstEnabledSeen = true;
    const detail = [
      h.model ? `Model: ${h.model}` : null,
      !live ? `${h.attempts} attempt${h.attempts === 1 ? '' : 's'}${h.seconds ? `, ${h.seconds}s each` : ''}` : null,
      unusable ? `Left out of the next run: ${h.status.replace(/^[^:]+:\s*/, '')}` : null,
    ].filter(Boolean).join(' · ');
    nodes.push({
      title: `${first ? 'Primary: ' : unusable ? 'Unavailable: ' : 'Backup: '}${nameOf(h.provider, names)}`,
      detail,
      tone: unusable ? 'warn' : first ? 'step' : 'backup',
      arrow: nodes.length === 1 ? 'starts here' : 'if the step before fails',
    });
  });
  nodes.push({ ...success, arrow: 'a step succeeds' });
  nodes.push({ ...failure, arrow: 'every step fails' });
  return nodes;
}

export interface PipelineGuideProps {
  stages?: PipelineStage[] | null;
  providerNames?: Record<string, string>;
}

export function PipelineGuide({ stages, providerNames }: PipelineGuideProps) {
  const rootRef = useRef<HTMLDivElement | null>(null);
  const [expanded, setExpanded] = useState(false);

  // Restores the page after printing, however the dialog was closed.
  useEffect(() => {
    const restore = () => {
      document.body.classList.remove('print-ai-guide');
      rootRef.current?.querySelectorAll('details').forEach((d) => {
        if (d.dataset.wasOpen === '0') d.open = false;
        delete d.dataset.wasOpen;
      });
    };
    window.addEventListener('afterprint', restore);
    return () => window.removeEventListener('afterprint', restore);
  }, []);

  function downloadPdf() {
    setExpanded(true);
    // Let the section mount and expand, then print only this guide (see the @media print rules below).
    window.setTimeout(() => {
      rootRef.current?.querySelectorAll('details').forEach((d) => {
        d.dataset.wasOpen = d.open ? '1' : '0';
        d.open = true;
      });
      document.body.classList.add('print-ai-guide');
      window.print();
    }, 150);
  }

  const stage = (key: string) => stages?.find((s) => s.stageKey === key);
  const live = stages !== null && stages !== undefined;

  return (
    <div id="ai-pipeline-guide" ref={rootRef} className="space-y-3">
      <style>{`
        @media print {
          body.print-ai-guide * { visibility: hidden !important; }
          body.print-ai-guide #ai-pipeline-guide,
          body.print-ai-guide #ai-pipeline-guide * { visibility: visible !important; }
          body.print-ai-guide #ai-pipeline-guide { position: absolute; left: 0; top: 0; width: 100%; }
          body.print-ai-guide #ai-pipeline-guide details { break-inside: avoid-page; }
        }
      `}</style>

      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="min-w-0">
          <p className="text-sm text-admin-fg-default">
            Everything you need to run the AI pipelines yourself: what each pipeline does, how to switch things on and
            off, change the order, see which keys are saved (keys are edited on AI Providers), and read the costs. {live ? 'The diagrams below show your current saved order.' : 'The diagrams show the built-in order until the page has loaded.'}
          </p>
        </div>
        <div className="flex gap-2 print:hidden">
          <Button variant="outline" size="sm" onClick={() => setExpanded((v) => !v)} aria-expanded={expanded}>
            {expanded ? 'Hide the guide' : 'Open the guide'}
          </Button>
          <Button size="sm" onClick={downloadPdf}>
            <Download className="h-4 w-4" aria-hidden="true" />
            Download PDF
          </Button>
        </div>
      </div>

      {expanded && (
        <div className="space-y-3">
          {/* 0 — the big picture */}
          <Section id="overview" title="1. The whole system on one page">
            <p className="text-sm text-admin-fg-default">
              Five pipelines sit between a candidate and a result. Each one is an ordered list of providers: the first
              working one answers, the others are backups that take over automatically if it fails. You never edit code:
              you edit the order and the on/off switches on this page.
            </p>
            <Flow
              label="Overview of the five pipelines"
              nodes={[
                { title: 'Candidate writes a letter', detail: 'Saved first, so nothing is ever lost.', tone: 'start' },
                { title: 'Writing grading', detail: 'Pipeline 1', tone: 'step', arrow: 'submit' },
                { title: 'Writing reviewer', detail: 'Pipeline 2 (optional second reader)', tone: 'backup', arrow: 'grade exists' },
                { title: 'Result shown', tone: 'result', arrow: 'done' },
              ]}
            />
            <Flow
              label="Overview of the Speaking pipelines"
              nodes={[
                { title: 'Candidate starts the role-play', tone: 'start' },
                { title: 'Live voice agent', detail: 'Pipeline 5 (the patient talks)', tone: 'step', arrow: 'conversation' },
                { title: 'Speaking grading', detail: 'Pipeline 3', tone: 'step', arrow: 'transcript saved' },
                { title: 'Speaking reviewer', detail: 'Pipeline 4 (optional)', tone: 'backup', arrow: 'grade exists' },
                { title: 'Provisional result shown', tone: 'result', arrow: 'done' },
              ]}
            />
            <Callout title="Two rules the system keeps for you">
              <p>A candidate never loses work: submissions are saved before any provider is called, and a failed grade stays retryable.</p>
              <p>Every change you save is recorded with who, when and why, and can be undone from History.</p>
            </Callout>
          </Section>

          <Section id="tour" title="2. A tour of one pipeline card (what each part of the screen is)">
            <ScreenTour />
          </Section>

          {/* A — the five pipelines */}
          <Section id="pipelines" title="3. The five pipelines: who is primary, who is backup, how fallback works">
            <div className="space-y-6">
              <div className="space-y-2">
                <p className="font-semibold text-admin-fg-strong">Pipeline 1: Writing grading</p>
                <p className="text-sm text-admin-fg-default">Grades every submitted letter. It cannot be switched off as a whole. The permanent order is the paid Anthropic API first (spending the monthly credit), then the Claude Max subscription pool, then the Google Gemini API as the final fallback. The approved model is Claude Opus 5.5 at HIGH effort on every Claude route (subscription and paid API).</p>
                <Flow
                  label="Writing grading flow"
                  nodes={stageFlow(
                    stage('writing.grade'),
                    [{ provider: 'anthropic' }, { provider: 'writing-claude-sub' }, { provider: 'gemini-text' }],
                    { title: 'Letter submitted', tone: 'start' },
                    { title: 'Grade saved and shown', tone: 'result' },
                    { title: 'Letter stays saved and can be retried', detail: 'The candidate is not charged twice.', tone: 'warn' },
                    providerNames,
                    false,
                  )}
                />
              </div>

              <div className="space-y-2">
                <p className="font-semibold text-admin-fg-strong">Pipeline 2: Writing reviewer</p>
                <p className="text-sm text-admin-fg-default">A second reader of a finished grade. It has its own on/off switch and its own order.</p>
                <Flow
                  label="Writing reviewer flow"
                  nodes={stageFlow(
                    stage('writing.grade.review'),
                    [{ provider: 'writing-codex-sub' }, { provider: 'anthropic' }, { provider: 'z-ai' }],
                    { title: 'A Writing grade exists', tone: 'start' },
                    { title: 'Reviewer may adjust the grade', detail: 'Only through the controlled applier.', tone: 'result' },
                    { title: 'Grade kept as it was', detail: 'A failed review never blocks the candidate.', tone: 'warn' },
                    providerNames,
                    false,
                  )}
                />
                <p className="text-2xs text-admin-fg-muted">Reviewer switched off: the grade is published on the first grader alone and no review cost is spent.</p>
              </div>

              <div className="space-y-2">
                <p className="font-semibold text-admin-fg-strong">Pipeline 3: Speaking grading</p>
                <p className="text-sm text-admin-fg-default">Grades the saved transcript of a role-play (one card) or a full two-card mock. The permanent order is the paid Anthropic API first, then the Claude Max subscription pool, then Gemini. The approved model is Claude Opus 5.5 at HIGH effort on every Claude route.</p>
                <Flow
                  label="Speaking grading flow"
                  nodes={stageFlow(
                    stage('speaking.grade'),
                    [{ provider: 'anthropic' }, { provider: 'writing-claude-sub' }, { provider: 'gemini-text' }],
                    { title: 'Transcript saved', tone: 'start' },
                    { title: 'Provisional band shown', detail: 'Labelled as a provisional score while calibration is in progress.', tone: 'result' },
                    { title: 'Retryable; nothing is lost', tone: 'warn' },
                    providerNames,
                    false,
                  )}
                />
              </div>

              <div className="space-y-2">
                <p className="font-semibold text-admin-fg-strong">Pipeline 4: Speaking reviewer</p>
                <p className="text-sm text-admin-fg-default">Re-reads the transcript and the grade and may move each criterion by at most one band.</p>
                <Flow
                  label="Speaking reviewer flow"
                  nodes={stageFlow(
                    stage('speaking.grade.review'),
                    [{ provider: 'writing-codex-sub' }, { provider: 'anthropic' }, { provider: 'z-ai' }],
                    { title: 'Speaking grade exists', tone: 'start' },
                    { title: 'Review applied (±1 band per criterion)', tone: 'result' },
                    { title: 'Claude’s grade kept', detail: 'Any failure keeps the first grade; no retry loop.', tone: 'warn' },
                    providerNames,
                    false,
                  )}
                />
              </div>

              <div className="space-y-2">
                <p className="font-semibold text-admin-fg-strong">Pipeline 5: Speaking live voice</p>
                <p className="text-sm text-admin-fg-default">The voice of the patient in the role-play. New sessions use the order below; a session already running is never interrupted by a change.</p>
                <Flow
                  label="Live voice flow"
                  nodes={stageFlow(
                    stage('speaking.live_voice'),
                    [{ provider: 'openai' }, { provider: 'gemini' }],
                    { title: 'Candidate starts the conversation', tone: 'start' },
                    { title: 'Live conversation', tone: 'result' },
                    { title: 'Voice unavailable message; retry', tone: 'warn' },
                    providerNames,
                    true,
                  )}
                />
              </div>

              <Callout title="How automatic fallback works">
                <p>Steps are tried top to bottom. A step is skipped if it is switched off, its provider record is inactive, or it has no key. The step you are on gets its number of attempts within its time limit; if it fails (error, quota, timeout), the same submission moves to the next ready step. The next submission starts again at the top.</p>
                <p>Quota or credit errors never stop the candidate: they only move the work to the next step.</p>
              </Callout>
            </div>
          </Section>

          {/* B — enable / disable */}
          <Section id="onoff" title="4. Switching providers on and off, and what each switch really does">
            <div className="grid gap-3 md:grid-cols-2">
              <Callout title="Switch on one step (this pipeline only)">
                <p>Each row has an on/off switch. It affects only that pipeline. The provider stays available everywhere else. Use this to take one provider out of one stage.</p>
                <p>Press <strong>Save order</strong> for it to take effect. The change applies to the next grade or session on every server.</p>
              </Callout>
              <Callout title="Switch on the provider itself (global)" tone="warn">
                <p>On the <strong>AI Providers</strong> page, the Active switch turns a provider on or off for the whole platform (Keys &amp; providers on this page only shows the status). An inactive provider is skipped by every pipeline and by every other AI feature that uses it, and its steps show &ldquo;provider record inactive or missing&rdquo;.</p>
              </Callout>
              <Callout title="Switch the whole reviewer stage">
                <p>The reviewer sections have a top switch. Off means grades are published on the first grader alone. Grading stages cannot be switched off: at least one working step must always stay on.</p>
              </Callout>
              <Callout title="Claude Max has an extra guard" tone="warn">
                <p>Turning Claude Max off in a grading stage asks you to type <strong>DISABLE CLAUDE MAX</strong>. A banner at the top then reminds everyone that Claude Max is off (or that the paid Anthropic API is no longer the first step) and who changed it. &ldquo;Restore built-in order&rdquo; puts the paid Anthropic API first and Claude Max back in the chain.</p>
              </Callout>
            </div>
            <p className="font-semibold text-admin-fg-strong">What happens to a skipped provider</p>
            <p className="text-sm text-admin-fg-default">It is never called, never costs anything, and shows an &ldquo;Off&rdquo; or &ldquo;Unavailable&rdquo; badge. Runs already in progress finish on the order they started with.</p>
            <p className="font-semibold text-admin-fg-strong">How to confirm a change took effect</p>
            <Steps
              items={[
                <>The stage header shows a new version number (v7 → v8) and <strong>Next run starts on</strong> names the provider you expect.</>,
                <>Open <strong>History</strong>: your change is the top row with your name, the time and your reason.</>,
                <>After the next real submission, <strong>Last served by</strong> shows the provider and the exact model that answered. This is read from the call record, not from a setting.</>,
                <>Press <strong>Run check</strong> in <strong>Pipeline self-check</strong>: it confirms the plan follows the saved order and that switched-off steps were never called after the change.</>,
              ]}
            />
          </Section>

          {/* C — priorities */}
          <Section id="priorities" title="5. Changing priorities: worked example (Claude API first, Claude Max second)">
            <p className="text-sm text-admin-fg-default">The built-in permanent order answers grading with the paid Claude API first (spending the monthly API credit), keeps the Claude Max subscription as the second step, and keeps Gemini as the final fallback. This example shows how to reorder a stage: here, to spend subscription usage before paid credit by moving Claude Max to row 1.</p>
            <div className="grid gap-3 md:grid-cols-2">
              <Mock caption="Before: the built-in order, Claude API first.">
                <div className="space-y-1.5">
                  <MockRow n={1} name="Claude API (Anthropic)" status="Ready" hot />
                  <MockRow n={2} name="Claude Max subscription" status="Ready" hot />
                  <MockRow n={3} name="Google Gemini API" status="Ready" />
                </div>
              </Mock>
              <Mock caption="After: Claude Max first, Claude API second, third unchanged.">
                <div className="space-y-1.5">
                  <MockRow n={1} name="Claude Max subscription" status="Ready" hot />
                  <MockRow n={2} name="Claude API (Anthropic)" status="Ready" hot />
                  <MockRow n={3} name="Google Gemini API" status="Ready" />
                </div>
              </Mock>
            </div>
            <Steps
              items={[
                <>Find the <strong>Speaking grading</strong> card. Click the up arrow (or drag the grip) on <strong>Claude Max subscription</strong> until it is row 1.</>,
                <>Check <strong>Claude API (Anthropic)</strong> is row 2. Use the arrows if it is not.</>,
                <>Leave the third row (the approved fallback) as it is. A model that leaves Claude must have a passing benchmark run before it can be enabled: see section 6.</>,
                <>Check the model of the Claude API row says <strong>claude-opus-5-5</strong>. The &ldquo;Model check&rdquo; strip under the card must be green.</>,
                <>Type a short reason (for example &ldquo;Save the API credit, Max first&rdquo;) and press <strong>Save order</strong>. The header shows the new version.</>,
                <><strong>Verify:</strong> &ldquo;Next run starts on&rdquo; shows Claude Max. After the next candidate submission, &ldquo;Last served by&rdquo; shows <strong>Claude Max · claude-opus-5-5</strong>.</>,
              ]}
            />
            <Callout title="Go back, three ways">
              <p><strong>History → Restore this</strong> on any older row brings that exact order back as a new version (nothing is deleted).</p>
              <p><strong>Restore built-in order</strong> resets the stage to the factory order, which starts with the paid Claude API and keeps Claude Max second. It is also saved as a new version you can undo.</p>
              <p><strong>Discard</strong> abandons edits you have not saved yet.</p>
            </Callout>
            <Callout title="Automatic protection while the API credit runs low" tone="warn">
              <p>The permanent order spends the paid Anthropic API first. When the remaining monthly credit falls to the reserve (default $5) the Claude API step is run <em>after</em> Claude Max for new runs; at the floor (default $3) it is left out. Your saved order is not changed, and a banner under Credits &amp; grants says so.</p>
            </Callout>
          </Section>

          {/* D — providers and keys */}
          <Section id="providers" title="6. Providers, API keys, models, connection tests and benchmarks">
            <Steps
              items={[
                <><strong>Add or rotate a key.</strong> On the <strong>AI Providers</strong> page press <em>Edit</em> on the provider, paste the key and Save. It is encrypted on the server and never shown again; only a hint such as the last four characters is displayed.</>,
                <><strong>Choose the model.</strong> In the same editor type the model id, or press <em>Discover models</em> and pick from the list the provider reports.</>,
                <><strong>Test the connection.</strong> Press <em>Test</em> (on AI Providers, or in <strong>Keys &amp; providers</strong> here). A green <em>ok</em> with a latency means the key and model work. Anything else shows the reason (see the table below).</>,
                <><strong>Enable it globally.</strong> Tick <em>Active</em> in the AI Providers editor. Until a provider is active it cannot answer any pipeline.</>,
                <><strong>Add it to a pipeline.</strong> In the stage card choose it under <em>Add a step</em>, set its model, attempts and seconds, switch the step on.</>,
                <><strong>Set its priority.</strong> Move the row with the arrows or the grip, then <em>Save order</em>.</>,
                <><strong>Benchmark a new model first.</strong> A model that leaves Claude in a scoring stage must pass the benchmark: in <em>Benchmark a model</em> choose the stage, provider and model and press Run. A passing run gives a run id; paste it into the step&rsquo;s <em>Benchmark run id</em> field before saving. A run calls the model on a small test set, so it costs a few cents.</>,
              ]}
            />
            <div className="overflow-x-auto">
              <table className="w-full text-sm">
                <thead>
                  <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
                    <th className="px-3 py-2 text-start">You see</th>
                    <th className="px-3 py-2 text-start">It means</th>
                    <th className="px-3 py-2 text-start">What to do</th>
                  </tr>
                </thead>
                <tbody>
                  {[
                    ['Ready', 'The step will be used on the next run.', 'Nothing.'],
                    ['Off', 'You switched the step off in this pipeline.', 'Switch it on and Save order if you want it back.'],
                    ['provider record inactive or missing', 'The provider is not Active on the AI Providers page.', 'Tick Active on the AI Providers page.'],
                    ['no credential', 'The provider has no key saved.', 'Add the key on AI Providers, then Test.'],
                    ['Test: auth', 'The key was rejected.', 'Paste a fresh key on AI Providers and Save.'],
                    ['Test: rate_limited', 'The provider is throttling or the account is out of quota or credit.', 'Wait, or fund the account; the pipeline fails over meanwhile.'],
                    ['Permanent order banner', 'The paid Anthropic API is no longer the first step, or Claude Max has been switched off.', 'Fine if you did it on purpose; Restore built-in order puts the paid API first and Claude Max back in the chain.'],
                  ].map(([a, b, c]) => (
                    <tr key={a} className="border-t border-admin-border align-top">
                      <td className="px-3 py-2 font-medium text-admin-fg-strong">{a}</td>
                      <td className="px-3 py-2">{b}</td>
                      <td className="px-3 py-2">{c}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </Section>

          {/* E — usage and credits */}
          <Section id="costs" title="7. Usage, credits and costs: what every number means">
            <div className="overflow-x-auto">
              <table className="w-full text-sm">
                <thead>
                  <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
                    <th className="px-3 py-2 text-start">Term</th>
                    <th className="px-3 py-2 text-start">What it is</th>
                    <th className="px-3 py-2 text-start">Is money leaving your account?</th>
                  </tr>
                </thead>
                <tbody>
                  {[
                    ['Claude subscription usage', 'Calls answered by your Claude Max account. Shown as a quota gauge and request counts.', 'No. Label: Subscription ($0 incremental API cost).'],
                    ['Claude API usage', 'Calls answered by the paid Anthropic API, billed per token.', 'Yes, unless covered by promotional credit.'],
                    ['Codex / ChatGPT subscription usage', 'Calls answered by your ChatGPT Business / Codex accounts (the reviewers).', 'No. Same $0 incremental label.'],
                    ['Paid API usage', 'Any pay-per-token call: Claude API, Google Gemini API (text grading fallback), GLM, OpenAI/Gemini live voice.', 'Yes.'],
                    ['Promotional API credits', 'A prepaid grant (for example $200 Anthropic). API usage on that provider draws it down first.', 'Not until the grant is used up.'],
                    ['Internally estimated cost', 'Provider-reported tokens × list price, or live-voice minutes × your rate. Estimates, not invoices.', 'It estimates what would be billed.'],
                    ['Actual paid expense', 'Gross API usage minus promotional credits consumed, still an estimate until you check the provider invoice.', 'This is the real out-of-pocket figure.'],
                  ].map(([a, b, c]) => (
                    <tr key={a} className="border-t border-admin-border align-top">
                      <td className="px-3 py-2 font-medium text-admin-fg-strong">{a}</td>
                      <td className="px-3 py-2">{b}</td>
                      <td className="px-3 py-2">{c}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <Callout title="Worked example with the $200 Anthropic promotional credit" tone="ok">
              <p>Start: grant $200, nothing used.</p>
              <p>100 Writing letters are graded through the Claude API at about $0.30 each → <strong>gross API consumption $30</strong>, <strong>credits consumed $30</strong>, <strong>estimated remaining $170</strong>, <strong>out-of-pocket $0</strong>.</p>
              <p>20 more letters are answered by Claude Max → <strong>Subscription ($0 incremental API cost)</strong>. They show an API-equivalent value for comparison, but it is not charged and does not reduce the grant.</p>
              <p>Live voice: 500 connected minutes at your rate of $0.12 → <strong>$60</strong>. The grant is Anthropic-only, so this is <strong>out-of-pocket $60</strong> (it appears on the OpenAI invoice).</p>
              <p>Total Writing cost per letter = grading cost + reviewer cost. Total Speaking cost = live voice + grading + reviewer (+ the audio judge).</p>
            </Callout>
            <Callout title="Reading the Cost by stage section" tone="info">
              <p>The headline table shows Today, 7 days, 30 days and all time side by side. Below it, each component lists provider, model, requests, failed attempts, retries, tokens and cost. Totals include every call: failures, retries and paid reviewer fallbacks.</p>
              <p>Live voice audio goes straight from the candidate&rsquo;s browser to OpenAI or Gemini, so the server meters connected minutes and, when the provider reports it, the token usage. Calibrate once: the provider&rsquo;s live-voice invoice ÷ metered minutes (and ÷ reported tokens), then save the rates under <strong>Live voice rate</strong>. Until you do, the row is labelled &ldquo;Assumed&rdquo;.</p>
              <p>Press <strong>Run reconciliation</strong> for an on-demand check that the stage totals add up to the full usage ledger and that letters match completed evaluations.</p>
            </Callout>
          </Section>

          {/* Scheduled changes */}
          <Section id="schedules" title="8. Scheduled changes and the grading fallback sequence">
            <p className="text-sm text-admin-fg-default">
              A grade is always attempted in the order below. Each step is tried only after the one before it has
              actually failed (an error, a quota or credit answer, or its time limit), and only inside the same
              submission; the next submission starts at the top again.
            </p>
            <Flow
              label="Grading fallback sequence (permanent)"
              nodes={[
                { title: 'Submission arrives', detail: 'Saved first, so nothing is lost.', tone: 'start' },
                { title: '1. Claude API (Anthropic)', detail: 'Paid per token, spending the monthly API credit first.', tone: 'step', arrow: 'starts here' },
                { title: '2. Claude Max', detail: 'Your one Max subscription account; it serves whenever the API is low, unverified or unavailable.', tone: 'backup', arrow: 'API failed' },
                { title: '3. Google Gemini API', detail: 'Final fallback. Codex and Z.AI are switched off in grading.', tone: 'backup', arrow: 'Max failed' },
                { title: 'Grade saved', tone: 'result', arrow: 'a step succeeds' },
                { title: 'Retryable; nothing is lost', tone: 'warn', arrow: 'every step fails' },
              ]}
            />
            <Callout title="This order is permanent" tone="ok">
              <p>This is the built-in permanent order (owner directive 2026-10-15): the paid Anthropic API first, then the Claude Max subscription pool, then Gemini. The earlier plan to reverse it to Claude Max first on 25 October 2026 has been <strong>cancelled</strong>, so no scheduled change will flip it.</p>
              <p>The credit guard still protects the last of the credit: near the reserve the API step runs after Claude Max for new runs, and near the floor it is left out. That is shown under Credits &amp; grants.</p>
            </Callout>
            <Steps
              items={[
                <>Arrange the order and switches you want in a pipeline card, but <strong>do not press Save order</strong>.</>,
                <>In <strong>Scheduled changes</strong> choose that pipeline and the date and time, add a title and reason, press <strong>Schedule this order</strong>.</>,
                <>The row appears with status <em>Scheduled</em>. <strong>Cancel</strong> removes it before its time. After its time the status is <em>Applied</em> with the version it created.</>,
                <>The same safeguards as Save order apply: switching Claude Max off asks you to type DISABLE CLAUDE MAX, and a model that leaves Claude needs a passing benchmark run id.</>,
              ]}
            />
            <Callout title="What a schedule does not do" tone="warn">
              <p>It changes only the <strong>order and on/off switches</strong>. Model, attempts and time limit stay as saved for steps that already exist. It never touches the reviewers or live voice unless you schedule those pipelines yourself.</p>
              <p>The promotional-credit guard still protects the last of the credit: near the reserve the API step is moved behind Claude Max for new runs, and near the floor it is left out. That is shown under Credits &amp; grants.</p>
              <p>A manual change made before a schedule falls due does not cancel it; the schedule still applies at its time. Cancel it here if you no longer want it.</p>
            </Callout>
          </Section>

          {/* Safety */}
          <Section id="safety" title="9. What is protected, and what to do if something looks wrong">
            <ul className="list-disc space-y-1 pl-5 text-sm text-admin-fg-default">
              <li>A grading stage always keeps at least one working step; you cannot save an order that would leave it empty.</li>
              <li>Every save is versioned and audited; History shows who changed what and why. Nothing is ever deleted by Restore.</li>
              <li>Keys are encrypted on the server and never sent back to the browser.</li>
              <li>If a page figure looks wrong, press <strong>Refresh</strong>; cost and usage figures are cached for up to 60 seconds.</li>
              <li>If a candidate reports a failed grade: the submission is saved and retryable. Check <strong>Last served by</strong> and the self-check for the stage.</li>
            </ul>
          </Section>
        </div>
      )}

      {!expanded && (
        <div className="flex flex-wrap gap-2 print:hidden">
          <Badge variant="muted">Five pipelines</Badge>
          <Badge variant="muted">On / off controls</Badge>
          <Badge variant="muted">Priority example</Badge>
          <Badge variant="muted">Keys and benchmarks</Badge>
          <Badge variant="muted">Costs and credits</Badge>
        </div>
      )}
    </div>
  );
}
