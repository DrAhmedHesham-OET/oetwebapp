/**
 * Is a quoted wording really the candidate's own text? (owner QA report 30 Nov 2026, Finding B:
 * corrections quoted sentences the candidate never wrote.) Mirrors `WritingLetterQuote.IsInLetter`
 * on the server: case, spacing, quotation marks and punctuation are ignored, and an ellipsis splits
 * the quote into parts that must occur in order. No fuzzy matching. With no letter to compare
 * against, a non-empty quote is kept (nothing is hidden on a guess).
 */
export function isLetterQuote(letter: string | null | undefined, quote: string | null | undefined): boolean {
  if (!quote || !quote.trim()) return false;
  if (!letter || !letter.trim()) return true;
  const haystack = plain(letter);
  let at = 0;
  let any = false;
  for (const part of quote.split(/\.{3,}|…|\[\s*\.{3}\s*\]/)) {
    const needle = plain(part);
    if (!needle) continue;
    const found = haystack.indexOf(needle, at);
    if (found < 0) return false;
    // Step back one: the padding space that closes this part may open the next one.
    at = found + needle.length - 1;
    any = true;
  }
  return any;
}

/** Lower-case letters and digits only, one space between words, padded so a match is whole words. */
function plain(text: string): string {
  const s = text.normalize('NFKC').toLowerCase().replace(/[^\p{L}\p{N}]+/gu, ' ').trim();
  return s ? ` ${s} ` : '';
}
