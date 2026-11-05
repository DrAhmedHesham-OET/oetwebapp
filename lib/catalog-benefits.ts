/**
 * Visual hierarchy of a package's included features (owner brief 1 Nov 2026, "Package Card Visual Hierarchy"). The copy stays
 * plain admin-editable text; the emphasis level is derived here, once, so every card, drawer and checkout surface agrees and a
 * custom product added in the admin simply falls back to the regular support style. No markdown ever reaches a card.
 */
export type BenefitLevel = 'primary' | 'secondary' | 'support';

const SUPPORT = /(\b(day|days|month|months)\b.*\baccess\b|^\d+-(day|month) access|\bno assessment credits\b|\bmarking included\b|\baccess and updates\b)/i;
const PRIMARY = /^(\d|unlimited|everything in|full recorded|full access to sami|(2026 )?tutor ?book|complete 2026|instant answer|automatic answer|detailed writing assessment|live virtual patient|two-way|detailed oet speaking|oet criteria-based|rulebook-based|priority assessment|full basic english|recorded basic english)|voice-note|detailed correction|personally assessed|expert tutor/i;
const SECONDARY = /(rulebook|lectures|criteri)/i;

export function benefitLevel(line: string): BenefitLevel {
  if (SUPPORT.test(line)) return 'support';
  if (PRIMARY.test(line)) return 'primary';
  return SECONDARY.test(line) ? 'secondary' : 'support';
}

export type TextRun = { text: string; bold: boolean };

const ACCESS_PERIOD = /(\d+\s*(?:days?|months?|years?)|permanent (?:tutorbook )?access)/gi;
const ACCESS_LINE = /\b(access|validity|valid|from purchase)\b/i;

/**
 * Splits text into runs so only the access period is bold ("90 Days Access" -> bold "90 Days"), never the whole line and never
 * a changed word (owner brief 5 Nov 2026: the stored duration is shown, nothing is inferred). Chips are metadata, so they emphasise
 * any period; a benefit line only when it is about access, so "within 3 days" style promises stay plain.
 */
export function emphasiseAccess(text: string, isChip = false): TextRun[] {
  if (!isChip && !ACCESS_LINE.test(text)) return [{ text, bold: false }];
  const runs: TextRun[] = [];
  let last = 0;
  for (const match of text.matchAll(ACCESS_PERIOD)) {
    const start = match.index ?? 0;
    if (start > last) runs.push({ text: text.slice(last, start), bold: false });
    runs.push({ text: match[0], bold: true });
    last = start + match[0].length;
  }
  if (last < text.length) runs.push({ text: text.slice(last), bold: false });
  return runs.length > 0 ? runs : [{ text, bold: false }];
}

/** "Lead benefit - explanation": the lead is the part before the first " - " (bold on cards), or null when there is none. */
export function splitLead(line: string): { lead: string; rest: string } | null {
  const at = line.indexOf(' - ');
  return at > 0 ? { lead: line.slice(0, at), rest: line.slice(at + 3) } : null;
}

/** A description whose first line is a headline ("Headline\nSummary"), or null for a plain one-paragraph description. */
export function splitHeadline(description: string): { headline: string; summary: string } | null {
  const at = description.indexOf('\n');
  return at > 0 ? { headline: description.slice(0, at).trim(), summary: description.slice(at + 1).trim() } : null;
}

/** Benefit lines without any stray markdown markers; the title of a two-line feature decides its level. */
export function cleanBenefit(line: string): string {
  return line.replace(/\*\*/g, '');
}

/** The lines a compact card shows: the value lines first, then access, in their authored order. */
export function cardBenefits(features: readonly string[], limit = 6): string[] {
  const rank = (line: string) => (benefitLevel(line) === 'support' ? 1 : 0);
  const picked = [...features].sort((a, b) => rank(a) - rank(b)).slice(0, limit);
  // The access period must never fall off a compact card (owner brief 5 Nov 2026): it replaces the last line when it was cut.
  const access = features.find((line) => emphasiseAccess(line).some((run) => run.bold));
  if (access && !picked.includes(access) && picked.length > 0) picked[picked.length - 1] = access;
  return picked;
}

export type PackageHighlight = { label: string; tone: 'strong' | 'subtle' | 'unlimited' } | null;

/**
 * The one special treatment a card may carry: Ultimate keeps its own gold frame elsewhere; Mastery alone gets the thin gold accent;
 * Standard in each skill group is subtly Recommended, never gold; Complete, Nursing Premium and Mega keep the clear purple label.
 */
export function packageHighlight(pkg: { code: string; featured: boolean; badges: readonly string[] }): PackageHighlight {
  if (pkg.code === 'pkg_oet_mastery') return { label: 'UNLIMITED PRACTICE', tone: 'unlimited' };
  if (/^pkg_(listening|reading|writing|speaking)_standard$/.test(pkg.code)) return { label: 'Recommended', tone: 'subtle' };
  if (!pkg.featured) return null;
  if (pkg.badges.includes('Recommended')) return { label: 'Recommended', tone: 'strong' };
  return { label: pkg.badges.includes('Best value') ? 'Best Value' : 'Most popular', tone: 'strong' };
}
