/**
 * AI Assistant types — shared between frontend hooks, API layer, and components.
 */

import type { UserRole } from '@/lib/types/auth';

// ─── Assistant Role ─────────────────────────────────────────────────────────

export type AssistantRole = 'admin' | 'expert' | 'learner';

// ─── Message Types ──────────────────────────────────────────────────────────

/**
 * `greeting` is Sami's one scripted opening line of a brand-new conversation;
 * `document` is an uploaded file attached to the conversation (its descriptor
 * rides in `toolCallsJson`, never its text). Both are written by the server.
 */
export type MessageRole = 'user' | 'assistant' | 'system' | 'tool' | 'greeting' | 'document';

/** What the learner sees about a document attached to the conversation. */
export interface AssistantDocument {
  id: string;
  fileName: string;
  pageCount: number;
  charCount: number;
  truncated: boolean;
  ocr: boolean;
  /** Pages whose text came from OCR. Absent on a server that predates per-page provenance. */
  ocrPages?: number;
  /** Pages with no readable text at all (nothing can be cited from them). Absent on an older server. */
  unreadPages?: number;
}

/** Server-side recovery state for one conversation (survives a dropped socket). */
export interface AssistantThreadState {
  /** A turn is still running on the server for this conversation. */
  turnRunning: boolean;
  /** The learner's last message has no answer yet. */
  awaitingReply: boolean;
  lastUserMessageId: string | null;
  documentCount: number;
}

export interface AiAssistantMessage {
  id: string;
  threadId: string;
  role: MessageRole;
  content: string;
  createdAt: string;
  /**
   * Client-only delivery state of the learner's own optimistic message. Absent once the
   * server has stored it. `failed` keeps the text on screen with a Retry instead of
   * letting it silently disappear.
   */
  delivery?: 'sending' | 'failed';
  /** Raw descriptor/tool-call JSON as stored; a `document` row's descriptor lives here. */
  toolCallsJson?: string | null;
  toolCalls?: ToolCallInfo[];
  /**
   * AI Learning Companion: the approved sources this answer was grounded in.
   * Absent on every message with no retrieval behind it.
   */
  citations?: MessageCitation[];
  metadata?: Record<string, unknown>;
}

/** One cited source. Names where an answer came from; carries no source text. */
export interface MessageCitation {
  ordinal: number;
  sourceKey: string;
  sourceTitle: string;
  authority: string;
  heading: string | null;
  pageNumber: number | null;
  timestampSeconds: number | null;
}

/** Backwards-compatible alias */
export type AiMessage = AiAssistantMessage;

export interface ToolCallInfo {
  id: string;
  toolName: string;
  arguments: string;
  result?: string;
  isError?: boolean;
}

export interface AiAssistantThread {
  id: string;
  title: string | null;
  role: AssistantRole;
  createdAt: string;
  // The learner thread endpoints project AiAssistantThreadDto, which carries
  // id/title/role/createdAt only. These three are optional so the client type
  // describes what the server actually sends rather than what it might.
  updatedAt?: string;
  archived?: boolean;
  messageCount?: number;
  /** Per-conversation UBAG model override (null = feature-route default). */
  modelOverride?: string | null;
}

/** Backwards-compatible alias */
export type AiThread = AiAssistantThread;

// ─── Stream Events (SignalR hub events) ─────────────────────────────────────

export interface TextDeltaEvent {
  type: 'TextDelta';
  text: string;
}

export interface ToolCallStartEvent {
  type: 'ToolCallStart';
  toolCallId: string;
  toolName: string;
  args: string;
}

export interface ToolCallResultEvent {
  type: 'ToolCallResult';
  toolCallId: string;
  result: string;
  isError: boolean;
}

export interface TurnCompleteEvent {
  type: 'TurnComplete';
  messageId: string;
  fullText: string;
}

export interface TurnErrorEvent {
  type: 'TurnError';
  code: string;
  message: string;
}

export type StreamEvent =
  | TextDeltaEvent
  | ToolCallStartEvent
  | ToolCallResultEvent
  | TurnCompleteEvent
  | TurnErrorEvent;

// ─── Legacy stream event types (kept for backward compat with tests) ────────

export type StreamEventType =
  | 'message_start'
  | 'content_delta'
  | 'content_done'
  | 'tool_call_start'
  | 'tool_call_done'
  | 'error'
  | 'done';

export interface MessageStartEvent {
  type: 'message_start';
  messageId: string;
  threadId: string;
}

export interface ContentDeltaEvent {
  type: 'content_delta';
  messageId: string;
  delta: string;
}

export interface ContentDoneEvent {
  type: 'content_done';
  messageId: string;
  content: string;
}

export interface LegacyToolCallStartEvent {
  type: 'tool_call_start';
  messageId: string;
  toolCallId: string;
  toolName: string;
  arguments: string;
}

export interface ToolCallDoneEvent {
  type: 'tool_call_done';
  messageId: string;
  toolCallId: string;
  result: string;
}

export interface StreamErrorEvent {
  type: 'error';
  code: string;
  message: string;
}

export interface StreamDoneEvent {
  type: 'done';
  messageId: string;
}

// ─── Streaming State ────────────────────────────────────────────────────────

export type StreamingStatus = 'idle' | 'thinking' | 'streaming' | 'tool-calling';

// ─── Type Guards ────────────────────────────────────────────────────────────

export function isTextDelta(event: StreamEvent): event is TextDeltaEvent {
  return event.type === 'TextDelta';
}

export function isToolCallStartEvent(event: StreamEvent): event is ToolCallStartEvent {
  return event.type === 'ToolCallStart';
}

export function isToolCallResultEvent(event: StreamEvent): event is ToolCallResultEvent {
  return event.type === 'ToolCallResult';
}

export function isTurnComplete(event: StreamEvent): event is TurnCompleteEvent {
  return event.type === 'TurnComplete';
}

export function isTurnError(event: StreamEvent): event is TurnErrorEvent {
  return event.type === 'TurnError';
}

export function isContentDelta(event: { type: string }): boolean {
  return event.type === 'content_delta';
}

export function isToolCallStart(event: { type: string }): boolean {
  return event.type === 'tool_call_start' || event.type === 'ToolCallStart';
}

export function isStreamError(event: { type: string }): boolean {
  return event.type === 'error' || event.type === 'TurnError';
}

export function isStreamDone(event: { type: string }): boolean {
  return event.type === 'done' || event.type === 'TurnComplete';
}

export function isUserMessage(message: AiAssistantMessage): boolean {
  return message.role === 'user';
}

export function isAssistantMessage(message: AiAssistantMessage): boolean {
  return message.role === 'assistant';
}

export function isToolMessage(message: AiAssistantMessage): boolean {
  return message.role === 'tool';
}

// ─── Permissions ────────────────────────────────────────────────────────────

export type AiAssistantPermission =
  | 'ai_assistant:chat'
  | 'ai_assistant:threads'
  | 'ai_assistant:tool_access'
  | 'ai_assistant:admin_config';

export interface AiAssistantAccess {
  canChat: boolean;
  canListThreads: boolean;
  canUseTools: boolean;
  canConfigureAssistant: boolean;
}

// ─── Role mapping helper type ───────────────────────────────────────────────

export type { UserRole };
