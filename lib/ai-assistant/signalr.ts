/**
 * AI Assistant SignalR hub connection manager.
 * Connects to /v1/ai-assistant/hub with auto-reconnect and exponential backoff.
 */

import type { CompanionSurfaceContext } from './surface-context';
import type { HubConnection, HubConnectionState } from '@microsoft/signalr';
import { env } from '@/lib/env';
import { ensureFreshAccessToken } from '@/lib/auth-client';

// ─── Connection State ───────────────────────────────────────────────────────

export type AssistantConnectionState =
  | 'disconnected'
  | 'connecting'
  | 'connected'
  | 'reconnecting'
  | 'disconnecting';

export function mapHubState(state: HubConnectionState): AssistantConnectionState {
  switch (String(state)) {
    case 'Connected':
      return 'connected';
    case 'Connecting':
      return 'connecting';
    case 'Reconnecting':
      return 'reconnecting';
    case 'Disconnecting':
      return 'disconnecting';
    case 'Disconnected':
    default:
      return 'disconnected';
  }
}

// ─── Exponential Backoff Policy ─────────────────────────────────────────────

const RETRY_DELAYS_MS = [0, 1000, 2000, 5000, 10000, 15000, 30000];

function getRetryDelay(previousRetryCount: number): number | null {
  if (previousRetryCount >= RETRY_DELAYS_MS.length) {
    // After exhausting the table, cap at 30s
    return 30_000;
  }
  return RETRY_DELAYS_MS[previousRetryCount];
}

// ─── Hub URL Resolution ─────────────────────────────────────────────────────

function resolveHubUrl(): string {
  // In browser, use same-origin proxy path
  if (typeof window !== 'undefined') {
    return '/api/backend/v1/ai-assistant/hub';
  }
  // Server-side (shouldn't be needed for SignalR, but defensive)
  const base = env.apiBaseUrl ?? 'http://127.0.0.1:5198';
  return `${base}/v1/ai-assistant/hub`;
}

// ─── Connection Factory ─────────────────────────────────────────────────────

export interface AssistantConnectionOptions {
  onReconnecting?: (error?: Error) => void;
  onReconnected?: (connectionId?: string) => void;
  onClose?: (error?: Error) => void;
}

/**
 * Creates a SignalR HubConnection to the AI Assistant hub.
 * The connection is NOT started — call `.start()` after attaching event handlers.
 */
export async function createAssistantConnection(
  token: string | (() => string | null),
  options?: AssistantConnectionOptions,
): Promise<HubConnection> {
  const {
    HubConnectionBuilder,
    HttpTransportType,
    LogLevel,
  } = await import('@microsoft/signalr');
  const hubUrl = resolveHubUrl();

  // `/api/backend` is a Next route handler that proxies HTTP but cannot perform a
  // SignalR WebSocket upgrade — pinning long polling here (mirroring the
  // notification hub) skips one guaranteed-to-fail WebSocket handshake attempt on
  // every connect and reconnect.
  const transport = hubUrl.startsWith('/') ? HttpTransportType.LongPolling : undefined;

  const connection = new HubConnectionBuilder()
    .withUrl(hubUrl, {
      // Refresh on every (re)connect and long-poll: the token captured at
      // mount expires, and a fixed one made every reconnect fail with 401.
      accessTokenFactory: async () => (await ensureFreshAccessToken().catch(() => null))
        ?? (typeof token === 'function' ? token() : token) ?? '',
      ...(transport !== undefined ? { transport } : {}),
    })
    .withAutomaticReconnect({
      nextRetryDelayInMilliseconds(retryContext) {
        return getRetryDelay(retryContext.previousRetryCount);
      },
    })
    .configureLogging(
      process.env.NODE_ENV === 'development' ? LogLevel.Information : LogLevel.Warning,
    )
    .build();

  // A long-running admin turn against a large codebase can go quiet for a
  // while (a slow tool call, a long single LLM generation) with nothing to
  // send but the server's own keepalive ping. The client library's default
  // serverTimeoutInMilliseconds is tuned for a chatty connection, not this --
  // set it generously so a stretch of legitimate silence is never mistaken
  // for a dead server and torn down mid-turn. Comfortably above the server's
  // own KeepAliveInterval (see AddSignalR in Program.cs) so a couple of
  // missed/delayed pings under a flaky network don't trip it either.
  connection.serverTimeoutInMilliseconds = 120_000;
  connection.keepAliveIntervalInMilliseconds = 15_000;

  // Wire up lifecycle callbacks
  if (options?.onReconnecting) {
    connection.onreconnecting(options.onReconnecting);
  }
  if (options?.onReconnected) {
    connection.onreconnected(options.onReconnected);
  }
  if (options?.onClose) {
    connection.onclose(options.onClose);
  }

  return connection;
}

// ─── Hub Method Invokers ────────────────────────────────────────────────────

export async function invokeCreateThread(
  connection: HubConnection,
  role: string,
): Promise<string> {
  return connection.invoke<string>('CreateThread', role);
}

export async function invokeStartTurn(
  connection: HubConnection,
  threadId: string,
  message: string,
  context?: CompanionSurfaceContext,
  attachments?: AssistantTurnAttachments,
  clientMessageId?: string,
): Promise<void> {
  // SignalR binds arguments by position and rejects a different argument count, so the
  // id-carrying shape is its own hub method (`StartTurnWithId`); the 6-argument `StartTurn`
  // stays on the hub only for tabs that were open before this release.
  // `clientMessageId` is the id this message is stored under: re-sending the same
  // message (a retry, a re-delivery after a reconnect) is recognised by the server
  // and never produces a second copy or a second answer.
  return connection.invoke(
    'StartTurnWithId',
    threadId,
    message,
    context ?? null,
    attachments?.imageDataUrls ?? null,
    attachments?.document ?? null,
    attachments?.audioDataUrl ?? null,
    clientMessageId ?? null,
  );
}

/** Inline attachments carried with one assistant turn. Images are data URLs
 * (UBAG forwards them as ubag_attachments vision parts); document is the
 * pipe-escaped `fileName|mimeType|text` payload folded into the prompt. */
export interface AssistantTurnAttachments {
  imageDataUrls?: string[] | null;
  document?: string | null;
  /** One voice note as `data:{mime};base64,{bytes}`. Transcribed server-side. */
  audioDataUrl?: string | null;
}

/** Pack extracted document text for the hub wire format (`\|`/`\\` escaped). */
export function packDocumentAttachment(fileName: string, mimeType: string, text: string): string {
  const escape = (value: string) => value.replace(/\\/g, '\\\\').replace(/\|/g, '\\|');
  return `${escape(fileName)}|${escape(mimeType)}|${escape(text)}`;
}

export async function invokeCancelTurn(
  connection: HubConnection,
  threadId: string,
): Promise<void> {
  return connection.invoke('CancelTurn', threadId);
}

// ─── Event Registration Helpers ─────────────────────────────────────────────

export interface AssistantHubCallbacks {
  onTextDelta?: (text: string) => void;
  onToolCallStart?: (toolCallId: string, toolName: string, args: string) => void;
  onToolCallResult?: (toolCallId: string, result: string, isError: boolean) => void;
  onTurnComplete?: (messageId: string, fullText: string) => void;
  onTurnError?: (code: string, message: string) => void;
  /** AI Learning Companion: approved sources for the turn being streamed. */
  onCitations?: (citations: AssistantCitation[]) => void;
  /** ASR result for this turn's voice note. Hub sends it before the answer. */
  onVoiceTranscript?: (text: string) => void;
  /** The turn was cancelled (from this device or another one on the account). */
  onTurnCancelled?: () => void;
}

/**
 * One cited source, as sent by `AiAssistantHub`. Carries no source text — a
 * citation names where an answer came from; it is not a second channel for
 * delivering paid content.
 */
export interface AssistantCitation {
  ordinal: number;
  sourceKey: string;
  sourceTitle: string;
  authority: string;
  heading: string | null;
  pageNumber: number | null;
  timestampSeconds: number | null;
}

export function registerHubCallbacks(
  connection: HubConnection,
  callbacks: AssistantHubCallbacks,
  activeThreadId?: () => string | undefined,
): () => void {
  const handlers: Array<[string, (...args: unknown[]) => void]> = [];

  function on(method: string, handler: (...args: unknown[]) => void) {
    const filtered = (...args: unknown[]) => {
      if (activeThreadId && args[0] !== activeThreadId()) return;
      handler(...args);
    };
    connection.on(method, filtered);
    handlers.push([method, filtered]);
  }

  // Event names and argument order below MUST match AiAssistantHub.StartTurn.
  // They previously did not: the client listened for `TextDelta`/`TurnComplete`
  // with no leading threadId while the hub sent `MessageDelta`/`MessageComplete`
  // with one, so no token ever reached the UI and the tool-call arguments were
  // shifted by one position.
  if (callbacks.onTextDelta) {
    const cb = callbacks.onTextDelta;
    on('MessageDelta', (_threadId: unknown, chunk: unknown) => cb(chunk as string));
  }

  if (callbacks.onToolCallStart) {
    const cb = callbacks.onToolCallStart;
    on('ToolCallStart', (_threadId: unknown, toolCallId: unknown, toolName: unknown, args: unknown) =>
      cb(toolCallId as string, toolName as string, args as string),
    );
  }

  if (callbacks.onToolCallResult) {
    const cb = callbacks.onToolCallResult;
    on('ToolCallResult', (_threadId: unknown, toolCallId: unknown, result: unknown, isError: unknown) =>
      cb(toolCallId as string, result as string, isError as boolean),
    );
  }

  if (callbacks.onTurnComplete) {
    const cb = callbacks.onTurnComplete;
    on('MessageComplete', (_threadId: unknown, messageId: unknown, fullText: unknown) =>
      cb(messageId as string, fullText as string),
    );
  }

  if (callbacks.onTurnError) {
    const cb = callbacks.onTurnError;
    on('TurnError', (_threadId: unknown, code: unknown, message: unknown) =>
      cb(code as string, message as string),
    );
  }

  if (callbacks.onCitations) {
    const cb = callbacks.onCitations;
    on('Citations', (_threadId: unknown, citations: unknown) =>
      cb(Array.isArray(citations) ? (citations as AssistantCitation[]) : []),
    );
  }

  if (callbacks.onVoiceTranscript) {
    const cb = callbacks.onVoiceTranscript;
    on('VoiceTranscript', (_threadId: unknown, text: unknown) =>
      cb(typeof text === 'string' ? text : ''),
    );
  }

  if (callbacks.onTurnCancelled) {
    const cb = callbacks.onTurnCancelled;
    on('TurnCancelled', () => cb());
  }

  // Return unsubscribe function
  return () => {
    for (const [method, handler] of handlers) {
      connection.off(method, handler);
    }
  };
}
