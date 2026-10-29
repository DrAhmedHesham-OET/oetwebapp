import { Fragment, type ReactNode } from 'react';

/**
 * The catalogue API marks the benefit phrases of a course description as `**phrase**` (one place, server side, so every
 * surface shows the same bold words). This renders those markers as bold text and leaves everything else as plain text.
 */
export function renderEmphasis(text: string): ReactNode {
  return text.split(/\*\*(.+?)\*\*/g).map((part, index) =>
    index % 2 === 1 ? (
      <strong key={index} className="font-bold text-navy">
        {part}
      </strong>
    ) : (
      <Fragment key={index}>{part}</Fragment>
    ),
  );
}
