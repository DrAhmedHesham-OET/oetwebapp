/**
 * Sami answers location, entitlement and boundary questions deterministically on the server. Each place the
 * learner can go is a markdown link on its own line at the end of the message, for example
 * `[Open Listening Recalls](https://app.example.com/recalls/words)`.
 *
 * `splitActionLines` peels that trailing run of lone-link lines off so the UI can show them as buttons. The
 * rest of the message is returned untouched and renders as markdown exactly as before.
 */

export interface ActionLine {
  label: string;
  href: string;
}

export interface SplitActionLines {
  /** The message without its trailing link lines. Empty when the whole message was links. */
  body: string;
  actions: ActionLine[];
}

/** The most buttons one answer shows. Link lines past this stay in the text as ordinary links. */
const MAX_ACTIONS = 4;

/** A line that is nothing but `[label](href)`: the same link grammar `MarkdownContent` parses. */
const LONE_LINK = /^\s*\[([^\]]+)\]\(([^)\s]+)\)\s*$/;

/**
 * http(s) URLs, or a path with a single leading slash. `//host` and `/\host` are refused: a browser reads
 * both as another origin.
 */
const SAFE_HREF = /^(?:https?:\/\/\S+|\/(?![/\\])\S*)$/i;

function parseActionLine(line: string): ActionLine | null {
  const match = LONE_LINK.exec(line);
  if (!match) return null;
  const label = match[1].replace(/\*\*|__|`/g, '').trim();
  const href = match[2];
  return label && SAFE_HREF.test(href) ? { label, href } : null;
}

/**
 * Splits the trailing run of lone-link lines off a message. Blank lines between the body and the run, or
 * between links, are skipped; the run ends at the first non-blank line that is not an accepted link.
 */
export function splitActionLines(content: string): SplitActionLines {
  const text = content ?? '';
  const lines = text.replace(/\r\n/g, '\n').split('\n');
  const run: { raw: string; action: ActionLine }[] = [];
  let bodyEnd = lines.length;

  for (let index = lines.length - 1; index >= 0; index -= 1) {
    const line = lines[index];
    if (line.trim()) {
      const action = parseActionLine(line);
      if (!action) break;
      run.unshift({ raw: line.trim(), action });
    }
    bodyEnd = index;
  }

  if (run.length === 0) return { body: text, actions: [] };

  // Links past the cap are not dropped: they go back under the text as plain markdown links.
  const overflow = run.slice(MAX_ACTIONS).map((entry) => entry.raw).join('\n');
  const body = [lines.slice(0, bodyEnd).join('\n').trim(), overflow].filter(Boolean).join('\n\n');
  return { body, actions: run.slice(0, MAX_ACTIONS).map((entry) => entry.action) };
}

/**
 * The in-app path (`pathname + search + hash`) for a link to this app, or null for any other site. A
 * root-relative path is always internal; an absolute URL is internal only when it matches `origin`.
 */
export function toInternalPath(href: string, origin: string): string | null {
  if (href.startsWith('/')) return href;
  if (!origin) return null;
  try {
    const url = new URL(href);
    return url.origin === origin ? `${url.pathname}${url.search}${url.hash}` : null;
  } catch {
    return null;
  }
}
