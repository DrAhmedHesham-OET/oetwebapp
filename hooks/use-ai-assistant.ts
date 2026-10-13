'use client';

/**
 * Main React hook for the AI Assistant.
 * Manages SignalR connection lifecycle, streaming state, message history, and thread management.
 *
 * Persistence model (owner directive, Sami candidate retest): the SERVER owns the conversation.
 * A learner's message is stored the moment it is accepted and the turn runs on the server
 * whether or not this socket survives, so nothing here may treat a dropped connection as a
 * lost message. After any gap — a backgrounded tab, a refresh, a network blip, another device —
 * this hook re-reads the stored thread and asks the server whether a turn is still running,
 * instead of guessing from local state.
 */

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { HubConnection } from '@microsoft/signalr';
import type {
  AiAssistantMessage,
  AiAssistantThread,
  AssistantDocument,
  AssistantRole,
  AssistantThreadState,
  StreamingStatus,
  ToolCallInfo,
} from '@/lib/ai-assistant/types';
import {
  createAssistantConnection,
  registerHubCallbacks,
  invokeStartTurn,
  invokeCancelTurn,
  mapHubState,
  packDocumentAttachment,
  type AssistantCitation,
  type AssistantConnectionState,
  type AssistantTurnAttachments,
} from '@/lib/ai-assistant/signalr';
import type { CompanionSurfaceContext } from '@/lib/ai-assistant/surface-context';
import {
  createThread as apiCreateThread,
  listThreads as apiListThreads,
  getMessages as apiGetMessages,
  getThreadState as apiGetThreadState,
  uploadThreadDocument as apiUploadThreadDocument,
  removeThreadDocument as apiRemoveThreadDocument,
  archiveThread as apiArchiveThread,
  renameThread as apiRenameThread,
  setThreadModel as apiSetThreadModel,
  listAssistantModels as apiListAssistantModels,
  type AssistantModelGroup,
} from '@/lib/ai-assistant/api';
import { getAssistantRole } from '@/lib/ai-assistant/permissions';
import { documentFromRow } from '@/lib/ai-assistant/documents';
import { isApiError } from '@/lib/api';
import type { UserRole } from '@/lib/types/auth';

// ─── Legacy exports for backward compatibility ──────────────────────────────

export type ConnectionState = 'disconnected' | 'connecting' | 'connected' | 'error';

export interface AssistantAttachmentInput {
  /** Raw image bytes for vision (sent as data URLs; UBAG ubag_attachments). */
  images?: Array<{ bytes: Uint8Array | ArrayBuffer; mimeType: string; fileName?: string }>;
  /** Extracted document text folded into the prompt (text-only path). */
  document?: { fileName: string; mimeType: string; text: string };
  /**
   * One recorded voice note. Transcribed server-side through the platform's
   * existing ASR pipeline; the transcript comes back on the `VoiceTranscript`
   * event so the learner can see what was heard before the answer arrives.
   */
  audio?: { bytes: Uint8Array | ArrayBuffer; mimeType: string };
}

/** Outcome of attaching a PDF. `message` is always safe to show the learner. */
export type AssistantDocumentUploadResult =
  | { ok: true; document: AssistantDocument }
  | { ok: false; code: string; message: string };

export interface UseAiAssistantReturn {
  // Connection
  connectionState: AssistantConnectionState;
  isConnected: boolean;

  // Streaming
  streamingStatus: StreamingStatus;
  streamingText: string;
  activeToolCalls: ToolCallInfo[];
  /** Sources for the turn currently streaming; empty when idle. */
  citations: AssistantCitation[];

  // Legacy compat
  isStreaming: boolean;
  streamingContent: string;

  // Messages & Threads
  messages: AiAssistantMessage[];
  threads: AiAssistantThread[];
  activeThread: AiAssistantThread | null;
  /** @deprecated Use activeThread */
  thread: AiAssistantThread | null;
  /** Documents attached to the active conversation (PDFs read on the server). */
  documents: AssistantDocument[];
  /**
   * The last learner message has no answer and nothing is running for it (a reply that
   * never arrived). `retryLastMessage` re-sends it under the same id, so it is never
   * duplicated.
   */
  retryable: { messageId: string; content: string } | null;
  /** True while the stored conversation is being re-read after a gap. */
  isRecovering: boolean;

  // Actions
  /**
   * Sends a turn. `context` is a bounded surface hint (route, resource,
   * question, video position) that lets the companion answer "this question".
   * Identifiers only — the server resolves meaning and entitlement.
   * `attachments` carries this turn's images (vision) and/or extracted
   * document text; both are turn-scoped, never persisted.
   */
  sendMessage: (content: string, context?: CompanionSurfaceContext, attachments?: AssistantAttachmentInput) => Promise<void>;
  /** Re-sends a message that has no answer (same id, so the server cannot double it). */
  retryLastMessage: (context?: CompanionSurfaceContext) => Promise<void>;
  /** Attaches a PDF to the conversation. Resolves with a typed outcome; never throws. */
  uploadDocument: (file: File) => Promise<AssistantDocumentUploadResult>;
  removeDocument: (documentId: string) => Promise<void>;
  cancelTurn: () => Promise<void>;
  /** @deprecated Use cancelTurn */
  cancelStream: () => void;
  selectThread: (threadId: string) => Promise<void>;
  createNewThread: (title?: string) => Promise<AiAssistantThread | undefined>;
  archiveThread: (threadId: string) => Promise<void>;
  renameThread: (threadId: string, title: string) => Promise<void>;
  refreshThreads: () => Promise<void>;

  // Per-conversation model override (null = feature-route default).
  threadModel: string | null;
  availableModels: string[];
  modelGroups: AssistantModelGroup[];
  modelsLoading: boolean;
  setThreadModel: (model: string | null) => Promise<void>;

  // Connection actions (legacy compat)
  connect: () => Promise<void>;
  disconnect: () => void;

  // Error
  error: string | null;
  clearError: () => void;
}

/** How long a recovering client keeps asking whether the server-side turn has finished. */
const MAX_RECOVERY_WAIT_MS = 15 * 60 * 1000;
const RECOVERY_POLL_MS = 2500;
const RECONNECT_DELAYS_MS = [1000, 3000, 6000, 15000, 30000];

/** SignalR errors that mean the socket died before the hub saw the turn (safe to send again once). */
const CONNECTION_LOST = /No Connection with that ID|Connection disconnected|connection was stopped|not in the 'Connected' State|Invocation canceled/i;

/** What actually went wrong when a send failed, in words, so a screenshot of the banner is diagnosable. */
function describeSendFailure(err: unknown): string {
  const raw = String((err as { message?: unknown } | null)?.message ?? err ?? '').replace(/^Error:\s*/i, '').trim();
  if (/unauthori[sz]ed|\b40[13]\b/i.test(raw)) return 'your sign-in has expired - reload the page';
  if (/\b429\b|too many requests/i.test(raw)) return 'too many requests for a moment';
  if (CONNECTION_LOST.test(raw)) return 'the connection to Sami dropped';
  if (/time(d)? ?out/i.test(raw)) return 'the server took too long to answer';
  return raw ? raw.slice(0, 120) : 'unknown error';
}

export function useAiAssistant(
  tokenOrOptions?: string | null | { token: string | null; autoConnect?: boolean; connectionKey?: string | null },
  userRole?: UserRole | null,
): UseAiAssistantReturn {
  // Handle both call signatures for backward compatibility
  const options = typeof tokenOrOptions === 'object' && tokenOrOptions !== null ? tokenOrOptions : null;
  const token = options ? options.token : (typeof tokenOrOptions === 'string' ? tokenOrOptions : null);
  // The hub is a long-polling connection per learner. Callers that only need
  // it once the learner actually opens the assistant pass `autoConnect: false`
  // until then; every other caller keeps the original connect-on-token default.
  const autoConnect = options?.autoConnect ?? true;
  const connectionKey = token ? options?.connectionKey ?? token : null;
  const tokenRef = useRef(token);
  tokenRef.current = token;
  const autoConnectRef = useRef(autoConnect);
  autoConnectRef.current = autoConnect;
  const turnRunningRef = useRef(false);
  const resolvedRole = userRole ?? 'learner';

  const [connectionState, setConnectionState] = useState<AssistantConnectionState>('disconnected');
  const [streamingStatus, setStreamingStatus] = useState<StreamingStatus>('idle');
  const [streamingText, setStreamingText] = useState('');
  const [activeToolCalls, setActiveToolCalls] = useState<ToolCallInfo[]>([]);
  // Citations for the turn currently streaming. Cleared as soon as they are
  // bound to the completed message, so one turn's sources never leak into the next.
  const [citations, setCitations] = useState<AssistantCitation[]>([]);
  const [messages, setMessages] = useState<AiAssistantMessage[]>([]);
  const [threads, setThreads] = useState<AiAssistantThread[]>([]);
  const [activeThread, setActiveThread] = useState<AiAssistantThread | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [retryable, setRetryable] = useState<{ messageId: string; content: string } | null>(null);
  const [isRecovering, setIsRecovering] = useState(false);
  // Per-conversation UBAG model override, mirrored from the active thread's
  // server row (thread.ModelOverride). Null = feature-route default.
  const [threadModel, setThreadModelState] = useState<string | null>(null);
  const [availableModels, setAvailableModels] = useState<string[]>([]);
  const [modelGroups, setModelGroups] = useState<AssistantModelGroup[]>([]);
  const [modelsLoading, setModelsLoading] = useState(false);

  const connectionRef = useRef<HubConnection | null>(null);
  const unsubRef = useRef<(() => void) | null>(null);
  const activeThreadRef = useRef<AiAssistantThread | null>(null);
  const activeToolCallsRef = useRef<ToolCallInfo[]>([]);
  const citationsRef = useRef<AssistantCitation[]>([]);
  const connectionAttemptRef = useRef(0);
  const threadModelRef = useRef<string | null>(null);
  const pendingVoiceTranscriptRef = useRef<string | null>(null);
  const pendingUserMessageIdRef = useRef<string | null>(null);
  // Keep only the latest send's attachments, in memory. A transport failure
  // must not turn Retry into a text-only question or require another upload.
  const pendingAttachmentsRef = useRef<{
    threadId: string;
    messageId: string;
    wire: AssistantTurnAttachments;
    context?: CompanionSurfaceContext;
  } | null>(null);
  const messagesRef = useRef<AiAssistantMessage[]>([]);
  // The one conversation this client has already auto-opened (or created) for the signed-in
  // learner. Stops the "open the latest conversation" step from running twice, and from
  // fighting a learner who deliberately started a new one.
  const bootstrappedRef = useRef(false);
  const recoveringThreadRef = useRef<string | null>(null);
  const pollTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const reconnectTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const reconnectAttemptsRef = useRef(0);
  const connectRef = useRef<() => Promise<void>>(async () => {});
  const recoverThreadRef = useRef<(threadId: string) => Promise<void>>(async () => {});
  // One polling chain at a time; a generation number lets stopPolling() retire an in-flight tick.
  const pollGenRef = useRef(0);
  const pollActiveRef = useRef(false);
  // Resolves when the "open the learner's conversation" step has finished, so a first send made
  // while it runs waits for it instead of creating a second, orphan conversation.
  const bootstrapPromiseRef = useRef<Promise<void> | null>(null);

  // Keep refs in sync
  useEffect(() => { activeThreadRef.current = activeThread; }, [activeThread]);
  useEffect(() => { activeToolCallsRef.current = activeToolCalls; }, [activeToolCalls]);
  useEffect(() => { citationsRef.current = citations; }, [citations]);
  useEffect(() => { threadModelRef.current = threadModel; }, [threadModel]);
  useEffect(() => { messagesRef.current = messages; }, [messages]);

  const assistantRole: AssistantRole = getAssistantRole(resolvedRole);

  // ─── Streaming-state helpers ────────────────────────────────────────────

  const resetStreaming = useCallback(() => {
    setStreamingStatus('idle');
    setStreamingText('');
    setActiveToolCalls([]);
    activeToolCallsRef.current = [];
    setCitations([]);
    citationsRef.current = [];
  }, []);

  const stopPolling = useCallback(() => {
    pollGenRef.current += 1;
    pollActiveRef.current = false;
    if (pollTimerRef.current) {
      clearTimeout(pollTimerRef.current);
      pollTimerRef.current = null;
    }
  }, []);

  const clearReconnectTimer = useCallback(() => {
    if (reconnectTimerRef.current) {
      clearTimeout(reconnectTimerRef.current);
      reconnectTimerRef.current = null;
    }
  }, []);

  /** Apply the server's verdict on whether the last learner message is unanswered. */
  const applyAwaitingReply = useCallback((state: AssistantThreadState | null, history: AiAssistantMessage[]) => {
    if (state && !state.turnRunning && !state.awaitingReply
      && pendingAttachmentsRef.current?.messageId === state.lastUserMessageId) {
      pendingAttachmentsRef.current = null;
    }
    if (!state || state.turnRunning || !state.awaitingReply || !state.lastUserMessageId) {
      setRetryable(null);
      return;
    }
    const row = history.find((m) => m.id === state.lastUserMessageId);
    setRetryable(row && row.content.trim()
      ? { messageId: row.id, content: row.content }
      : null);
  }, []);

  /**
   * The server is still answering. Ask it every couple of seconds until it is done, then read
   * the stored answer. This is what makes "left Chrome, came back" work: the live stream may
   * have been missed entirely, but the answer is stored the moment it exists.
   */
  const pollUntilTurnFinishes = useCallback((threadId: string) => {
    if (pollActiveRef.current) return;
    pollActiveRef.current = true;
    const generation = pollGenRef.current + 1;
    pollGenRef.current = generation;
    const startedAt = Date.now();

    // This chain is still the live one for this conversation.
    const alive = () => pollGenRef.current === generation && activeThreadRef.current?.id === threadId;
    const finish = () => {
      if (pollGenRef.current === generation) pollActiveRef.current = false;
    };

    const tick = async () => {
      pollTimerRef.current = null;
      if (!alive()) { finish(); return; }

      try {
        const state = await apiGetThreadState(threadId);
        if (!alive()) { finish(); return; }

        if (!state.turnRunning) {
          const history = await apiGetMessages(threadId);
          if (!alive()) { finish(); return; }
          turnRunningRef.current = false;
          pendingUserMessageIdRef.current = null;
          setMessages(history);
          resetStreaming();
          applyAwaitingReply(state, history);
          finish();
          return;
        }
      } catch {
        // Offline or a transient failure: keep waiting; the turn is not lost.
      }

      if (!alive()) { finish(); return; }
      if (Date.now() - startedAt > MAX_RECOVERY_WAIT_MS) {
        turnRunningRef.current = false;
        resetStreaming();
        setError('Sami is taking longer than usual. Your message is saved — reopen the conversation in a moment to see the reply.');
        finish();
        return;
      }
      pollTimerRef.current = setTimeout(() => void tick(), RECOVERY_POLL_MS);
    };

    pollTimerRef.current = setTimeout(() => void tick(), RECOVERY_POLL_MS);
  }, [applyAwaitingReply, resetStreaming]);

  /**
   * Re-read the stored conversation and the server's turn state. Safe to call at any time and
   * from any trigger (connect, reconnect, tab becoming visible, regained network): the stored
   * thread is authoritative, and a message that is only local (still being delivered, or
   * failed) is kept rather than dropped.
   */
  const recoverThread = useCallback(async (threadId: string) => {
    if (recoveringThreadRef.current === threadId) return;
    recoveringThreadRef.current = threadId;
    setIsRecovering(true);
    try {
      const [history, state] = await Promise.all([
        apiGetMessages(threadId),
        apiGetThreadState(threadId).catch(() => null),
      ]);
      if (activeThreadRef.current?.id !== threadId) return;

      const storedIds = new Set(history.map((m) => m.id));
      const localOnly = messagesRef.current.filter(
        (m) => m.delivery !== undefined && !storedIds.has(m.id),
      );
      setMessages(localOnly.length > 0 ? [...history, ...localOnly] : history);

      if (state?.turnRunning) {
        turnRunningRef.current = true;
        setRetryable(null);
        setStreamingStatus((current) => (current === 'idle' ? 'thinking' : current));
        pollUntilTurnFinishes(threadId);
        return;
      }

      // The server could not be asked: change nothing rather than guess.
      if (state === null) return;

      // A message this client is still handing to the hub is not stored yet, so "nothing is
      // running" is not news about it.
      const handingOver = pendingUserMessageIdRef.current;
      if (handingOver !== null && !storedIds.has(handingOver)) return;

      // Nothing is running on the server. Whatever this client was showing as in flight (its own
      // turn that ended while it was away, or one it watched start on another device and never
      // saw finish or get cancelled) is over, and its answer — if any — is in `history`.
      turnRunningRef.current = false;
      pendingUserMessageIdRef.current = null;
      resetStreaming();
      applyAwaitingReply(state, history);
    } catch (err) {
      console.error('[AI Assistant] Failed to recover conversation:', err);
    } finally {
      if (recoveringThreadRef.current === threadId) recoveringThreadRef.current = null;
      setIsRecovering(false);
    }
  }, [applyAwaitingReply, pollUntilTurnFinishes, resetStreaming]);

  recoverThreadRef.current = recoverThread;

  // ─── Connect ────────────────────────────────────────────────────────────

  const connect = useCallback(async () => {
    if (!token) {
      setError('No authentication token');
      return;
    }

    clearReconnectTimer();
    const attempt = connectionAttemptRef.current + 1;
    connectionAttemptRef.current = attempt;

    // Cleanup previous connection
    if (unsubRef.current) {
      unsubRef.current();
      unsubRef.current = null;
    }
    if (connectionRef.current && mapHubState(connectionRef.current.state) !== 'disconnected') {
      await connectionRef.current.stop().catch(() => {});
    }

    setConnectionState('connecting');
    let connection: HubConnection;
    try {
      connection = await createAssistantConnection(() => tokenRef.current, {
        // A dropped socket is NOT a lost turn: the message is already stored and the turn keeps
        // running on the server. Show the connection state, keep the "thinking" indicator, and
        // let the recovery step (below, on `connected`) pick the conversation back up.
        onReconnecting: () => {
          if (connectionAttemptRef.current !== attempt) return;
          setConnectionState('reconnecting');
        },
        onReconnected: () => {
          if (connectionAttemptRef.current !== attempt) return;
          reconnectAttemptsRef.current = 0;
          setConnectionState('connected');
        },
        onClose: () => {
          if (connectionAttemptRef.current !== attempt) return;
          setConnectionState('disconnected');
          // The library gave up (or the token was refused). Come back on our own: the server
          // is still holding the conversation, and an idle "offline" panel helps nobody.
          scheduleReconnect();
        },
      });
    } catch (err) {
      if (connectionAttemptRef.current !== attempt) return;
      console.error('[AI Assistant] Connection failed:', err);
      setConnectionState('disconnected');
      setError('Failed to connect to Sami. Retrying…');
      scheduleReconnect();
      return;
    }

    if (connectionAttemptRef.current !== attempt) {
      await connection.stop().catch(() => {});
      return;
    }

    connectionRef.current = connection;

    // Register hub callbacks
    const unsub = registerHubCallbacks(connection, {
      onTextDelta: (text: string) => {
        setStreamingStatus('streaming');
        setStreamingText((prev: string) => prev + text);
      },
      onToolCallStart: (toolCallId: string, toolName: string, args: string) => {
        setStreamingStatus('tool-calling');
        const next = [...activeToolCallsRef.current, { id: toolCallId, toolName, arguments: args }];
        activeToolCallsRef.current = next;
        setActiveToolCalls(next);
      },
      onToolCallResult: (toolCallId: string, result: string, isError: boolean) => {
        const next = activeToolCallsRef.current.map((tc) =>
          tc.id === toolCallId ? { ...tc, result, isError } : tc);
        activeToolCallsRef.current = next;
        setActiveToolCalls(next);
        setStreamingStatus('streaming');
      },
      onCitations: (incoming: AssistantCitation[]) => {
        // Arrive before the first token; bound to the message on completion.
        setCitations(incoming);
        citationsRef.current = incoming;
      },
      onVoiceTranscript: (text: string) => {
        // Hub already folded this into the stored user turn. Mirror it locally
        // so a voice-only send is not a blank bubble. Hold the text if the
        // optimistic bubble has not flushed yet — sendMessage reads the same ref.
        if (!text) return;
        pendingVoiceTranscriptRef.current = text;
        const id = pendingUserMessageIdRef.current;
        setMessages((prev) => {
          const idx = id ? prev.findIndex((m) => m.id === id) : -1;
          if (idx < 0) return prev;
          const last = prev[idx];
          pendingVoiceTranscriptRef.current = null;
          if (last.content.includes(text)) return prev;
          const next = [...prev];
          next[idx] = {
            ...last,
            content: last.content.trim() ? `${last.content}\n${text}` : text,
          };
          return next;
        });
      },
      onTurnComplete: (messageId: string, fullText: string) => {
        const wasMine = turnRunningRef.current;
        const completedUserId = pendingUserMessageIdRef.current;
        stopPolling();
        turnRunningRef.current = false;
        pendingVoiceTranscriptRef.current = null;
        pendingUserMessageIdRef.current = null;
        setRetryable(null);

        // The turn was started somewhere else (another device or tab on this account): this
        // client never saw the learner's question, so re-read the stored conversation rather
        // than appending an answer with nothing above it.
        if (!wasMine) {
          resetStreaming();
          const threadId = activeThreadRef.current?.id;
          if (threadId) {
            void apiGetMessages(threadId).then((history) => {
              if (activeThreadRef.current?.id === threadId) setMessages(history);
            }).catch(() => {});
          }
          return;
        }

        // D-SAMI-001: a completion carrying no text would render as a blank
        // bubble that looks like Sami ignored the message. The server treats an
        // empty completion as a provider failure; if one still arrives, surface
        // it as a retryable error rather than an empty turn.
        if (!fullText.trim()) {
          setError('[PROVIDER_EMPTY_COMPLETION] Sami returned an empty response for that turn. Please try again in a moment.');
          resetStreaming();
          return;
        }
        if (pendingAttachmentsRef.current?.messageId === completedUserId) {
          pendingAttachmentsRef.current = null;
        }
        const assistantMsg: AiAssistantMessage = {
          id: messageId,
          threadId: activeThreadRef.current?.id ?? '',
          role: 'assistant',
          content: fullText,
          createdAt: new Date().toISOString(),
          toolCalls: activeToolCallsRef.current.length > 0
            ? [...activeToolCallsRef.current]
            : undefined,
          citations: citationsRef.current.length > 0
            ? [...citationsRef.current]
            : undefined,
        };
        // Idempotent on id: a recovery read and the live completion can both deliver the
        // same answer, and it must appear once.
        setMessages((prev) => {
          const sent = prev.map((m) => (m.delivery === 'sending' ? { ...m, delivery: undefined } : m));
          return sent.some((m) => m.id === messageId) ? sent : [...sent, assistantMsg];
        });
        resetStreaming();
      },
      onTurnCancelled: () => {
        // Cancelled here or from another device on this account: the turn is over either way.
        stopPolling();
        turnRunningRef.current = false;
        pendingVoiceTranscriptRef.current = null;
        pendingUserMessageIdRef.current = null;
        resetStreaming();
      },
      onTurnError: (code: string, message: string) => {
        stopPolling();
        turnRunningRef.current = false;
        pendingVoiceTranscriptRef.current = null;
        const failedId = pendingUserMessageIdRef.current;
        pendingUserMessageIdRef.current = null;
        // A refusal that happened before the message was stored (attachment rejected, access
        // denied) must not make the bubble look as if Sami ignored it: mark it so it can be
        // retried, and keep the learner's text.
        if (failedId) {
          setMessages((prev) => prev.map((m) => (
            m.id === failedId && m.delivery === 'sending' ? { ...m, delivery: 'failed' } : m
          )));
        }
        setError(`[${code}] ${message}`);
        resetStreaming();
      },
    }, () => activeThreadRef.current?.id);

    unsubRef.current = unsub;

    // Start connection
    try {
      await connection.start();
      if (connectionAttemptRef.current !== attempt) {
        await connection.stop().catch(() => {});
        return;
      }
      reconnectAttemptsRef.current = 0;
      setConnectionState('connected');
      setError(null);
    } catch (err) {
      if (connectionAttemptRef.current !== attempt) return;
      unsub();
      if (unsubRef.current === unsub) {
        unsubRef.current = null;
      }
      if (connectionRef.current === connection) {
        connectionRef.current = null;
      }
      console.error('[AI Assistant] Connection failed:', err);
      setConnectionState('disconnected');
      setError('Failed to connect to Sami. Retrying…');
      scheduleReconnect();
    }

    function scheduleReconnect() {
      if (!autoConnectRef.current || !tokenRef.current) return;
      const delay = RECONNECT_DELAYS_MS[Math.min(reconnectAttemptsRef.current, RECONNECT_DELAYS_MS.length - 1)];
      reconnectAttemptsRef.current += 1;
      clearReconnectTimer();
      reconnectTimerRef.current = setTimeout(() => {
        reconnectTimerRef.current = null;
        void connectRef.current();
      }, delay);
    }
  }, [token, clearReconnectTimer, stopPolling, resetStreaming]);

  connectRef.current = connect;

  const disconnect = useCallback(() => {
    turnRunningRef.current = false;
    connectionAttemptRef.current += 1;
    clearReconnectTimer();
    stopPolling();
    if (unsubRef.current) {
      unsubRef.current();
      unsubRef.current = null;
    }
    if (connectionRef.current && mapHubState(connectionRef.current.state) !== 'disconnected') {
      connectionRef.current.stop().catch(() => {});
    }
    connectionRef.current = null;
    setConnectionState('disconnected');
  }, [clearReconnectTimer, stopPolling]);

  // ─── Auto-connect on token change ──────────────────────────────────────

  useEffect(() => {
    if (token && autoConnect) {
      reconnectAttemptsRef.current = 0;
      void connect();
    } else {
      disconnect();
    }
    return () => {
      disconnect();
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [connectionKey, autoConnect]);

  // A new account on the same tab never inherits the previous account's conversation.
  useEffect(() => {
    bootstrappedRef.current = false;
    pendingAttachmentsRef.current = null;
    bootstrapPromiseRef.current = null;
    setThreads([]);
    setActiveThread(null);
    activeThreadRef.current = null;
    setMessages([]);
    setRetryable(null);
    resetStreaming();
    return () => { pendingAttachmentsRef.current = null; };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [connectionKey]);

  // ─── Wake-up: tab becomes visible again / network returns ─────────────

  useEffect(() => {
    if (typeof document === 'undefined' || typeof window === 'undefined') return;

    let hiddenAt: number | null = null;

    const wake = () => {
      if (document.visibilityState === 'hidden') {
        if (hiddenAt === null) hiddenAt = Date.now();
        return;
      }
      const awayMs = hiddenAt === null ? 0 : Date.now() - hiddenAt;
      hiddenAt = null;
      if (!tokenRef.current || !autoConnectRef.current) return;

      const connection = connectionRef.current;
      const state = connection ? mapHubState(connection.state) : 'disconnected';
      if (state === 'disconnected' || (state === 'connected' && awayMs > 15_000)) {
        // The socket died while the tab was away (a background tab is throttled or frozen), or
        // it has been away long enough that it cannot be trusted: a long-poll can take minutes
        // to notice it is dead. Open a fresh one; the stored conversation is re-read on connect.
        reconnectAttemptsRef.current = 0;
        void connectRef.current();
        return;
      }
      if (state === 'connected') {
        const threadId = activeThreadRef.current?.id;
        if (threadId) void recoverThreadRef.current(threadId);
      }
    };

    document.addEventListener('visibilitychange', wake);
    window.addEventListener('online', wake);
    window.addEventListener('pageshow', wake);
    return () => {
      document.removeEventListener('visibilitychange', wake);
      window.removeEventListener('online', wake);
      window.removeEventListener('pageshow', wake);
    };
  }, []);

  // ─── Open the learner's conversation on connect ────────────────────────
  //
  // Returning to Sami reopens the conversation that already exists; it never starts blank.
  // The server is the authority on which that is: the learner's most recently updated
  // conversation, which is also what another device sees. Only a learner with no
  // conversation at all gets a new one (which the server opens with Sami's greeting).

  useEffect(() => {
    if (connectionState !== 'connected') return;

    let cancelled = false;
    let retryTimer: ReturnType<typeof setTimeout> | null = null;

    const bootstrap = async (attempt: number): Promise<void> => {
      const rows = await loadThreads();
      if (cancelled) return;

      const current = activeThreadRef.current;
      if (current) {
        // Reconnected: pick the conversation back up from the stored thread.
        await recoverThreadRef.current(current.id);
        return;
      }
      if (bootstrappedRef.current) return;

      if (rows === null) {
        // The list could not be read. Try again shortly rather than opening a blank chat.
        if (attempt < 4) {
          retryTimer = setTimeout(() => void bootstrap(attempt + 1), 2000 * (attempt + 1));
        }
        return;
      }

      bootstrappedRef.current = true;
      if (rows.length > 0) {
        await openThread(rows[0].id, rows);
      } else {
        await createNewThreadInternal();
      }
    };
    bootstrapPromiseRef.current = bootstrap(0);

    return () => {
      cancelled = true;
      if (retryTimer) clearTimeout(retryTimer);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [connectionState]);

  // Load Claude + UBAG catalogs once the socket is up (fail-soft).
  useEffect(() => {
    if (connectionState !== 'connected' || !token) return;
    let cancelled = false;
    setModelsLoading(true);
    apiListAssistantModels()
      .then((catalog) => {
        if (cancelled) return;
        const groups = Array.isArray(catalog?.groups)
          ? catalog.groups.filter((g) => Array.isArray(g?.models) && g.models.length > 0)
          : [];
        setModelGroups(groups.map((g) => ({
          provider: typeof g.provider === 'string' ? g.provider : '',
          label: typeof g.label === 'string' && g.label.length > 0 ? g.label : g.provider,
          models: g.models.filter((m): m is string => typeof m === 'string' && m.length > 0),
          efforts: g.efforts,
          labels: g.labels,
        })));
        const flat = groups.length > 0
          ? groups.flatMap((g) => g.models)
          : Array.isArray(catalog?.models) ? catalog.models : [];
        setAvailableModels(flat.filter((m): m is string => typeof m === 'string' && m.length > 0));
      })
      .catch(() => {})
      .finally(() => {
        if (!cancelled) setModelsLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [connectionState, token]);

  // ─── Actions ────────────────────────────────────────────────────────────

  /**
   * Reads the thread list and returns it (also stores it). Returns `null` when the list could
   * not be read — which must never be mistaken for "this learner has no conversations", or a
   * transient failure would open a blank new chat on top of a real history.
   */
  const loadThreads = useCallback(async (): Promise<AiAssistantThread[] | null> => {
    try {
      const rows = await apiListThreads();
      if (rows.length > 0) {
        setThreads(rows);
      } else {
        // The thread list is authoritative-empty only when the user owns
        // nothing; never wipe locally created threads on a transient fetch
        // (the hook test double returns [] for listThreads by default).
        setThreads((prev) => (prev.length > 0 ? prev : rows));
      }
      // Keep the pick pinned to the conversation even if this refresh
      // (e.g. the on-connect load, or a rename-triggered reload) arrives
      // while a just-saved override has not round-tripped yet: local state
      // for the ACTIVE thread wins over the list copy.
      setActiveThread((prev) => {
        if (!prev) return prev;
        const fresh = rows.find((t) => t.id === prev.id) ?? null;
        if (!fresh) return prev;
        const merged = prev.modelOverride !== undefined
          ? { ...fresh, modelOverride: prev.modelOverride }
          : fresh;
        if (merged.modelOverride !== undefined) setThreadModelState(merged.modelOverride ?? null);
        return merged;
      });
      return rows;
    } catch (err) {
      console.error('[AI Assistant] Failed to load threads:', err);
      return null;
    }
  }, []);

  const refreshThreads = useCallback(async () => {
    await loadThreads();
  }, [loadThreads]);

  /** Make a stored conversation the active one: its row, its transcript, its turn state. */
  const openThread = useCallback(async (threadId: string, knownRows?: AiAssistantThread[]) => {
    try {
      const [rows, history, state] = await Promise.all([
        knownRows ? Promise.resolve(knownRows) : apiListThreads(),
        apiGetMessages(threadId),
        apiGetThreadState(threadId).catch(() => null),
      ]);
      setThreads((prev) => {
        if (rows.length === 0) return prev;
        const seen = new Set(rows.map((t) => t.id));
        const activeExtra = prev.filter((t) => !seen.has(t.id));
        return [...rows, ...activeExtra];
      });
      setMessages(history);
      const fresh = rows.find((t) => t.id === threadId) ?? null;
      // The row is authoritative for the conversation's own pick, so a
      // re-selected thread restores its model instead of keeping the
      // previous thread's.
      if (fresh) setThreadModelState(fresh.modelOverride ?? null);
      if (fresh) {
        activeThreadRef.current = fresh;
        setActiveThread(fresh);
      }
      stopPolling();
      resetStreaming();
      setError(null);

      if (state?.turnRunning) {
        turnRunningRef.current = true;
        setRetryable(null);
        setStreamingStatus('thinking');
        pollUntilTurnFinishes(threadId);
      } else {
        turnRunningRef.current = false;
        applyAwaitingReply(state, history);
      }
    } catch (err) {
      console.error('[AI Assistant] Failed to load messages:', err);
      setError('Failed to load messages');
    }
  }, [applyAwaitingReply, pollUntilTurnFinishes, resetStreaming, stopPolling]);

  const selectThread = useCallback(async (threadId: string) => {
    if (turnRunningRef.current) {
      setError('Finish or cancel the running task before switching conversations.');
      return;
    }
    // Re-selected conversations re-read the authoritative row (rename
    // titles, model picks) alongside the transcript, so stale list copies
    // can never stick on the UI.
    await openThread(threadId);
  }, [openThread]);

  const createNewThreadInternal = useCallback(async (title?: string): Promise<AiAssistantThread | undefined> => {
    try {
      const thread = await apiCreateThread(assistantRole, title);
      setThreads((prev) => [thread, ...prev]);
      activeThreadRef.current = thread;
      setActiveThread(thread);
      // A fresh conversation starts on the feature-route default; the
      // previous thread's pick must not leak onto it.
      setThreadModelState(thread.modelOverride ?? null);
      stopPolling();
      turnRunningRef.current = false;
      pendingUserMessageIdRef.current = null;
      resetStreaming();
      setRetryable(null);
      setError(null);
      // The server writes Sami's greeting with the thread, so read it back rather than
      // showing an empty conversation (and never fabricate the greeting locally).
      try {
        setMessages(await apiGetMessages(thread.id));
      } catch {
        setMessages([]);
      }
      return thread;
    } catch (err) {
      console.error('[AI Assistant] Failed to create thread:', err);
      setError('Failed to create thread');
      return undefined;
    }
  }, [assistantRole, resetStreaming, stopPolling]);

  const createNewThread = useCallback(async (title?: string): Promise<AiAssistantThread | undefined> => {
    if (turnRunningRef.current) {
      setError('Finish or cancel the running task before creating a conversation.');
      return;
    }
    return createNewThreadInternal(title);
  }, [createNewThreadInternal]);

  const renameThreadAction = useCallback(async (threadId: string, title: string) => {
    const trimmed = title.trim();
    if (!trimmed) {
      setError('Conversation name cannot be empty');
      return;
    }
    try {
      await apiRenameThread(threadId, trimmed);
      setThreads((prev) => prev.map((t) => (t.id === threadId ? { ...t, title: trimmed } : t)));
      setActiveThread((prev) => (prev?.id === threadId ? { ...prev, title: trimmed } : prev));
    } catch (err) {
      console.error('[AI Assistant] Failed to rename thread:', err);
      setError('Failed to rename conversation');
    }
  }, []);

  const setThreadModelAction = useCallback(async (model: string | null) => {
    const threadId = activeThreadRef.current?.id;
    // No conversation yet: remember the pick so the auto-created thread's
    // first turn already uses it.
    if (!threadId) {
      setThreadModelState(model);
      return;
    }
    const previous = activeThreadRef.current?.modelOverride ?? null;
    setThreadModelState(model);
    setActiveThread((prev) => (prev?.id === threadId ? { ...prev, modelOverride: model } : prev));
    setThreads((prev) => prev.map((t) => (t.id === threadId ? { ...t, modelOverride: model } : t)));
    try {
      await apiSetThreadModel(threadId, model);
    } catch (err) {
      console.error('[AI Assistant] Failed to set thread model:', err);
      setThreadModelState(previous);
      setActiveThread((prev) => (prev?.id === threadId ? { ...prev, modelOverride: previous } : prev));
      setThreads((prev) => prev.map((t) => (t.id === threadId ? { ...t, modelOverride: previous } : t)));
      setError('Failed to change model');
    }
  }, []);

  /** The active conversation's id, creating the conversation first when there is none. */
  const ensureThread = useCallback(async (): Promise<string | undefined> => {
    const existing = activeThreadRef.current?.id;
    if (existing) return existing;

    // The learner's existing conversation may still be opening. Sending now would start a second
    // one and then lose it when the first finishes opening, so wait for that step.
    if (bootstrapPromiseRef.current) {
      try {
        await bootstrapPromiseRef.current;
      } catch {
        // Fall through: if it could not open one, a new conversation is the right outcome.
      }
      const opened = activeThreadRef.current?.id;
      if (opened) return opened;
    }

    const thread = await apiCreateThread(assistantRole);
    setThreads((prev) => [thread, ...prev]);
    setActiveThread(thread);
    activeThreadRef.current = thread;
    bootstrappedRef.current = true;
    const pendingModel = threadModelRef.current;
    if (pendingModel) {
      try {
        await apiSetThreadModel(thread.id, pendingModel);
        setThreads((prev) => prev.map((t) => (t.id === thread.id ? { ...t, modelOverride: pendingModel } : t)));
        setActiveThread((prev) => (prev?.id === thread.id ? { ...prev, modelOverride: pendingModel } : prev));
      } catch {
        // Model pick is best-effort; the turn still sends on default.
      }
    }
    return thread.id;
  }, [assistantRole]);

  /**
   * Hand one message to the hub under a stable id. Used for a first send and for a retry, so
   * "send again" can never create a second copy: the server stores the message under this id
   * and recognises it the second time.
   */
  const dispatchTurn = useCallback(async (
    threadId: string,
    messageId: string,
    content: string,
    context: CompanionSurfaceContext | undefined,
    wire: AssistantTurnAttachments | undefined,
  ) => {
    const connection = connectionRef.current;
    if (!connection || mapHubState(connection.state) !== 'connected') {
      turnRunningRef.current = false;
      pendingUserMessageIdRef.current = null;
      setMessages((prev) => prev.map((m) => (m.id === messageId ? { ...m, delivery: 'failed' } : m)));
      resetStreaming();
      setError('Not connected to Sami yet. Your message is kept — tap Retry once the connection returns.');
      return;
    }

    turnRunningRef.current = true;
    pendingUserMessageIdRef.current = messageId;
    setStreamingStatus('thinking');
    setStreamingText('');
    setActiveToolCalls([]);
    setError(null);

    try {
      await invokeStartTurn(connection, threadId, content, context, wire, messageId);
    } catch (firstError) {
      let err: unknown = firstError;
      // The connection can be reset between two sends (a deploy, a proxy dropping an idle socket:
      // "No Connection with that ID"). The hub never saw the turn and the server recognises the stable
      // message id, so waiting for the reconnect and sending ONCE more cannot duplicate the message.
      if (CONNECTION_LOST.test(String((err as { message?: unknown } | null)?.message ?? err))) {
        for (const waitMs of [600, 1800, 3500]) {
          await new Promise((resolve) => setTimeout(resolve, waitMs));
          if (!turnRunningRef.current) return;
          const fresh = connectionRef.current;
          if (!fresh || mapHubState(fresh.state) !== 'connected') continue;
          try {
            await invokeStartTurn(fresh, threadId, content, context, wire, messageId);
            return;
          } catch (retryError) {
            err = retryError;
            if (!CONNECTION_LOST.test(String((retryError as { message?: unknown } | null)?.message ?? retryError))) break;
          }
        }
      }
      // Last resort, for ANY failure that left the turn unaccepted: the connection object may be a
      // zombie (a long-poll whose server-side state is gone after a deploy swap, an expired token),
      // and the browser cannot tell which. Open a brand-new connection (fresh negotiate, fresh token)
      // and send once more under the same message id, which the server de-duplicates.
      if (turnRunningRef.current) {
        try {
          await connectRef.current();
          for (let i = 0; i < 16; i += 1) {
            const fresh = connectionRef.current;
            if (fresh && mapHubState(fresh.state) === 'connected') break;
            await new Promise((resolve) => setTimeout(resolve, 500));
          }
          const fresh = connectionRef.current;
          if (turnRunningRef.current && fresh && mapHubState(fresh.state) === 'connected') {
            await invokeStartTurn(fresh, threadId, content, context, wire, messageId);
            return;
          }
        } catch (finalError) {
          err = finalError;
        }
      }
      console.error('[AI Assistant] Failed to start turn:', err);
      // The hub never accepted it. Keep the learner's words on screen, flagged, with a way to
      // send them again — silently dropping them is the failure this hook exists to prevent.
      if (turnRunningRef.current) {
        turnRunningRef.current = false;
        pendingUserMessageIdRef.current = null;
        setMessages((prev) => prev.map((m) => (m.id === messageId ? { ...m, delivery: 'failed' } : m)));
        resetStreaming();
        setError(`That message did not send (${describeSendFailure(err)}). Your text is kept — tap Retry to send it again.`);
      }
    }
  }, [resetStreaming]);

  const sendMessage = useCallback(
    async (content: string, context?: CompanionSurfaceContext, attachments?: AssistantAttachmentInput) => {
      const connection = connectionRef.current;
      if (!connection || mapHubState(connection.state) !== 'connected') {
        setError('Not connected to Sami yet. Please wait a moment and try again.');
        return;
      }
      if (turnRunningRef.current) {
        setError('A task is already running. Wait for it to finish or cancel it.');
        return;
      }
      turnRunningRef.current = true;
      setRetryable(null);

      // Ensure we have an active thread (a pending model pick created before
      // the first thread is applied to it right away).
      let threadId: string | undefined;
      try {
        threadId = await ensureThread();
      } catch (err) {
        console.error('[AI Assistant] Failed to create thread:', err);
        setError('Failed to create thread');
        turnRunningRef.current = false;
        return;
      }
      if (!threadId) {
        turnRunningRef.current = false;
        return;
      }

      // Encode attachments for the hub wire format (server re-validates).
      let wire: AssistantTurnAttachments | undefined;
      let attachmentNotice: string | null = null;
      try {
        const encoded = encodeAttachments(attachments);
        wire = encoded.wire;
        attachmentNotice = encoded.notice;
      } catch (err) {
        setError(err instanceof Error ? err.message : 'Could not read attachment');
        turnRunningRef.current = false;
        return;
      }

      // The message id is minted here and is the id the server stores it under, so the
      // bubble the learner sees IS the stored row (no temp-id swap) and a re-send is
      // recognised instead of duplicated.
      const messageId = newMessageId();
      const hadAttachments = wire !== undefined;
      const threadForMessage = threadId;
      pendingAttachmentsRef.current = wire
        ? { threadId: threadForMessage, messageId, wire, context }
        : null;

      // Add user message to local state. A voice-only send has empty `content`
      // until VoiceTranscript arrives; if it already did, fold it in here.
      setMessages((prev) => {
        const heard = pendingVoiceTranscriptRef.current;
        if (heard) pendingVoiceTranscriptRef.current = null;
        const userContent = content.trim()
          ? (heard && !content.includes(heard) ? `${content}\n${heard}` : content)
          : (heard ?? '');
        return [...prev, {
          id: messageId,
          threadId: threadForMessage,
          role: 'user',
          content: userContent,
          createdAt: new Date().toISOString(),
          delivery: 'sending',
          // The matching attachment payload stays in memory for an explicit retry.
          ...(hadAttachments ? { metadata: { hadAttachments: true } } : {}),
        }];
      });

      const dispatched = dispatchTurn(threadForMessage, messageId, content, context, wire);
      // dispatchTurn clears `error` as it starts, so say what was left out after that. The updater keeps a
      // send failure that dispatchTurn already raised instead of hiding it behind this notice.
      if (attachmentNotice) {
        const notice = attachmentNotice;
        setError((current) => current ?? notice);
      }
      await dispatched;
    },
    [ensureThread, dispatchTurn],
  );

  const retryLastMessage = useCallback(async (context?: CompanionSurfaceContext) => {
    if (turnRunningRef.current) return;

    // Prefer a message that is only local (failed to send), else the server's unanswered one.
    const failed = [...messagesRef.current].reverse().find(
      (m) => m.role === 'user' && m.delivery === 'failed'
        && (m.content.trim().length > 0 || pendingAttachmentsRef.current?.messageId === m.id),
    );
    const target = failed
      ? { messageId: failed.id, content: failed.content }
      : retryable;
    const threadId = activeThreadRef.current?.id;
    if (!target || !threadId) return;
    const retained = pendingAttachmentsRef.current;
    const attachmentSend = retained?.threadId === threadId && retained.messageId === target.messageId
      ? retained : null;
    if (failed?.metadata?.hadAttachments && !attachmentSend) {
      // After a reload the image is no longer in memory. Never silently omit it.
      setError('This attachment is no longer available in this tab. Please attach it again before sending.');
      return;
    }

    turnRunningRef.current = true;
    setRetryable(null);
    setMessages((prev) => {
      if (prev.some((m) => m.id === target.messageId)) {
        return prev.map((m) => (m.id === target.messageId ? { ...m, delivery: 'sending' } : m));
      }
      return prev;
    });
    await dispatchTurn(threadId, target.messageId, target.content,
      attachmentSend?.context ?? context, attachmentSend?.wire);
  }, [dispatchTurn, retryable]);

  const uploadDocument = useCallback(async (file: File): Promise<AssistantDocumentUploadResult> => {
    let threadId: string | undefined;
    try {
      threadId = await ensureThread();
    } catch {
      return { ok: false, code: 'thread_unavailable', message: 'Could not open a conversation to attach this file to. Please try again.' };
    }
    if (!threadId) {
      return { ok: false, code: 'thread_unavailable', message: 'Could not open a conversation to attach this file to. Please try again.' };
    }

    try {
      const document = await apiUploadThreadDocument(threadId, file);
      // Re-read so the stored document row appears exactly as it will after a reload.
      void apiGetMessages(threadId).then((history) => {
        if (activeThreadRef.current?.id === threadId) {
          const storedIds = new Set(history.map((m) => m.id));
          const localOnly = messagesRef.current.filter((m) => m.delivery !== undefined && !storedIds.has(m.id));
          setMessages(localOnly.length > 0 ? [...history, ...localOnly] : history);
        }
      }).catch(() => {});
      return { ok: true, document };
    } catch (err) {
      if (isApiError(err)) {
        return { ok: false, code: err.code || 'upload_failed', message: err.userMessage || err.message };
      }
      return { ok: false, code: 'upload_failed', message: 'The file could not be uploaded. Check your connection and try again.' };
    }
  }, [ensureThread]);

  const removeDocument = useCallback(async (documentId: string) => {
    const threadId = activeThreadRef.current?.id;
    if (!threadId) return;
    try {
      await apiRemoveThreadDocument(threadId, documentId);
      setMessages((prev) => prev.filter((m) => m.id !== documentId));
    } catch (err) {
      console.error('[AI Assistant] Failed to remove document:', err);
      setError('Could not remove that document. Please try again.');
    }
  }, []);

  const cancelTurn = useCallback(async () => {
    const connection = connectionRef.current;
    const thread = activeThreadRef.current;
    if (!connection || !thread) return;

    try {
      await invokeCancelTurn(connection, thread.id);
    } catch (err) {
      console.error('[AI Assistant] Failed to cancel turn:', err);
      setError('Could not confirm cancellation. Reconnect and inspect the conversation before continuing.');
      return;
    }
    stopPolling();
    turnRunningRef.current = false;
    pendingUserMessageIdRef.current = null;
    resetStreaming();
  }, [resetStreaming, stopPolling]);

  const archiveThreadAction = useCallback(
    async (threadId: string) => {
      try {
        await apiArchiveThread(threadId);
        if (pendingAttachmentsRef.current?.threadId === threadId) pendingAttachmentsRef.current = null;
        setThreads((prev) => prev.filter((t) => t.id !== threadId));
        if (activeThreadRef.current?.id === threadId) {
          stopPolling();
          turnRunningRef.current = false;
          pendingUserMessageIdRef.current = null;
          activeThreadRef.current = null;
          setActiveThread(null);
          setMessages([]);
          setRetryable(null);
          // Deleting the open conversation drops the learner into their next most recent
          // one (or a fresh one) rather than a blank panel that is not a conversation.
          const rows = await loadThreads();
          bootstrappedRef.current = true;
          if (rows && rows.length > 0) await openThread(rows[0].id, rows);
          else await createNewThreadInternal();
        }
      } catch (err) {
        console.error('[AI Assistant] Failed to archive thread:', err);
        setError('Failed to archive thread');
      }
    },
    [createNewThreadInternal, loadThreads, openThread, stopPolling],
  );

  const clearError = useCallback(() => setError(null), []);

  const isStreaming = streamingStatus === 'streaming' || streamingStatus === 'thinking' || streamingStatus === 'tool-calling';

  const documents = useMemo(
    () => messages
      .filter((m) => m.role === 'document')
      .map(documentFromRow)
      .filter((d): d is AssistantDocument => d !== null),
    [messages],
  );

  return {
    connectionState,
    isConnected: connectionState === 'connected',
    streamingStatus,
    streamingText,
    activeToolCalls,
    citations,
    isStreaming,
    streamingContent: streamingText,
    messages,
    threads,
    activeThread,
    thread: activeThread,
    documents,
    retryable,
    isRecovering,
    sendMessage,
    retryLastMessage,
    uploadDocument,
    removeDocument,
    cancelTurn,
    cancelStream: () => void cancelTurn(),
    selectThread,
    createNewThread,
    archiveThread: archiveThreadAction,
    renameThread: renameThreadAction,
    refreshThreads,
    threadModel,
    availableModels,
    modelGroups,
    modelsLoading,
    setThreadModel: setThreadModelAction,
    connect,
    disconnect,
    error,
    clearError,
  };
}

/** A 32-hex id: the one shape the server accepts as a message id. */
function newMessageId(): string {
  const c = typeof globalThis !== 'undefined' ? globalThis.crypto : undefined;
  if (c && typeof c.randomUUID === 'function') return c.randomUUID().replace(/-/g, '');
  const bytes = new Uint8Array(16);
  if (c && typeof c.getRandomValues === 'function') {
    c.getRandomValues(bytes);
  } else {
    for (let i = 0; i < bytes.length; i += 1) bytes[i] = Math.floor(Math.random() * 256);
  }
  return Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
}

/** Base64 without the data-URL prefix (btoa-safe chunked encode). */
function base64FromBytes(bytes: Uint8Array): string {
  let binary = '';
  const chunk = 0x8000;
  for (let i = 0; i < bytes.length; i += chunk) {
    binary += String.fromCharCode(...bytes.subarray(i, i + chunk));
  }
  return btoa(binary);
}

function toUint8(bytes: Uint8Array | ArrayBuffer): Uint8Array {
  return bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes);
}

/** Per-turn image limits. They mirror the server; the hub re-validates and stays authoritative. */
const MAX_TURN_IMAGES = 3;
const MAX_TURN_IMAGE_BYTES = 5 * 1024 * 1024;

/**
 * Encode hook-level attachments to the hub wire format. Client-side caps
 * mirror the server (3 images, 5 MB each, images-only); the hub re-validates
 * and stays authoritative. An image left out for count or size is reported in
 * `notice` (never dropped silently) so the caller can tell the learner.
 */
function encodeAttachments(
  input?: AssistantAttachmentInput,
): { wire: AssistantTurnAttachments | undefined; notice: string | null } {
  if (!input) return { wire: undefined, notice: null };

  const offered = (input.images ?? []).filter((img) => img.bytes.byteLength > 0);
  const withinSize = offered.filter((img) => img.bytes.byteLength <= MAX_TURN_IMAGE_BYTES);
  const tooLarge = offered.length - withinSize.length;
  const overCount = Math.max(0, withinSize.length - MAX_TURN_IMAGES);
  const notes: string[] = [];
  if (overCount > 0) {
    notes.push(`Only ${MAX_TURN_IMAGES} images can be sent at once; the rest were left out.`);
  }
  if (tooLarge > 0) {
    const limit = `${MAX_TURN_IMAGE_BYTES / (1024 * 1024)} MB`;
    notes.push(tooLarge === 1
      ? `An image over ${limit} was left out.`
      : `${tooLarge} images over ${limit} were left out.`);
  }
  const notice = notes.length > 0 ? notes.join(' ') : null;

  const images = withinSize
    .slice(0, MAX_TURN_IMAGES)
    .map((img) => {
      const mime = img.mimeType.toLowerCase();
      if (!['image/jpeg', 'image/png', 'image/gif', 'image/webp'].includes(mime)) {
        throw new Error('Only JPG, PNG, GIF and WEBP images are supported.');
      }
      return `data:${mime};base64,${base64FromBytes(toUint8(img.bytes))}`;
    });
  const document = input.document && input.document.text.trim()
    ? packDocumentAttachment(input.document.fileName, input.document.mimeType, input.document.text.slice(0, 60000))
    : null;

  // Speech is bulky, so the audio cap is far larger than the image one: 20 MB is
  // roughly twenty minutes compressed, past which the learner is recording a
  // lecture rather than asking a question. The hub re-checks it either way.
  let audio: string | null = null;
  if (input.audio && input.audio.bytes.byteLength > 0) {
    if (input.audio.bytes.byteLength > 20 * 1024 * 1024) {
      throw new Error('That recording is too long. Keep voice notes under 20 MB.');
    }
    audio = `data:${input.audio.mimeType.toLowerCase()};base64,${base64FromBytes(toUint8(input.audio.bytes))}`;
  }

  if (images.length === 0 && !document && !audio) return { wire: undefined, notice };
  return {
    wire: { imageDataUrls: images.length > 0 ? images : null, document, audioDataUrl: audio },
    notice,
  };
}
