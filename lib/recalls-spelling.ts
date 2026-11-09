/**
 * Typed-answer rule for Recall words. Mirrors the server's `RecallCanonicalSpelling.Matches`
 * (backend/src/OetLearner.Api/Services/Recalls/RecallCanonicalSpelling.cs): technical clean-up only.
 * Any keyboard hyphen glyph counts as "-", any apostrophe glyph as "'", stray spaces collapse, letter case is
 * ignored. It never makes a second English spelling right: "colour" and "color" differ, and so do
 * "beta-blockers" and "beta blockers". Change both files together.
 */
export function normaliseTypedSpelling(value: string | null | undefined): string {
  return (value ?? '')
    .normalize('NFC')
    .replace(/[\u00AD\u200B-\u200D\u2060\uFEFF]/g, '')
    .replace(/[\u2010-\u2015\u2212\uFE58\uFE63\uFF0D]/g, '-')
    .replace(/[\u2018\u2019\u201B\u02BC\u2032]/g, "'")
    .replace(/\s+/g, ' ')
    .trim();
}

export function typedMatchesCanonical(canonical: string | null | undefined, typed: string | null | undefined): boolean {
  return normaliseTypedSpelling(typed).toLowerCase() === normaliseTypedSpelling(canonical).toLowerCase();
}
