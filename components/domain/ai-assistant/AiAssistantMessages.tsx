'use client';

import { AlertTriangle, FileText } from 'lucide-react';
import Link from 'next/link';
import { useEffect, useState } from 'react';
import { Button } from '@/components/ui/button';
import { blockDir, MarkdownContent } from '@/components/ui/markdown-content';
import { splitActionLines, toInternalPath, type ActionLine } from '@/lib/ai-assistant/action-lines';
import { documentFromRow, documentProvenance, documentSizeLabel } from '@/lib/ai-assistant/documents';
import type { AiMessage, MessageCitation, StreamingStatus, ToolCallInfo } from '@/lib/ai-assistant/types';
import { postCompanionFeedback } from '@/lib/api/companion';
import { stashCheckoutContinuation } from '@/lib/companion/checkout-continuation';

export interface AiAssistantMessagesProps {
  messages: AiMessage[];
  streamingContent?: string;
  /** Sources for the turn currently streaming. */
  streamingCitations?: MessageCitation[];
  /**
   * Live turn phase. A long admin task against a large codebase can spend
   * whole minutes "thinking" or running one tool before any text streams —
   * without this, that gap renders as nothing changing at all, which reads
   * exactly like the assistant has frozen. Optional so the empty-state and
   * plain-text-streaming test fixtures upstream keep working unchanged.
   */
  streamingStatus?: StreamingStatus;
  /** Tool calls for the turn currently streaming, most recent last. */
  activeToolCalls?: ToolCallInfo[];
  /** Re-send a learner message that did not reach Sami (same id, so it is never duplicated). */
  onRetryMessage?: () => void;
  /** Shown when the conversation has nothing in it yet. */
  emptyLabel?: string;
  /**
   * Hide stored tool results and tool-call-only assistant rows. A learner reads a conversation,
   * not the assistant's internal lookups; staff consoles leave this off to inspect them.
   */
  hideToolActivity?: boolean;
  /**
   * Called when the learner follows a link button under an answer. The floating panel passes its close
   * handler so it does not sit on top of the page it just opened; the full-page companion passes nothing.
   */
  onNavigate?: () => void;
  /**
   * Show "Report wrong link" under a link answer. The feedback endpoint is learner-only, so staff
   * (admin / expert) surfaces pass `false`. Defaults to `true`: the learner companion page passes nothing.
   */
  allowWrongLinkReport?: boolean;
}

/**
 * Authority class → the short label a learner can actually act on. An official
 * exam fact and Dr Hesham's teaching method are different kinds of claim, and
 * the source specification is explicit that the two must not read alike.
 */
const AUTHORITY_LABELS: Record<string, string> = {
  OfficialCurrentFact: 'Official exam fact',
  DrHeshamApprovedMethod: 'Dr Hesham’s method',
  ProfessionApprovedMethod: 'Profession rulebook',
  CourseMaterial: 'Course material',
  PlatformSupport: 'Platform',
  CandidateEvidence: 'Your own work',
  AdminOverride: 'Correction',
};

export function AiAssistantMessages({
  messages,
  streamingContent,
  streamingCitations,
  streamingStatus,
  activeToolCalls,
  onRetryMessage,
  emptyLabel = 'Start a conversation with Sami',
  hideToolActivity = false,
  onNavigate,
  allowWrongLinkReport = true,
}: AiAssistantMessagesProps) {
  const isStreaming = streamingContent !== undefined;

  // P08 client wiring — when a companion_upgrade tool result arrives carrying a
  // checkout-return continuation ref, stash it so the payment-return page can
  // resolve it after checkout. Rendering-scoped: it re-checks as messages land.
  useEffect(() => {
    for (const message of messages) {
      for (const call of message.toolCalls ?? []) {
        if (call.toolName !== 'companion_upgrade' || !call.result) continue;
        try {
          const parsed = JSON.parse(call.result) as { continuation_ref?: string; thread_id?: string };
          if (parsed.continuation_ref) {
            stashCheckoutContinuation(parsed.continuation_ref, parsed.thread_id ?? message.threadId ?? '');
          }
        } catch {
          /* result is not JSON — nothing to stash */
        }
      }
    }
  }, [messages]);

  const visibleMessages = hideToolActivity
    ? messages.filter((m) => m.role !== 'tool' && !(m.role === 'assistant' && !(m.content ?? '').trim()))
    : messages;

  if (visibleMessages.length === 0 && !isStreaming) {
    return (
      <div className="flex h-full items-center justify-center text-sm text-muted">
        {emptyLabel}
      </div>
    );
  }

  return (
    <div className="space-y-4">
      {visibleMessages.map((msg) => (
        <MessageBubble
          key={msg.id}
          message={msg}
          onRetry={onRetryMessage}
          onNavigate={onNavigate}
          allowWrongLinkReport={allowWrongLinkReport}
        />
      ))}
      {isStreaming && activeToolCalls && activeToolCalls.length > 0 && (
        <div className="space-y-2" data-testid="active-tool-calls">
          {activeToolCalls.map((tc) => (
            <ActiveToolCallCard key={tc.id} toolCall={tc} />
          ))}
        </div>
      )}
      {streamingContent !== undefined && (
        // Same box as the finished answer (mr-8): a different width here made the whole reply reflow when it completed.
        <div className="mr-8 rounded-lg bg-background-light p-3" data-testid="streaming-message">
          {streamingContent === '' && streamingStatus !== 'tool-calling' ? (
            <WaitingForAnswer />
          ) : (
            <>
              <MarkdownContent markdown={streamingContent} className="prose prose-sm max-w-none" plain />
              <span className="inline-block h-4 w-1 animate-pulse bg-primary" data-testid="streaming-cursor" />
            </>
          )}
          <CitationList citations={streamingCitations} />
        </div>
      )}
    </div>
  );
}

function WaitingForAnswer() {
  const [elapsedSeconds, setElapsedSeconds] = useState(0);
  useEffect(() => {
    const startedAt = Date.now();
    const timer = window.setInterval(() => {
      setElapsedSeconds(Math.floor((Date.now() - startedAt) / 1000));
    }, 1000);
    return () => window.clearInterval(timer);
  }, []);

  const elapsed = elapsedSeconds < 60
    ? `${elapsedSeconds}s`
    : `${Math.floor(elapsedSeconds / 60)}m ${elapsedSeconds % 60}s`;
  return (
    <span className="flex items-center gap-2 text-sm text-muted" data-testid="thinking-indicator">
      <ThinkingDots />
      <span>{elapsedSeconds < 30 ? 'Thinking…' : 'Waiting for the selected model…'} {elapsed}</span>
    </span>
  );
}

/**
 * A tool call still in flight (or just finished) for the turn currently
 * streaming. This is the only thing standing between a long tool run (e.g.
 * search_codebase over a large repo) and a screen that looks identical to a
 * frozen one for however long that tool takes.
 */
function ActiveToolCallCard({ toolCall }: { toolCall: ToolCallInfo }) {
  const done = toolCall.result !== undefined;
  return (
    <div
      className="rounded-lg border border-border bg-background-light p-3"
      data-testid="active-tool-call-card"
    >
      <div className="flex items-center gap-2 text-xs font-medium text-muted">
        {!done && <ThinkingDots />}
        <span>
          {done
            ? `${toolCall.isError ? 'Failed' : 'Ran'}: ${toolCall.toolName}`
            : `Running: ${toolCall.toolName}…`}
        </span>
      </div>
    </div>
  );
}

/** Three-dot pulse — a cheap, unambiguous "still working" signal that reads
 * as different from the idle empty state at a glance, not just on close
 * inspection of a static cursor. */
function ThinkingDots() {
  return (
    <span className="inline-flex gap-0.5" data-testid="thinking-dots" aria-hidden="true">
      <span className="h-1.5 w-1.5 animate-pulse rounded-full bg-muted [animation-delay:0ms]" />
      <span className="h-1.5 w-1.5 animate-pulse rounded-full bg-muted [animation-delay:150ms]" />
      <span className="h-1.5 w-1.5 animate-pulse rounded-full bg-muted [animation-delay:300ms]" />
    </span>
  );
}

function MessageBubble({
  message,
  onRetry,
  onNavigate,
  allowWrongLinkReport,
}: {
  message: AiMessage;
  onRetry?: () => void;
  onNavigate?: () => void;
  allowWrongLinkReport: boolean;
}) {
  const isUser = message.role === 'user';
  const isTool = message.role === 'tool';

  // A file attached to the conversation. Only its name and size are ever sent to the
  // browser; the text stays on the server for the model.
  if (message.role === 'document') {
    const doc = documentFromRow(message);
    if (!doc) return null;
    const provenance = documentProvenance(doc);
    return (
      <div
        className="rounded-lg border border-border bg-background px-3 py-2 text-xs"
        data-testid="document-message"
      >
        <div className="flex items-center gap-2">
          <FileText className="h-4 w-4 shrink-0" aria-hidden="true" />
          <span className="min-w-0 flex-1 truncate font-medium">{doc.fileName}</span>
          <span className="shrink-0 text-muted">{documentSizeLabel(doc)}</span>
        </div>
        {provenance.ocr && (
          <p className="mt-1 text-muted" data-testid="document-ocr-pages">{provenance.ocr}</p>
        )}
        {provenance.unread && (
          <p
            className="mt-1 flex items-center gap-1 font-medium text-danger-strong"
            data-testid="document-unread-pages"
          >
            <AlertTriangle className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
            {provenance.unread}
          </p>
        )}
      </div>
    );
  }

  if (isTool) {
    // A tool-role message carries its name on the wire DTO's scalar `toolName`
    // field (AiAssistantMessageDto), not on `toolCalls` — that array is only
    // ever populated on the preceding assistant message that issued the call.
    // `AiMessage` doesn't model this scalar, so it's read off the raw payload
    // rather than the always-empty `toolCalls[0]`.
    const toolName = (message as AiMessage & { toolName?: string }).toolName;
    return (
      <div className="rounded-lg border border-border bg-background-light p-3" data-testid="tool-call-card">
        <div className="text-xs font-medium text-muted mb-1">
          Tool: {toolName ?? 'unknown'}
        </div>
        <pre className="text-xs overflow-x-auto">{message.content}</pre>
      </div>
    );
  }

  // A deterministic answer ends with one markdown link per line: those lines become buttons under the text.
  // Only stored assistant answers are split; the streaming bubble and the scripted greeting render as before.
  const split = message.role === 'assistant' ? splitActionLines(message.content ?? '') : null;
  const body = split ? split.body : message.content;
  const actions = split ? split.actions : [];

  return (
    <div
      className={`rounded-lg p-3 ${isUser ? 'ml-8 bg-primary/10' : 'mr-8 bg-background-light'}`}
      data-testid={isUser ? 'user-message' : 'assistant-message'}
    >
      {/*
        Assistant output is markdown (the companion cites rules, lists steps and
        quotes short examples). The learner's own message is deliberately NOT
        parsed as markdown: it is untrusted input, and echoing it through a
        renderer changes what the learner sees themselves type.
      */}
      {isUser ? (
        <div dir={blockDir(message.content ?? '')} className="whitespace-pre-wrap text-sm">{message.content}</div>
      ) : (
        <MarkdownContent markdown={body} className="prose prose-sm max-w-none" plain />
      )}
      {actions.length > 0 && (
        <MessageActions
          message={message}
          actions={actions}
          onNavigate={onNavigate}
          allowReport={allowWrongLinkReport}
        />
      )}
      {!isUser && <CitationList citations={message.citations} />}
      {isUser && message.delivery === 'failed' && (
        <div className="mt-2 flex items-center justify-between gap-2 text-xs text-danger-strong" data-testid="message-not-sent">
          <span>Not sent.</span>
          {onRetry && (
            <button type="button" onClick={onRetry} className="rounded px-1.5 py-0.5 font-medium underline">
              Retry
            </button>
          )}
        </div>
      )}
    </div>
  );
}

type ReportState = 'idle' | 'sending' | 'sent' | 'error';

/**
 * The places a deterministic answer points to, as buttons, plus a way to say the first one was the wrong
 * place. A report opens a triage row an admin reads on Sami Navigation (`wrong_link:<path>` comment).
 */
function MessageActions({
  message,
  actions,
  onNavigate,
  allowReport,
}: {
  message: AiMessage;
  actions: ActionLine[];
  onNavigate?: () => void;
  allowReport: boolean;
}) {
  const [report, setReport] = useState<ReportState>('idle');
  // `window` does not exist while rendering on the server. An absolute link to this app is then a plain
  // anchor until the client renders it; stored answers only ever render on the client in practice.
  const origin = typeof window === 'undefined' ? '' : window.location.origin;
  // Reporting names a stored answer in a stored conversation: both ids must exist. Staff never report
  // (the feedback endpoint is learner-only), so their surfaces pass `allowReport={false}`.
  const canReport = allowReport && Boolean(message.id && message.threadId);

  const sendReport = async () => {
    if (report === 'sending' || report === 'sent') return;
    setReport('sending');
    const first = actions[0];
    try {
      await postCompanionFeedback({
        threadId: message.threadId,
        messageId: message.id,
        verdict: 'report',
        comment: `wrong_link:${toInternalPath(first.href, origin) ?? first.href}`,
      });
      setReport('sent');
    } catch {
      setReport('error');
    }
  };

  const reportLabel =
    report === 'sending'
      ? 'Sending…'
      : report === 'sent'
        ? 'Thanks — reported'
        : report === 'error'
          ? 'Try again'
          : 'Report wrong link';

  return (
    <div className="mt-3 flex flex-wrap items-center gap-2" role="group" aria-label="Links from this answer" data-testid="message-actions">
      {actions.map((action, index) => (
        <ActionButton
          key={`${index}:${action.href}`}
          action={action}
          primary={index === 0}
          origin={origin}
          onNavigate={onNavigate}
        />
      ))}
      {canReport && (
        <>
          <Button
            type="button"
            variant="ghost"
            size="xs"
            className="underline"
            disabled={report === 'sending' || report === 'sent'}
            onClick={() => void sendReport()}
          >
            {reportLabel}
          </Button>
          {report === 'error' && (
            <span role="alert" className="text-xs text-danger-strong">
              Could not send your report.
            </span>
          )}
        </>
      )}
    </div>
  );
}

/**
 * One link button. A link to this app goes through next/link so the page changes without a reload and the
 * live connection to Sami survives; anything else opens as an ordinary anchor in a new tab.
 */
function ActionButton({
  action,
  primary,
  origin,
  onNavigate,
}: {
  action: ActionLine;
  primary: boolean;
  origin: string;
  onNavigate?: () => void;
}) {
  const internalPath = toInternalPath(action.href, origin);
  return (
    <Button asChild variant={primary ? 'primary' : 'outline'} size="sm">
      {internalPath !== null ? (
        <Link href={internalPath} prefetch={false} onClick={onNavigate}>
          {action.label}
        </Link>
      ) : (
        <a href={action.href} target="_blank" rel="noopener noreferrer" onClick={onNavigate}>
          {action.label}
        </a>
      )}
    </Button>
  );
}

/**
 * The sources behind an answer, labelled by authority.
 *
 * Deliberately shows the source name, rule heading and location only — never the
 * source text. A citation says where a claim came from; reprinting the passage
 * here would turn the citation list into a second delivery channel for paid
 * material, which is exactly what the retriever's verbatim caps exist to prevent.
 */
function CitationList({ citations }: { citations?: MessageCitation[] }) {
  if (!citations || citations.length === 0) return null;

  return (
    <div className="mt-3 border-t border-border pt-2" data-testid="message-citations">
      <p className="text-xs font-semibold text-muted">Based on</p>
      <ul className="mt-1 space-y-1">
        {citations.map((citation) => (
          <li key={`${citation.ordinal}:${citation.sourceKey}`} className="text-xs text-muted">
            <span className="font-medium text-navy">[S{citation.ordinal}]</span>{' '}
            {citation.sourceTitle}
            {citation.heading ? ` — ${citation.heading}` : ''}
            {citation.pageNumber !== null && citation.pageNumber !== undefined
              ? ` (p.${citation.pageNumber})`
              : ''}
            {citation.timestampSeconds !== null && citation.timestampSeconds !== undefined
              ? ` (${formatTimestamp(citation.timestampSeconds)})`
              : ''}
            <span className="ms-1 rounded bg-background-light px-1 py-0.5 tile-label">
              {AUTHORITY_LABELS[citation.authority] ?? citation.authority}
            </span>
          </li>
        ))}
      </ul>
    </div>
  );
}

function formatTimestamp(totalSeconds: number): string {
  const minutes = Math.floor(totalSeconds / 60);
  const seconds = Math.floor(totalSeconds % 60);
  return `${minutes}:${String(seconds).padStart(2, '0')}`;
}
