/**
 * Documents attached to an assistant conversation.
 *
 * The server stores an uploaded PDF as a transcript row with role `document` and sends the
 * browser only a descriptor (file name, page count, ...) in `toolCallsJson` — never the text.
 */

import type { AiAssistantMessage, AssistantDocument } from './types';

/** Parse a `document` transcript row's descriptor. Null for any other row or a damaged one. */
export function documentFromRow(row: AiAssistantMessage): AssistantDocument | null {
  if (row.role !== 'document' || !row.toolCallsJson) return null;
  try {
    const parsed = JSON.parse(row.toolCallsJson) as Partial<AssistantDocument>;
    return {
      id: row.id,
      fileName: typeof parsed.fileName === 'string' ? parsed.fileName : 'document.pdf',
      pageCount: typeof parsed.pageCount === 'number' ? parsed.pageCount : 0,
      charCount: typeof parsed.charCount === 'number' ? parsed.charCount : 0,
      truncated: parsed.truncated === true,
      ocr: parsed.ocr === true,
    };
  } catch {
    return null;
  }
}
