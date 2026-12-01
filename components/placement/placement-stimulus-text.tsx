import { Fragment, type ReactNode } from 'react';

/**
 * How the placement test shows the text of a Reading stimulus and the stem of a question (specification R-01).
 *
 * The stored text is plain text with two quirks that must never reach the candidate raw:
 *  - a blank is written as a token: `[GAP]`, `[GAP 2]`, `[gap]` (a missing sentence) or a run of underscores
 *    (a missing word, as in Language Systems stems). Each becomes an inline, visibly distinct blank that a
 *    screen reader announces as a gap instead of reading "bracket G A P bracket";
 *  - the seed was hard-wrapped at about 120 characters, so a sentence can be split by a line break in the middle.
 *    Showing it with `white-space: pre-line` printed those breaks as ragged half-lines.
 *
 * Line breaks are therefore decided, never copied. Within one paragraph (paragraphs are separated by a blank line)
 * a break is KEPT when it is part of the text's structure and replaced by a space when it is only a wrap. The rule
 * is deliberately conservative: when in doubt the break is kept, so a notice, an e-mail, a list or a labelled pair
 * ("Notice A: ... / Notice B: ...") never runs together. A break is kept when any of these holds:
 *  - the line before it is short (under 60 characters): a heading, a greeting, a sign-off, a "From:" line.
 *    A hard-wrapped prose line is far longer than that;
 *  - the next line starts with a list marker ("-", "*", "1.", "a)") or a short label ("Review 2:", "Subject:");
 *  - the line before it ends a sentence (. ! ? : and a closing quote) and the next starts with a capital or a digit.
 * Otherwise the two lines are joined with a single space: a line that stops mid-sentence, or whose successor starts
 * with a lower-case letter, is a wrapped sentence.
 *
 * Only React text nodes are produced: nothing here ever injects HTML.
 */

/** A hard-wrapped prose line is much longer than this; a heading, greeting or sign-off is shorter. */
const SHORT_LINE_CHARS = 60;

/** A blank the text asks the candidate to fill: "[GAP]", "[GAP 2]", "[gap]", or three or more underscores. */
const BLANK_PATTERN = /\[\s*gap\s*(\d+)?\s*\]|_{3,}/gi;

/** A list marker or a short capitalised label at the start of a line: "- ", "1. ", "a) ", "Notice B: ", "Subject: ". */
const LIST_OR_LABEL = /^(?:[-*•–]\s|\(?\d{1,2}[.)]\s|\(?[A-Za-z][.)]\s|[A-Z][\w'’ -]{0,28}:(?:\s|$))/;

/** A line that ends a sentence (or introduces what follows), allowing a closing quote or bracket. */
const SENTENCE_END = /[.!?…:]["'”’)]*$/;

/** Does the next line start a new sentence (capital letter, digit or opening quote) rather than continue one? */
const STARTS_NEW = /^["'“‘(]?[A-Z0-9]/;

function keepBreak(previous: string, next: string): boolean {
  if (previous.length < SHORT_LINE_CHARS) return true;
  if (LIST_OR_LABEL.test(next)) return true;
  return SENTENCE_END.test(previous) && STARTS_NEW.test(next);
}

/** The lines of one paragraph, with the wrap-only line breaks removed. */
function joinWrappedLines(block: string): string[] {
  const physical = block
    .split('\n')
    .map((line) => line.trim())
    .filter((line) => line.length > 0);
  const lines: string[] = [];
  physical.forEach((line, index) => {
    if (index === 0 || keepBreak(physical[index - 1], line)) lines.push(line);
    else lines[lines.length - 1] = `${lines[lines.length - 1]} ${line}`;
  });
  return lines;
}

/** Paragraphs (blank-line separated), each as the lines that keep their break. */
function toParagraphs(text: string): string[][] {
  return text
    .replace(/\r\n?/g, '\n')
    .split(/\n[ \t]*\n/)
    .map(joinWrappedLines)
    .filter((lines) => lines.length > 0);
}

/** One blank: a bordered, tinted box a sighted reader sees, named for a screen reader. */
function Blank({ label, number }: { label: string; number?: string }) {
  return (
    <span
      role="img"
      aria-label={label}
      className="mx-0.5 inline-block min-w-14 rounded border-b-2 border-primary bg-primary/10 px-2 text-center align-baseline text-xs font-semibold text-primary"
    >
      {number ?? <>&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;</>}
    </span>
  );
}

/** A line of text with every blank token replaced by a <Blank>. */
function renderInline(line: string, keyPrefix: string): ReactNode[] {
  const parts: ReactNode[] = [];
  let last = 0;
  let count = 0;
  for (const match of line.matchAll(BLANK_PATTERN)) {
    const start = match.index ?? 0;
    if (start > last) parts.push(line.slice(last, start));
    const isGapToken = match[0].startsWith('[');
    const number = match[1];
    const label = isGapToken
      ? `gap${number ? ` ${number}` : ''}: a sentence is missing here`
      : 'blank: a word or phrase is missing here';
    parts.push(<Blank key={`${keyPrefix}-blank-${count}`} label={label} number={number} />);
    count += 1;
    last = start + match[0].length;
  }
  if (last < line.length) parts.push(line.slice(last));
  return parts;
}

/**
 * The text of a Reading stimulus: real paragraphs, wrapped sentences rejoined, structure kept, blanks as boxes.
 * Renders inside the stimulus card in place of the raw text with `whitespace-pre-line`.
 */
export function StimulusText({ text }: { text: string }) {
  const paragraphs = toParagraphs(text);
  return (
    <div className="space-y-3 break-words text-sm leading-relaxed text-navy">
      {paragraphs.map((lines, paragraph) => (
        <p key={paragraph}>
          {lines.map((line, index) => (
            <Fragment key={index}>
              {index > 0 ? <br /> : null}
              {renderInline(line, `${paragraph}-${index}`)}
            </Fragment>
          ))}
        </p>
      ))}
    </div>
  );
}

/**
 * A question stem on one line, with its blanks (the underscores of a Language Systems stem, or a `[GAP]`) shown as
 * boxes. Use inside the stem's own element so its id and styling stay with the question card.
 */
export function StemText({ text }: { text: string }) {
  return <>{renderInline(text, 'stem')}</>;
}
