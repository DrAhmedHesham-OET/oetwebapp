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

/** Benefit lines without any stray markdown markers; the title of a two-line feature decides its level. */
export function cleanBenefit(line: string): string {
  return line.replace(/\*\*/g, '');
}

/** The lines a compact card shows: the value lines first, then access, in their authored order. */
export function cardBenefits(features: readonly string[], limit = 6): string[] {
  const rank = (line: string) => (benefitLevel(line) === 'support' ? 1 : 0);
  return [...features].sort((a, b) => rank(a) - rank(b)).slice(0, limit);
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
