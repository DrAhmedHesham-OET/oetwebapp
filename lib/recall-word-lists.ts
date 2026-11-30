/**
 * Labels and filter values for the Recall subcategories: the functional categories plus the two extra word lists a
 * word also appears in (`RecallWordTags` on the server). One filter value covers both: a category is its own name,
 * a word list is `list:<code>`.
 */
const WORD_LIST_LABELS: Record<string, string> = {
  'compound-words': 'Compound Words',
  'hyphenated-words': 'Hyphenated Words',
};

const LIST_PREFIX = 'list:';

export function wordListLabel(code: string): string {
  return WORD_LIST_LABELS[code] ?? code;
}

export function wordListFilter(code: string): string {
  return `${LIST_PREFIX}${code}`;
}

/** Splits the selected filter value into the two API parameters (`all` or empty selects neither). */
export function subcategoryParams(value: string): { category?: string; wordList?: string } {
  if (!value || value === 'all') return {};
  return value.startsWith(LIST_PREFIX)
    ? { wordList: value.slice(LIST_PREFIX.length) }
    : { category: value };
}

export function categoryLabel(category: string): string {
  return category.replace(/[_-]/g, ' ').replace(/\b\w/g, (char) => char.toUpperCase());
}

/** `Symptom (58)`, or just `Symptom` while counts are unknown or hidden by the admin. */
export function withCount(label: string, count: number | undefined): string {
  return count === undefined ? label : `${label} (${count})`;
}
