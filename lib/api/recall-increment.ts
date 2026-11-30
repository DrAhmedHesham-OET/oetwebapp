import { apiRequest } from './client';

/**
 * Admin "add new recall occurrences" import (owner request 1 Dec 2026): each row ADDS to a word's count in one
 * recall set, or creates the word as a draft. Preview and apply run the same plan server-side; a date range already
 * added to a set is refused.
 */
export interface RecallIncrementRow {
  word: string;
  count: number;
  /** `yyyy-MM-dd`, the date the word was last recalled. */
  lastDate: string;
  category?: string;
  definition?: string;
  compound?: boolean;
  /** Add the count to this existing word (the file's spelling is another form of it). */
  countOnTermId?: string;
  /** Create the word although it looks like another form of an existing one. */
  createNew?: boolean;
}

export interface RecallIncrementLine {
  line: number;
  word: string;
  count: number;
  lastDate: string;
  outcome: 'increase' | 'new' | 'decide' | 'invalid';
  termId: string | null;
  term: string | null;
  category: string | null;
  matchedBy: string;
  setBefore: number;
  setAfter: number;
  totalBefore: number;
  totalAfter: number;
  options: { termId: string; term: string; category: string }[];
  problem: string | null;
}

export interface RecallIncrementReport {
  applied: boolean;
  recallSet: string;
  from: string;
  to: string;
  rows: number;
  occurrences: number;
  existingWords: number;
  existingOccurrences: number;
  newWords: number;
  newOccurrences: number;
  undecided: number;
  setOccurrencesBefore: number;
  setOccurrencesAfter: number;
  setWordsBefore: number;
  setWordsAfter: number;
  problems: string[];
  warnings: string[];
  lines: RecallIncrementLine[];
}

export async function adminRunRecallIncrement(
  apply: boolean,
  recallSet: string,
  rows: RecallIncrementRow[],
): Promise<RecallIncrementReport> {
  // maxRetries 0: an apply must never be replayed.
  return apiRequest<RecallIncrementReport>(
    `/v1/admin/recalls/increment/${apply ? 'apply' : 'preview'}`,
    { method: 'POST', body: JSON.stringify({ recallSet, rows }) },
    { maxRetries: 0, timeoutMs: 120_000 },
  );
}
