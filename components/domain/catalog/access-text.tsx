import { emphasiseAccess, splitHeadline } from '@/lib/catalog-benefits';

/**
 * Text with its access period in bold ("90 Days" in "90 Days Access"); every other word is untouched.
 * The runs sit inside ONE span: chips are `inline-flex`, and a fragment would turn each run into its own flex item,
 * which drops the space at the start of " from purchase" and renders "6 monthsfrom purchase" (owner brief 5 Dec 2026).
 */
export function AccessText({ text, isChip = false }: { text: string; isChip?: boolean }) {
  return (
    <span>
      {emphasiseAccess(text, isChip).map((run, index) =>
        run.bold ? (
          <strong key={index} className="font-bold text-navy">
            {run.text}
          </strong>
        ) : (
          <span key={index}>{run.text}</span>
        ),
      )}
    </span>
  );
}

/** A package description; a first line followed by a line break is the headline and reads bold above the summary. */
export function PackageDescription({ text, className }: { text: string; className?: string }) {
  const parts = splitHeadline(text);
  if (!parts) return <p className={className}>{text}</p>;
  return (
    <p className={className}>
      <strong className="block text-base font-bold leading-snug text-navy">{parts.headline}</strong>
      {parts.summary}
    </p>
  );
}
