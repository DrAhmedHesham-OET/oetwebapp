'use client';

import { useEffect, useRef, useState } from 'react';
import { usePathname } from 'next/navigation';
import { X, List, AlertCircle, Plus, Pencil, Trash2, Check } from 'lucide-react';
import { AiAssistantMessages } from './AiAssistantMessages';
import { AiAssistantInput } from './AiAssistantInput';
import { FreeSamiTrialBanner } from './FreeSamiTrialBanner';
import { SamiAvatar } from './SamiAvatar';
import { useTranslations } from 'next-intl';
import { friendlyAssistantError, useFreeSamiTrial } from '@/hooks/use-free-sami-trial';
import { useAiAssistantContext } from '@/contexts/ai-assistant-context';
import { buildSurfaceContext } from '@/lib/ai-assistant/surface-context';
import { useAuth } from '@/contexts/auth-context';
import { assistantEffortLabel, assistantModelLabel } from '@/lib/ai-assistant/model-label';
import { getAssistantRole } from '@/lib/ai-assistant/permissions';

export interface AiAssistantPanelProps {
  onClose: () => void;
}

/** A connection status shows only if it lasts this long: a quick re-sync (tab regained focus) is not worth a flash. */
const STATUS_DELAY_MS = 800;

/** True only once `active` has stayed true for `delayMs`; false again the moment it ends. */
function useAfterDelay(active: boolean, delayMs: number): boolean {
  const [elapsed, setElapsed] = useState(false);
  useEffect(() => {
    if (!active) return;
    const timer = window.setTimeout(() => setElapsed(true), delayMs);
    return () => {
      window.clearTimeout(timer);
      setElapsed(false);
    };
  }, [active, delayMs]);
  return active && elapsed;
}

/**
 * Chat panel for the AI Learning Companion.
 *
 * Until the companion programme this component held its own `useState` message
 * list and `handleSend` was a no-op comment, so nothing it displayed ever
 * reached the server. It now consumes {@link useAiAssistantContext}, which
 * wraps the SignalR streaming state machine in `hooks/use-ai-assistant.ts` —
 * that hook already handled connect, stream, cancel and thread management and
 * was simply not wired to any rendered component.
 *
 * See docs/ai-learning-companion/.
 */
export function AiAssistantPanel({ onClose }: AiAssistantPanelProps) {
  const { role } = useAuth();
  const isLearner = getAssistantRole(role) === 'learner';
  // Learners talk to Sami; the generic staff assistants keep their neutral name.
  const assistantLabel = isLearner ? 'Sami' : 'AI Assistant';
  const {
    messages,
    threads,
    activeThread,
    isStreaming,
    streamingContent,
    streamingStatus,
    citations,
    isConnected,
    connectionState,
    error,
    clearError,
    sendMessage,
    cancelTurn,
    selectThread,
    createNewThread,
    archiveThread,
    renameThread,
    threadModel,
    availableModels,
    modelGroups,
    modelsLoading,
    setThreadModel,
    activate,
    documents,
    uploadDocument,
    removeDocument,
    retryable,
    retryLastMessage,
    isRecovering,
  } = useAiAssistantContext();

  // The Free Sami Trial (10 text-only messages): counter, upgrade action and text-only composer.
  const t = useTranslations();
  const freeTrial = useFreeSamiTrial({ enabled: isLearner, isStreaming, error });

  const [showThreadList, setShowThreadList] = useState(false);
  const [renamingId, setRenamingId] = useState<string | null>(null);
  const [renameDraft, setRenameDraft] = useState('');
  const [confirmDeleteId, setConfirmDeleteId] = useState<string | null>(null);
  const renameInputRef = useRef<HTMLInputElement>(null);
  const pathname = usePathname();

  // The hub is opened lazily: showing the panel is what asks for it.
  useEffect(() => {
    activate();
  }, [activate]);

  useEffect(() => {
    if (renamingId) renameInputRef.current?.focus();
  }, [renamingId]);

  const handleSend = (content: string, attachments?: Parameters<typeof sendMessage>[2]) => {
    // The hook owns optimistic echo, streaming and persistence; fire and forget
    // here so a send failure surfaces through `error` rather than as an
    // unhandled rejection.
    // The floating panel opens on top of whatever the learner is doing, so the
    // route is the single most useful thing we can tell the companion.
    void sendMessage(content, buildSurfaceContext(pathname), attachments);
  };

  const handleRetry = () => {
    void retryLastMessage(buildSurfaceContext(pathname));
  };

  const reconnecting = connectionState === 'reconnecting'
    || connectionState === 'connecting'
    || connectionState === 'disconnected';

  const showReconnecting = useAfterDelay(reconnecting && messages.length > 0, STATUS_DELAY_MS);
  const showCatchingUp = useAfterDelay(!reconnecting && isRecovering, STATUS_DELAY_MS);

  const handleCancel = () => {
    void cancelTurn();
  };

  const startRename = (threadId: string, title: string | null) => {
    setConfirmDeleteId(null);
    setRenamingId(threadId);
    setRenameDraft(title ?? '');
  };

  const commitRename = () => {
    if (!renamingId) return;
    const trimmed = renameDraft.trim();
    if (trimmed) void renameThread(renamingId, trimmed);
    setRenamingId(null);
  };

  const [selectedModel, selectedEffort = ''] = (threadModel ?? '').split('|effort=');
  // The server lists each model's reasoning efforts (Claude on the Max subscription, OpenCode Go) and the
  // display names it owns; a model with no entry gets no effort control.
  const effortsFor = (model: string): string[] => {
    for (const g of modelGroups) {
      const efforts = g.efforts?.[model];
      if (efforts && efforts.length > 0) return efforts;
    }
    return [];
  };
  const labelFor = (model: string): string => {
    for (const g of modelGroups) {
      const label = g.labels?.[model];
      if (label) return label;
    }
    return assistantModelLabel(model);
  };
  const selectedEfforts = effortsFor(selectedModel);
  const effortLabel = !selectedModel.startsWith('claude-')
    ? 'Default'
    : selectedModel.includes('haiku') || selectedModel.includes('opus') ? 'Default (Medium)' : 'Default (High)';

  return (
    <div
      className="fixed bottom-[calc(var(--bottom-nav-height)+var(--safe-area-inset-bottom)+4.25rem)] right-3 z-50 flex h-[600px] max-h-[calc(100dvh-9rem)] w-[400px] max-w-[calc(100vw-1.5rem)] flex-col rounded-2xl border border-border bg-surface shadow-xl md:w-[450px] lg:bottom-24 lg:right-6 lg:max-h-[calc(100dvh-8rem)] max-sm:inset-x-3 max-sm:bottom-[calc(var(--bottom-nav-height)+var(--safe-area-inset-bottom)+0.5rem)] max-sm:top-[calc(4rem+var(--safe-area-inset-top))] max-sm:h-auto max-sm:max-h-none max-sm:w-auto max-sm:max-w-none"
      role="dialog"
      aria-label={assistantLabel}
    >
      {/* Header */}
      <div className="flex items-center justify-between border-b border-border px-4 py-3">
        <div className="flex items-center gap-2">
          {isLearner && <SamiAvatar size={28} title={null} />}
          <h2 className="text-sm font-semibold">{assistantLabel}</h2>
          <span
            data-testid="connection-state"
            data-state={connectionState}
            aria-live="polite"
            className={`h-2 w-2 rounded-full ${isConnected ? 'bg-success' : 'bg-warning'}`}
          >
            <span className="sr-only">
              {isConnected ? 'Connected' : `Connection ${connectionState}`}
            </span>
          </span>
        </div>
        <div className="flex items-center gap-2">
          <button
            onClick={() => setShowThreadList((prev) => !prev)}
            aria-label="Thread list"
            aria-expanded={showThreadList}
            className="touch-expand rounded p-2 hover:bg-background-light"
          >
            <List className="h-4 w-4" />
          </button>
          <button
            onClick={onClose}
            aria-label="Close"
            className="touch-expand rounded p-2 hover:bg-background-light"
          >
            <X className="h-4 w-4" />
          </button>
        </div>
      </div>

      {/* Thread list — conversations are server-authoritative: select
          reloads the row (title + model) so renames and picks survive
          reconnects, and the actions stay visible on touch (no hover). */}
      {showThreadList && (
        <div className="border-b border-border p-3" data-testid="thread-list">
          <div className="mb-2 flex items-center justify-between">
            <p className="text-xs text-muted">Previous conversations</p>
            <button
              onClick={() => {
                setRenamingId(null);
                setConfirmDeleteId(null);
                void createNewThread();
              }}
              aria-label="New conversation"
              className="touch-expand flex items-center gap-1 rounded px-2 py-1 text-xs hover:bg-background-light"
            >
              <Plus className="h-3 w-3" />
              New
            </button>
          </div>
          {threads.length === 0 ? (
            <p className="text-xs text-muted">No previous conversations yet.</p>
          ) : (
            <ul className="max-h-40 space-y-1 overflow-y-auto">
              {threads.map((thread) => {
                const isActive = activeThread?.id === thread.id;
                const isRenaming = renamingId === thread.id;
                const isConfirmingDelete = confirmDeleteId === thread.id;
                return (
                  <li key={thread.id} className={`group rounded px-1 py-0.5 ${isActive ? 'bg-background-light' : 'hover:bg-background-light'}`}>
                    {isRenaming ? (
                      <div className="flex items-center gap-1">
                        <input
                          ref={renameInputRef}
                          value={renameDraft}
                          maxLength={256}
                          onChange={(e) => setRenameDraft(e.target.value)}
                          onKeyDown={(e) => {
                            if (e.key === 'Enter') commitRename();
                            if (e.key === 'Escape') setRenamingId(null);
                          }}
                          aria-label="Conversation name"
                          className="min-w-0 flex-1 rounded border border-border bg-surface px-1.5 py-0.5 text-xs"
                        />
                        <button
                          onClick={commitRename}
                          aria-label="Save conversation name"
                          className="touch-expand rounded p-1 hover:bg-background"
                        >
                          <Check className="h-3.5 w-3.5" aria-hidden="true" />
                        </button>
                      </div>
                    ) : isConfirmingDelete ? (
                      <div className="flex items-center justify-between gap-1 px-1 py-0.5">
                        <span className="truncate text-xs text-muted">Delete this conversation?</span>
                        <span className="flex shrink-0 items-center gap-1">
                          <button
                            onClick={() => {
                              setConfirmDeleteId(null);
                              void archiveThread(thread.id);
                            }}
                            aria-label={`Confirm delete ${thread.title ?? 'Untitled conversation'}`}
                            className="rounded bg-danger px-1.5 py-0.5 text-2xs font-medium text-white hover:bg-danger-strong"
                          >
                            Delete
                          </button>
                          <button
                            onClick={() => setConfirmDeleteId(null)}
                            aria-label="Cancel delete"
                            className="rounded px-1.5 py-0.5 text-2xs hover:bg-background"
                          >
                            Keep
                          </button>
                        </span>
                      </div>
                    ) : (
                      <div className="flex items-center gap-0.5">
                        <button
                          onClick={() => void selectThread(thread.id)}
                          aria-current={isActive}
                          className={`min-w-0 flex-1 truncate rounded px-2 py-1 text-left text-xs ${isActive ? 'font-medium' : ''}`}
                        >
                          {thread.title ?? 'Untitled conversation'}
                        </button>
                        <span className="flex shrink-0 items-center group-hover:flex group-focus-within:flex max-md:flex">
                          <button
                            onClick={() => startRename(thread.id, thread.title)}
                            aria-label={`Rename ${thread.title ?? 'Untitled conversation'}`}
                            className="inline-flex items-center justify-center rounded p-1 text-muted hover:bg-background hover:text-navy pointer-coarse:min-h-11 pointer-coarse:min-w-11"
                          >
                            <Pencil className="h-3 w-3" aria-hidden="true" />
                          </button>
                          <button
                            onClick={() => setConfirmDeleteId(thread.id)}
                            aria-label={`Delete ${thread.title ?? 'Untitled conversation'}`}
                            className="inline-flex items-center justify-center rounded p-1 text-muted hover:bg-background hover:text-danger-strong pointer-coarse:min-h-11 pointer-coarse:min-w-11"
                          >
                            <Trash2 className="h-3 w-3" aria-hidden="true" />
                          </button>
                        </span>
                      </div>
                    )}
                  </li>
                );
              })}
            </ul>
          )}
        </div>
      )}

      {/* Owner decision (12 Oct 2026): candidates never see or choose the model; the provider is a
          global admin setting. Staff keep the server-filtered picker. */}
      {!isLearner && (
      <div className="flex flex-wrap items-center gap-2 border-b border-border px-4 py-2">
        <label htmlFor="assistant-model" className="shrink-0 text-xs font-medium text-muted">
          Model
        </label>
        <select
          id="assistant-model"
          aria-label="AI model for this conversation"
          value={selectedModel}
          disabled={modelsLoading || isStreaming}
          onChange={(e) => {
            const model = e.target.value;
            const keepEffort = selectedEffort && effortsFor(model).includes(selectedEffort) ? selectedEffort : '';
            void setThreadModel(model === '' ? null : keepEffort ? `${model}|effort=${keepEffort}` : model);
          }}
          className="min-w-0 flex-1 truncate rounded-lg border border-border bg-background px-2 py-1.5 text-xs focus:outline-none focus:ring-2 focus:ring-primary disabled:opacity-50"
        >
          <option value="">Default</option>
          {modelGroups.length > 0
            ? (
                <>
                  {modelGroups.map((group) => (
                    <optgroup key={group.provider || group.label} label={group.label}>
                      {group.models.map((model) => (
                        <option key={`${group.provider}:${model}`} value={model}>
                          {labelFor(model)}
                        </option>
                      ))}
                    </optgroup>
                  ))}
                  {selectedModel && !modelGroups.some((group) => group.models.includes(selectedModel)) && (
                    <option value={selectedModel}>{labelFor(selectedModel)} (unavailable)</option>
                  )}
                </>
              )
            : (availableModels.length > 0 ? availableModels : threadModel ? [threadModel] : []).map((model) => (
                <option key={model} value={model}>
                  {labelFor(model)}
                </option>
              ))}
        </select>
        {selectedEfforts.length > 0 && <div className="flex w-full items-center gap-2">
          <label htmlFor="assistant-claude-effort" className="shrink-0 text-xs font-medium text-muted">Reasoning effort</label>
          <select
            id="assistant-claude-effort"
            aria-label="Reasoning effort"
            value={selectedEffort}
            disabled={modelsLoading || isStreaming}
            onChange={(e) => void setThreadModel(e.target.value ? `${selectedModel}|effort=${e.target.value}` : selectedModel)}
            className="min-w-0 flex-1 rounded-lg border border-border bg-background px-2 py-1.5 text-xs focus:outline-none focus:ring-2 focus:ring-primary disabled:opacity-50"
          >
            <option value="">{effortLabel}</option>
            {selectedEfforts.map((effort) => (
              <option key={effort} value={effort}>{assistantEffortLabel(effort)}</option>
            ))}
          </select>
        </div>}
      </div>
      )}

      {/* A reply that never arrived: the message is saved; resending it cannot duplicate it. */}
      {retryable && !isStreaming && (
        <div
          role="status"
          data-testid="assistant-unanswered"
          className="flex items-center justify-between gap-2 border-b border-border bg-background-light px-4 py-2 text-xs"
        >
          <span>{assistantLabel} didn’t finish replying to your last message.</span>
          <button
            type="button"
            onClick={handleRetry}
            disabled={!isConnected}
            className="shrink-0 rounded px-1.5 py-0.5 font-medium underline disabled:opacity-50"
          >
            Retry
          </button>
        </div>
      )}

      {/* Error */}
      {error && (
        <div
          role="alert"
          data-testid="assistant-error"
          className="flex items-start gap-2 border-b border-border bg-danger/10 px-4 py-2 text-xs text-danger-strong"
        >
          <AlertCircle className="mt-0.5 h-3.5 w-3.5 shrink-0" />
          <span className="flex-1">{friendlyAssistantError(error)}</span>
          <button onClick={clearError} aria-label="Dismiss error" className="underline">
            Dismiss
          </button>
        </div>
      )}

      {/* Messages. The conversation lives on the server, so a dropped connection is a status, not a loss; the status
          floats over the top of the list and appears only if it lasts, so it never pushes the conversation down
          or flashes on a brief re-sync. */}
      <div className="relative flex min-h-0 flex-1 flex-col">
        {(showReconnecting || showCatchingUp) && (
          <div className="pointer-events-none absolute inset-x-0 top-1 z-10 flex justify-center px-3">
            <div
              role="status"
              data-testid={showReconnecting ? 'assistant-reconnecting' : undefined}
              className="rounded-full border border-border bg-surface/95 px-3 py-1 text-xs text-muted shadow-sm"
            >
              {showReconnecting ? 'Reconnecting… your conversation is saved.' : 'Catching up on your conversation…'}
            </div>
          </div>
        )}
        <div className="flex-1 overflow-y-auto p-4">
          <AiAssistantMessages
            messages={messages}
            streamingContent={isStreaming ? streamingContent : undefined}
            streamingCitations={isStreaming ? citations : undefined}
            streamingStatus={isStreaming ? streamingStatus : undefined}
            activeToolCalls={undefined}
            onRetryMessage={handleRetry}
            emptyLabel={isLearner ? 'Say hello to Sami' : undefined}
            hideToolActivity={true}
            onNavigate={onClose}
            allowWrongLinkReport={isLearner}
          />
        </div>
      </div>

      {/* Free Sami Trial counter + "Unlock Full Sami" (learners on no paid package only) */}
      <FreeSamiTrialBanner {...freeTrial} />

      {/* Input */}
      <AiAssistantInput
        onSend={handleSend}
        onCancel={handleCancel}
        isStreaming={isStreaming}
        disabled={!isConnected || freeTrial.exhausted}
        textOnly={freeTrial.trial !== null}
        textOnlyMessage={t('companion.freeTrial.textOnlyMessage')}
        documents={documents}
        onUploadDocument={uploadDocument}
        onRemoveDocument={(id) => void removeDocument(id)}
        placeholder={isLearner ? 'Message Sami…' : 'Type a message…'}
      />
    </div>
  );
}
