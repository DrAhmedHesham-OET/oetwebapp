/**
 * Documents attached to an assistant conversation.
 *
 * The server stores an uploaded PDF as a transcript row with role `document` and sends the
 * browser only a descriptor (file name, page count, ...) in `toolCallsJson` — never the text.
 */

import type { AiAssistantMessage, AssistantDocument } from './types';

/** A non-negative whole count from a descriptor field; 0 for anything else (older rows omit it). */
function count(value: unknown): number {
  return typeof value === 'number' && Number.isFinite(value) && value > 0 ? Math.floor(value) : 0;
}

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
      ocrPages: count(parsed.ocrPages),
      unreadPages: count(parsed.unreadPages),
    };
  } catch {
    return null;
  }
}

function pagesLabel(n: number): string {
  return `${n} ${n === 1 ? 'page' : 'pages'}`;
}

/**
 * The size shown on a document chip. "scanned" only when the whole file is one undivided OCR transcript;
 * a PDF with some OCR'd pages keeps its page count and says how many were OCR'd in {@link documentProvenance}.
 */
export function documentSizeLabel(doc: AssistantDocument): string {
  return doc.ocr && count(doc.ocrPages) === 0 ? 'scanned' : pagesLabel(doc.pageCount);
}

/**
 * What the chip says about how the text was obtained. `unread` is a warning: those pages contribute
 * nothing the assistant can answer from or cite. Both are null when there is nothing to say.
 */
export function documentProvenance(doc: AssistantDocument): { ocr: string | null; unread: string | null } {
  const ocr = count(doc.ocrPages);
  const unread = count(doc.unreadPages);
  return {
    ocr: ocr > 0 ? `${pagesLabel(ocr)} read with OCR` : null,
    unread: unread > 0 ? `${pagesLabel(unread)} could not be read` : null,
  };
}
