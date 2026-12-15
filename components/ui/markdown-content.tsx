import type { CSSProperties, ReactNode } from 'react';
import { cn } from '@/lib/utils';

export interface MarkdownContentProps {
  markdown: string;
  className?: string;
  /**
   * When true, Sami normal mode: inline backticks and fenced code blocks render as
   * ordinary words/text, so technical "mini boxes" never appear in normal answers.
   * Explicit technical answers can still be given as plain text.
   */
  plain?: boolean;
}

type TableAlignment = 'start' | 'left' | 'center' | 'right';

type TextDir = 'rtl' | 'ltr' | 'auto';

const ARABIC_WORDS = /[؀-ۿݐ-ݿࢠ-ࣿﭐ-﷿ﹰ-﻿]+/g;
const LATIN_WORDS = /[A-Za-z]+/g;

/**
 * Reading direction of one block, by its words rather than its first letter: an Arabic sentence that opens with
 * "Listening", or carries several English OET terms, is still an Arabic sentence, while one Arabic word inside an
 * English sentence is not. Links are ignored so a long URL cannot flip an Arabic paragraph. A block with no letters
 * at all follows the surrounding page.
 */
export function blockDir(text: string): TextDir {
  const plain = text.replace(/https?:\/\/\S+/g, ' ');
  const arabic = (plain.match(ARABIC_WORDS) ?? []).length;
  const latin = (plain.match(LATIN_WORDS) ?? []).length;
  if (arabic === 0 && latin === 0) return 'auto';
  if (arabic === 0) return 'ltr';
  return (arabic >= 2 ? arabic * 2 >= latin : latin === 0) ? 'rtl' : 'ltr';
}

// One left-to-right phrase inside Arabic text: a URL, or Latin words / numbers with the joiners that belong
// inside one phrase ("short answer", "0/500", "35 min", "7-day"). Parentheses are never part of a run, so a
// bracket is never split from its partner.
const LTR_RUN = /https?:\/\/[^\s)،؛]+|[A-Za-z0-9](?:[A-Za-z0-9 .,'’:/%+\-_&=?#@]*[A-Za-z0-9%])?/g;

/** Wrap each left-to-right run in its own isolate so it keeps its internal order and cannot reorder the Arabic around it. */
function isolateLtr(value: string, keyBase: string): ReactNode[] {
  const out: ReactNode[] = [];
  const run = new RegExp(LTR_RUN.source, 'g');
  let last = 0;
  let count = 0;
  let match: RegExpExecArray | null;
  while ((match = run.exec(value)) !== null) {
    if (match.index > last) out.push(value.slice(last, match.index));
    out.push(<bdi key={`${keyBase}-${count++}`} dir="ltr">{match[0]}</bdi>);
    last = match.index + match[0].length;
  }
  if (last < value.length) out.push(value.slice(last));
  return out;
}

type MarkdownBlock =
  | { type: 'heading'; level: 1 | 2 | 3 | 4 | 5 | 6; text: string }
  | { type: 'paragraph'; text: string }
  | { type: 'blockquote'; text: string }
  | { type: 'list'; ordered: boolean; items: string[] }
  | { type: 'code'; text: string }
  | { type: 'table'; header: string[]; alignments: TableAlignment[]; rows: string[][] };

export function MarkdownContent({ markdown, className, plain }: MarkdownContentProps) {
  const source = plain ? normalizePlainMarkdown(markdown ?? '') : (markdown ?? '');
  const blocks = parseMarkdownBlocks(source);
  if (blocks.length === 0) return null;

  return <div className={cn('space-y-3', className)}>{blocks.map((block, index) => renderBlock(block, index))}</div>;
}

function renderBlock(block: MarkdownBlock, index: number): ReactNode {
  const key = `${block.type}-${index}`;

  switch (block.type) {
    case 'heading': {
      // Rendered two levels down (markdown # is h3): this content sits inside a page or chat that already has its own h1 and h2.
      const headingClasses = 'font-bold tracking-tight text-current';
      const dir = blockDir(block.text);
      const inline = renderInline(block.text, `${key}-inline`, dir === 'rtl');
      switch (block.level) {
        case 1:
          return <h3 key={key} dir={dir} className={cn(headingClasses, 'text-xl')}>{inline}</h3>;
        case 2:
          return <h4 key={key} dir={dir} className={cn(headingClasses, 'text-lg')}>{inline}</h4>;
        case 3:
          return <h5 key={key} dir={dir} className={cn(headingClasses, 'text-base')}>{inline}</h5>;
        case 4:
          return <h6 key={key} dir={dir} className={cn(headingClasses, 'text-sm')}>{inline}</h6>;
        case 5:
          return <h6 key={key} dir={dir} className={cn(headingClasses, 'text-sm')}>{inline}</h6>;
        case 6:
        default:
          return <h6 key={key} dir={dir} className={cn(headingClasses, 'eyebrow')}>{inline}</h6>;
      }
    }
    case 'paragraph': {
      const dir = blockDir(block.text);
      return (
        <p key={key} dir={dir} className="whitespace-pre-wrap leading-6 text-current">
          {renderInline(block.text, `${key}-inline`, dir === 'rtl')}
        </p>
      );
    }
    case 'blockquote': {
      const dir = blockDir(block.text);
      return (
        <blockquote key={key} dir={dir} className="rounded-xl border border-border bg-background-light px-4 py-3 italic text-current">
          <span className="whitespace-pre-wrap leading-6">
            {renderInline(block.text, `${key}-inline`, dir === 'rtl')}
          </span>
        </blockquote>
      );
    }
    case 'list': {
      const dir = blockDir(block.items.join(' '));
      const items = block.items.map((item, itemIndex) => (
        <li key={`${key}-item-${itemIndex}`} className="whitespace-pre-wrap">
          {renderInline(item, `${key}-item-${itemIndex}`, dir === 'rtl')}
        </li>
      ));
      return block.ordered ? (
        <ol key={key} dir={dir} className="list-decimal space-y-1 ps-5 leading-6 text-current">{items}</ol>
      ) : (
        <ul key={key} dir={dir} className="list-disc space-y-1 ps-5 leading-6 text-current">{items}</ul>
      );
    }
    case 'code':
      return (
        <pre key={key} dir="ltr" className="overflow-x-auto rounded-xl border border-border bg-background-light px-4 py-3 text-xs leading-6 text-current">
          <code className="font-mono whitespace-pre-wrap">{block.text}</code>
        </pre>
      );
    case 'table': {
      // One direction for the whole table, so its columns read in one order and every cell aligns the same way.
      const dir = blockDir([...block.header, ...block.rows.flat()].join(' '));
      const rtl = dir === 'rtl';
      return (
        <div key={key} dir={dir} className="overflow-x-auto rounded-xl border border-border">
          <table className="min-w-full border-collapse text-sm text-current">
            <thead className="bg-background-light">
              <tr className="border-b border-border/60">
                {block.header.map((cell, cellIndex) => {
                  const alignment = block.alignments[cellIndex] ?? 'start';
                  return (
                    <th
                      key={`${key}-head-${cellIndex}`}
                      scope="col"
                      className="border-b border-border/60 px-3 py-2 font-semibold"
                      style={tableAlignmentStyle(alignment)}
                    >
                      {renderInline(cell, `${key}-head-${cellIndex}`, rtl)}
                    </th>
                  );
                })}
              </tr>
            </thead>
            <tbody className="divide-y divide-border/50 bg-surface">
              {block.rows.map((row, rowIndex) => (
                <tr key={`${key}-row-${rowIndex}`}>
                  {block.header.map((_, cellIndex) => {
                    const alignment = block.alignments[cellIndex] ?? 'start';
                    const cell = row[cellIndex] ?? '';
                    return (
                      <td
                        key={`${key}-row-${rowIndex}-cell-${cellIndex}`}
                        className="px-3 py-2 align-top"
                        style={tableAlignmentStyle(alignment)}
                      >
                        <div className="whitespace-pre-wrap leading-6">
                          {renderInline(cell, `${key}-row-${rowIndex}-cell-${cellIndex}`, rtl)}
                        </div>
                      </td>
                    );
                  })}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      );
    }
    default:
      return null;
  }
}

function tableAlignmentStyle(alignment: TableAlignment): CSSProperties {
  return {
    textAlign: alignment,
  };
}

function parseMarkdownBlocks(markdown: string): MarkdownBlock[] {
  const lines = markdown.replace(/\r\n/g, '\n').split('\n');
  const blocks: MarkdownBlock[] = [];
  let index = 0;

  while (index < lines.length) {
    const line = lines[index];
    if (!line.trim()) {
      index += 1;
      continue;
    }

    const heading = line.match(/^(#{1,6})\s+(.+)$/);
    if (heading) {
      blocks.push({
        type: 'heading',
        level: heading[1].length as 1 | 2 | 3 | 4 | 5 | 6,
        text: heading[2].trim(),
      });
      index += 1;
      continue;
    }

    if (line.startsWith('```')) {
      const fenceInfo = line.slice(3).trim();
      const codeLines: string[] = [];
      index += 1;
      while (index < lines.length && !lines[index].startsWith('```')) {
        codeLines.push(lines[index]);
        index += 1;
      }
      if (index < lines.length && lines[index].startsWith('```')) {
        index += 1;
      }
      blocks.push({ type: 'code', text: codeLines.join('\n') });
      void fenceInfo;
      continue;
    }

    // A model sometimes writes the header row twice before the separator; show it once.
    if (line.includes('|') && isTableStart(lines, index + 1) && sameRow(splitTableRow(line), splitTableRow(lines[index + 1]))) {
      index += 1;
      continue;
    }

    if (isTableStart(lines, index)) {
      const table = parseTableBlock(lines, index);
      if (table) {
        blocks.push(table.block);
        index = table.nextIndex;
        continue;
      }
    }

    if (line.trimStart().startsWith('> ')) {
      const quoteLines: string[] = [];
      while (index < lines.length) {
        const current = lines[index];
        if (!current.trim()) break;
        if (!current.trimStart().startsWith('> ')) break;
        quoteLines.push(current.trimStart().replace(/^>\s?/, ''));
        index += 1;
      }
      blocks.push({ type: 'blockquote', text: quoteLines.join('\n') });
      continue;
    }

    const listMatch = line.match(/^(\s*)(?:[-*+]|\d+\.)\s+(.+)$/);
    if (listMatch) {
      const ordered = /\d+\.$/.test(listMatch[0].trimStart().split(/\s+/)[0] ?? '');
      const items: string[] = [];
      while (index < lines.length) {
        const current = lines[index];
        const currentMatch = current.match(/^(\s*)(?:[-*+]|\d+\.)\s+(.+)$/);
        if (!currentMatch) break;
        items.push(currentMatch[2]);
        index += 1;
      }
      blocks.push({ type: 'list', ordered, items });
      continue;
    }

    const paragraphLines: string[] = [];
    while (index < lines.length) {
      const current = lines[index];
      if (!current.trim()) break;
      if (paragraphLines.length > 0 && isBlockStarter(current, lines[index + 1])) break;
      if (paragraphLines.length === 0 && isBlockStarter(current, lines[index + 1])) break;
      paragraphLines.push(current);
      index += 1;
    }
    if (paragraphLines.length === 0) {
      paragraphLines.push(line);
      index += 1;
    }
    blocks.push({ type: 'paragraph', text: paragraphLines.join('\n') });
  }

  return blocks;
}

function isBlockStarter(line: string, nextLine?: string): boolean {
  if (!line.trim()) return true;
  if (/^#{1,6}\s+/.test(line)) return true;
  if (line.startsWith('```')) return true;
  if (line.trimStart().startsWith('> ')) return true;
  if (/^(\s*)(?:[-*+]|\d+\.)\s+/.test(line)) return true;
  return isTableStart([line, nextLine ?? ''], 0);
}

function isTableStart(lines: string[], index: number): boolean {
  const current = lines[index];
  const next = lines[index + 1];
  if (!current || !next) return false;
  if (!current.includes('|')) return false;
  return isTableSeparator(next);
}

function isTableSeparator(line: string): boolean {
  const cells = splitTableRow(line);
  if (cells.length < 2) return false;
  return cells.every((cell) => /^:?-{3,}:?$/.test(cell.replace(/\s+/g, '')));
}

function parseTableBlock(lines: string[], startIndex: number): { block: MarkdownBlock; nextIndex: number } | null {
  if (!isTableStart(lines, startIndex)) return null;

  const header = splitTableRow(lines[startIndex]);
  const separator = splitTableRow(lines[startIndex + 1]);
  const alignments = separator.map(parseTableAlignment);
  const rows: string[][] = [];
  let index = startIndex + 2;

  while (index < lines.length) {
    const current = lines[index];
    if (!current.trim()) break;
    if (!current.includes('|')) break;
    const row = splitTableRow(current);
    // The header repeated as the first body row is one header, not a data row.
    if (!(rows.length === 0 && sameRow(row, header))) rows.push(row);
    index += 1;
  }

  return {
    block: {
      type: 'table',
      header,
      alignments: alignments.length > 0 ? alignments : header.map(() => 'left'),
      rows,
    },
    nextIndex: index,
  };
}

function splitTableRow(row: string): string[] {
  const trimmed = row.trim();
  const content = trimmed.startsWith('|') ? trimmed.slice(1) : trimmed;
  const normalized = content.endsWith('|') ? content.slice(0, -1) : content;
  const cells: string[] = [];
  let current = '';
  let escaped = false;

  for (const char of normalized) {
    if (escaped) {
      current += char;
      escaped = false;
      continue;
    }
    if (char === '\\') {
      escaped = true;
      continue;
    }
    if (char === '|') {
      cells.push(current.trim());
      current = '';
      continue;
    }
    current += char;
  }

  cells.push(current.trim());
  return cells;
}

function parseTableAlignment(cell: string): TableAlignment {
  const value = cell.trim();
  const left = value.startsWith(':');
  const right = value.endsWith(':');
  if (left && right) return 'center';
  if (right) return 'right';
  if (left) return 'left';
  // No marker: follow the table's own reading direction (left in English, right in Arabic).
  return 'start';
}

function sameRow(a: string[], b: string[]): boolean {
  const norm = (cells: string[]) => cells.map((c) => c.replace(/\s+/g, ' ').trim().toLowerCase()).join('|');
  return a.length > 0 && norm(a) === norm(b);
}

function renderInline(text: string, keyPrefix: string, rtl = false): ReactNode[] {
  const nodes: ReactNode[] = [];
  let index = 0;
  let keyIndex = 0;

  const pushText = (value: string) => {
    if (!value) return;
    if (rtl) nodes.push(...isolateLtr(value, `${keyPrefix}-ltr-${keyIndex++}`));
    else nodes.push(value);
  };

  while (index < text.length) {
    // A line break inside a table cell or a list item ("Task one<br>Task two"): the only HTML the renderer accepts.
    const lineBreak = /^<br\s*\/?>/i.exec(text.slice(index, index + 8));
    if (lineBreak) {
      nodes.push(<br key={`${keyPrefix}-br-${keyIndex++}`} />);
      index += lineBreak[0].length;
      continue;
    }

    if (text.startsWith('**', index)) {
      const end = text.indexOf('**', index + 2);
      if (end !== -1) {
        const inner = text.slice(index + 2, end);
        nodes.push(
          <strong key={`${keyPrefix}-strong-${keyIndex++}`}>
            {renderInline(inner, `${keyPrefix}-strong-${keyIndex}`, rtl)}
          </strong>,
        );
        index = end + 2;
        continue;
      }
    }

    if (text.startsWith('__', index)) {
      const end = text.indexOf('__', index + 2);
      if (end !== -1) {
        const inner = text.slice(index + 2, end);
        nodes.push(
          <strong key={`${keyPrefix}-strong-${keyIndex++}`}>
            {renderInline(inner, `${keyPrefix}-strong-${keyIndex}`, rtl)}
          </strong>,
        );
        index = end + 2;
        continue;
      }
    }

    if (text[index] === '[') {
      const link = parseLink(text.slice(index));
      if (link) {
        const safeHref = sanitizeHref(link.href);
        if (safeHref) {
          nodes.push(
            <a key={`${keyPrefix}-link-${keyIndex++}`} href={safeHref} className="underline underline-offset-2">
              {renderInline(link.label, `${keyPrefix}-link-${keyIndex}`, rtl)}
            </a>,
          );
        } else {
          pushText(`[${link.label}](${link.href})`);
        }
        index += link.length;
        continue;
      }
    }

    if (text[index] === '`') {
      const end = text.indexOf('`', index + 1);
      if (end !== -1) {
        nodes.push(
          <code key={`${keyPrefix}-code-${keyIndex++}`} className="rounded border border-border bg-background-light px-1 py-0.5 font-mono text-[0.9em] text-current">
            {text.slice(index + 1, end)}
          </code>,
        );
        index = end + 1;
        continue;
      }
    }

    if (text[index] === '*' && text[index + 1] !== '*') {
      const end = text.indexOf('*', index + 1);
      if (end !== -1) {
        const inner = text.slice(index + 1, end);
        nodes.push(
          <em key={`${keyPrefix}-em-${keyIndex++}`}>
            {renderInline(inner, `${keyPrefix}-em-${keyIndex}`, rtl)}
          </em>,
        );
        index = end + 1;
        continue;
      }
    }

    let nextIndex = index + 1;
    while (nextIndex < text.length && !isInlineSpecialStart(text, nextIndex)) {
      nextIndex += 1;
    }
    pushText(text.slice(index, nextIndex));
    index = nextIndex;
  }

  return nodes;
}

function isInlineSpecialStart(text: string, index: number): boolean {
  return text[index] === '*' || text[index] === '_' || text[index] === '`' || text[index] === '[' || text[index] === '<';
}

function parseLink(text: string): { label: string; href: string; length: number } | null {
  const match = text.match(/^\[([^\]]+)\]\(([^)]+)\)/);
  if (!match) return null;
  return {
    label: match[1],
    href: match[2],
    length: match[0].length,
  };
}

/**
 * Remove code fences and inline code styling from Sami normal answers so no
 * technical mini-boxes appear. Real code/paths are only rendered when the user
 * explicitly asks for technical detail (use MarkdownContent without `plain`).
 */
function normalizePlainMarkdown(markdown: string): string {
  return markdown
    .replace(/```[^\n]*\n?([\s\S]*?)```/g, (_match, inner: string) => inner.trim())
    .replace(/`([^`]+)`/g, '$1');
}

function sanitizeHref(href: string): string | null {
  const trimmed = href.trim();
  if (/^(https?:|mailto:|tel:|\/|#)/i.test(trimmed)) return trimmed;
  return null;
}
