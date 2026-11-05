'use client';

import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { cn } from '@/lib/utils';
import { usePasteExempt } from '@/lib/paste-exempt';
import { countLetterWords, letterTextToDoc } from '@/lib/writing/letter-text';
import type { WritingEditorMode } from '@/lib/writing/types';
import type {
  AnnotationDecoration,
  AnnotationDecorationType,
} from './tiptap-annotations';

/**
 * StarterKit minus every block and mark that changes what `getText()` returns
 * or eats typed characters through Markdown-style input rules ("- ", "1. ",
 * "# ", "> ", "**", "---"). The letter is plain text: paragraphs (Enter) and
 * line breaks (Shift+Enter) only.
 */
const PLAIN_LETTER_STARTER_KIT = {
  heading: false,
  bulletList: false,
  orderedList: false,
  listItem: false,
  blockquote: false,
  codeBlock: false,
  horizontalRule: false,
  bold: false,
  italic: false,
  strike: false,
  code: false,
};

export interface WritingEditorAnnotation {
  charStart: number;
  charEnd: number;
  type: 'canon' | 'feedback' | 'coach' | 'info';
  note: string;
}

/** Map the parent-facing `type` to the CSS-class-bearing decoration type. */
function toDecorationType(t: WritingEditorAnnotation['type']): AnnotationDecorationType {
  switch (t) {
    case 'canon':
      return 'canon-violation';
    case 'coach':
      return 'coach-hint';
    case 'feedback':
      return 'feedback';
    case 'info':
    default:
      return 'info';
  }
}

function toDecorations(annotations: WritingEditorAnnotation[]): AnnotationDecoration[] {
  return annotations.map((a) => ({
    charStart: a.charStart,
    charEnd: a.charEnd,
    type: toDecorationType(a.type),
    note: a.note,
  }));
}

export interface WritingEditorV2Props {
  /** Read once, when the editor mounts: mount only after the text to restore is known (remount with a new `key` to replace it). */
  initialContent?: string;
  mode: WritingEditorMode;
  /** Fired on every edit by the learner (never on mount). */
  onChange?: (content: string, wordCount: number) => void;
  /** Fired when the writing surface loses focus (a natural moment to save). */
  onBlur?: () => void;
  spellCheck?: boolean;
  annotations?: WritingEditorAnnotation[];
  disabled?: boolean;
  placeholder?: string;
  /**
   * Optional ID for the textarea/contenteditable surface — useful for
   * label-by associations from the parent.
   */
  inputId?: string;
  className?: string;
  /**
   * Strict exam hardening. When true the editor blocks paste + drop and
   * forces spell-check off, regardless of `mode`/`spellCheck`. Used by the
   * computer-mode mock + diagnostic sessions (spec §10/§19.1). Defaults to
   * false so practice/coached surfaces keep their relaxed behaviour.
   */
  blockPaste?: boolean;
  /**
   * Fired when a paste (or text drop) is rejected because `blockPaste` is
   * set. Lets the host log a `paste` attempt-event. Receives the length of
   * the rejected text (0 if unknown).
   */
  onPasteBlocked?: (rejectedLength: number) => void;
  /**
   * Optional render slot for the right rail. The editor lays itself out
   * single-column; the parent wraps it in a grid if a side panel is needed.
   */
  children?: ReactNode;
}

const countWords = countLetterWords;
// Stable: a fresh [] on every parent render (the timer ticks each second) would reconfigure the live editor.
const NO_ANNOTATIONS: WritingEditorAnnotation[] = [];

interface TiptapModule {
  useEditor: (config: unknown) => unknown;
  EditorContent: React.ComponentType<{ editor: unknown; className?: string; spellCheck?: boolean }>;
}

interface StarterKitModule {
  default: { configure: (opts: Record<string, unknown>) => unknown };
}

interface AnnotationsModule {
  AnnotationsExtension: { configure: (opts: { annotations: AnnotationDecoration[] }) => unknown };
}

/**
 * Tiptap-backed writing editor (V2).
 *
 * Strategy:
 *   - On the server (SSR) we render a `<textarea>` fallback so the page
 *     stays interactive even before hydration. Once the client mounts,
 *     we lazy-import `@tiptap/react` + `@tiptap/starter-kit` and swap
 *     to the rich editor.
 *   - If Tiptap is not yet installed (fresh checkout pre-`pnpm install`)
 *     we keep the textarea fallback indefinitely so the editor still
 *     functions. The annotation overlay is rendered above either surface.
 *   - All changes go through `onChange(content, wordCount)`. The
 *     component is uncontrolled internally; do NOT push state changes
 *     back through `initialContent` after mount or you will fight the
 *     editor. Text typed into the textarea before the swap is handed to
 *     Tiptap, and `initialContent` becomes a real document (paragraphs and
 *     line breaks) via `letterTextToDoc`, the inverse of `getText()`.
 *
 * Diagnostic mode: when `mode === 'diagnostic'` and `disabled === true`
 * (parent signals reading-window lock), the surface is read-only.
 */
export function WritingEditorV2({
  initialContent = '',
  mode,
  onChange,
  onBlur,
  spellCheck,
  annotations = NO_ANNOTATIONS,
  disabled = false,
  placeholder = 'Begin writing your response…',
  inputId,
  className,
  blockPaste = false,
  onPasteBlocked,
  children,
}: WritingEditorV2Props) {
  const [tiptap, setTiptap] = useState<{
    react: TiptapModule;
    starterKit: StarterKitModule['default'];
    annotations: AnnotationsModule['AnnotationsExtension'];
  } | null>(null);
  const [fallbackValue, setFallbackValue] = useState(initialContent);
  const textareaRef = useRef<HTMLTextAreaElement>(null);
  const currentValueRef = useRef(initialContent);
  // Spell-check rules: ON in practice modes, OFF in mock per spec §11.4.
  // Caller can override via `spellCheck` prop. Strict `blockPaste` always
  // forces it off (exam fidelity — no spell assistance in mock/diagnostic).
  const effectiveSpellCheck = blockPaste
    ? false
    : typeof spellCheck === 'boolean'
      ? spellCheck
      : mode !== 'mock';

  // Strict paste/drop guard. Wired to both the textarea fallback and the
  // Tiptap surface. `onPasteBlocked` lets the host log a `paste` event.
  const pasteExempt = usePasteExempt();
  const pasteBlocked = blockPaste && !pasteExempt;
  const blockPasteRef = useRef(pasteBlocked);
  blockPasteRef.current = pasteBlocked;
  const onPasteBlockedRef = useRef(onPasteBlocked);
  onPasteBlockedRef.current = onPasteBlocked;

  const handleBlockedPaste = useCallback(
    (e: React.ClipboardEvent<HTMLElement>) => {
      if (!blockPasteRef.current) return;
      e.preventDefault();
      const rejected = e.clipboardData?.getData('text') ?? '';
      onPasteBlockedRef.current?.(rejected.length);
    },
    [],
  );

  const handleBlockedDrop = useCallback((e: React.DragEvent<HTMLElement>) => {
    if (!blockPasteRef.current) return;
    e.preventDefault();
    const rejected = e.dataTransfer?.getData('text') ?? '';
    onPasteBlockedRef.current?.(rejected.length);
  }, []);

  const handleDragOver = useCallback((e: React.DragEvent<HTMLElement>) => {
    if (!blockPasteRef.current) return;
    e.preventDefault();
  }, []);

  useEffect(() => {
    let cancelled = false;
    void (async () => {
      try {
        const [react, starterKitImport, annotationsImport] = await Promise.all([
          import('@tiptap/react') as Promise<TiptapModule>,
          import('@tiptap/starter-kit') as Promise<StarterKitModule>,
          import('./tiptap-annotations') as Promise<AnnotationsModule>,
        ]);
        if (cancelled) return;
        setTiptap({
          react,
          starterKit: starterKitImport.default,
          annotations: annotationsImport.AnnotationsExtension,
        });
      } catch {
        // Tiptap not available — stay on the textarea fallback.
      }
    })();
    return () => {
      cancelled = true;
    };
  }, []);

  const annotationOverlay = useAnnotationOverlay(annotations);

  return (
    <div
      className={cn(
        'relative flex flex-1 flex-col h-full min-h-[24rem] lg:min-h-0 rounded-2xl border border-border bg-surface shadow-sm overflow-hidden',
        'focus-within:ring-2 focus-within:ring-oet-teal/30 focus-within:ring-offset-1',
        className,
      )}
    >
      <div className="flex items-center justify-between border-b border-border px-3 py-2">
        <span className="tile-label text-muted">
          {mode}
          {disabled ? ' · read-only' : ''}
        </span>
        <span className="tile-label text-muted">
          {effectiveSpellCheck ? 'Spell-check on' : 'Spell-check off'}
        </span>
      </div>

      <div
        className="relative min-h-0 flex-1 overflow-y-auto overscroll-contain"
        data-testid="writing-editor"
        // Capture-phase guards so paste/drop is blocked before ProseMirror
        // (or the textarea) processes it. No-ops unless `blockPaste` is set.
        onPasteCapture={pasteBlocked ? handleBlockedPaste : undefined}
        onDropCapture={pasteBlocked ? handleBlockedDrop : undefined}
        onDragOverCapture={pasteBlocked ? handleDragOver : undefined}
      >
        {tiptap ? (
          <TiptapEditor
            tiptap={tiptap}
            // Tiptap reads its content once, at creation — hand over whatever
            // the learner already typed into the textarea before the swap.
            initialContent={fallbackValue}
            disabled={disabled}
            spellCheck={effectiveSpellCheck}
            placeholder={placeholder}
            inputId={inputId}
            annotations={annotations}
            onChange={(content, wordCount) => {
              currentValueRef.current = content;
              setFallbackValue(content);
              onChange?.(content, wordCount);
            }}
            onBlur={onBlur}
          />
        ) : (
          <textarea
            ref={textareaRef}
            id={inputId}
            className={cn(
              'w-full h-full min-h-[24rem] p-4 text-base sm:text-sm leading-relaxed font-sans resize-none',
              'bg-transparent text-navy dark:text-white',
              'focus:outline-none placeholder:text-muted',
              disabled && 'opacity-60 cursor-not-allowed',
            )}
            value={fallbackValue}
            placeholder={placeholder}
            spellCheck={effectiveSpellCheck}
            // Exam-fidelity hardening (spec §11.4/§19.1): when spell-check is
            // off (strict modes) also disable browser autocorrect/autocaps and
            // suppress Grammarly so no external assistance leaks into the mock.
            autoCorrect={effectiveSpellCheck ? 'on' : 'off'}
            autoCapitalize={effectiveSpellCheck ? 'sentences' : 'off'}
            autoComplete={effectiveSpellCheck ? undefined : 'off'}
            {...(effectiveSpellCheck
              ? {}
              : {
                  'data-gramm': 'false',
                  'data-gramm_editor': 'false',
                  'data-enable-grammarly': 'false',
                })}
            disabled={disabled}
            readOnly={disabled}
            onChange={(e) => {
              const next = e.target.value;
              currentValueRef.current = next;
              setFallbackValue(next);
              onChange?.(next, countWords(next));
            }}
            onBlur={onBlur}
            onKeyDown={(e) => {
              if (e.key === 'Tab' && !e.shiftKey) e.preventDefault();
            }}
            onPaste={pasteBlocked ? handleBlockedPaste : undefined}
            onDrop={pasteBlocked ? handleBlockedDrop : undefined}
            onDragOver={pasteBlocked ? handleDragOver : undefined}
            aria-label="Writing editor"
          />
        )}
        {annotationOverlay}
      </div>

      {children ? <div className="border-t border-border">{children}</div> : null}
    </div>
  );
}

/**
 * Tiptap shell. Hosted in a nested component so the outer file does
 * not need to type-import @tiptap/react (which only exists once the
 * dep is installed). All Tiptap props are passed via the dynamic
 * module reference.
 */
function TiptapEditor({
  tiptap,
  initialContent,
  disabled,
  spellCheck,
  placeholder,
  inputId,
  annotations,
  onChange,
  onBlur,
}: {
  tiptap: {
    react: TiptapModule;
    starterKit: StarterKitModule['default'];
    annotations: AnnotationsModule['AnnotationsExtension'];
  };
  initialContent: string;
  disabled: boolean;
  spellCheck: boolean;
  placeholder: string;
  inputId?: string;
  annotations: WritingEditorAnnotation[];
  onChange: (content: string, wordCount: number) => void;
  onBlur?: () => void;
}) {
  const { useEditor, EditorContent } = tiptap.react;
  const StarterKit = tiptap.starterKit;
  const AnnotationsExtension = tiptap.annotations;

  // Decorations are recomputed every render — the parent only re-creates the
  // array when the server payload changes, so this is cheap in practice. The
  // ProseMirror plugin maps decorations through doc changes between renders.
  const decorations = useMemo(() => toDecorations(annotations), [annotations]);

  // When spell-check is off (strict exam modes) we also disable autocorrect/
  // autocapitalise and tell Grammarly to stay out of the contenteditable
  // (spec §11.4/§19.1). These attributes are rendered onto the ProseMirror DOM.
  const hardeningAttrs = spellCheck
    ? { autocorrect: 'on', autocapitalize: 'sentences' }
    : {
        autocorrect: 'off',
        autocapitalize: 'off',
        autocomplete: 'off',
        'data-gramm': 'false',
        'data-gramm_editor': 'false',
        'data-enable-grammarly': 'false',
      };

  const editor = useEditor({
    extensions: [
      StarterKit.configure(PLAIN_LETTER_STARTER_KIT),
      AnnotationsExtension.configure({ annotations: decorations }),
    ],
    content: letterTextToDoc(initialContent),
    editable: !disabled,
    enableInputRules: false,
    enablePasteRules: false,
    editorProps: {
      // Tab stays in the letter (Shift+Tab leaves it): pressing Tab mid-letter must not drop the next keystrokes elsewhere.
      handleKeyDown: (_view: unknown, event: KeyboardEvent) => {
        if (event.key !== 'Tab' || event.shiftKey) return false;
        event.preventDefault();
        return true;
      },
      attributes: {
        id: inputId ?? 'writing-editor-v2',
        'aria-label': 'Writing editor',
        spellcheck: String(spellCheck),
        ...hardeningAttrs,
        // prose-base (16px) on phones: iOS Safari zooms the page when an editable field under 16px is focused.
        class: 'prose prose-base sm:prose-sm dark:prose-invert max-w-none focus:outline-none px-4 py-4 min-h-[20rem]',
      },
    },
    onUpdate: ({ editor: editorInstance }: { editor: { getText(): string } }) => {
      const text = editorInstance.getText();
      onChange(text, countWords(text));
    },
    onBlur: () => onBlur?.(),
  }) as {
    getText(): string;
    setEditable(v: boolean, emitUpdate?: boolean): void;
    setOptions(opts: { extensions?: unknown[] }): void;
    view?: { dispatch?: (tr: unknown) => void };
  } | null;

  // Sync editable state when `disabled` flips.
  useEffect(() => {
    if (!editor) return;
    // No update event: toggling editability is not an edit by the learner.
    editor.setEditable(!disabled, false);
  }, [editor, disabled]);

  // Reconfigure the annotation plugin when the upstream array changes. Tiptap
  // does not expose a first-class "update plugin options" API, so we lean on
  // `setOptions({ extensions })` to swap the configured extension. The
  // ProseMirror plugin state is re-initialised at that point with the new
  // decoration list. This re-runs the plugin's `init` over the *current*
  // document, which is exactly what we want — stale decorations from the
  // previous payload are discarded.
  useEffect(() => {
    if (!editor) return;
    try {
      editor.setOptions({
        extensions: [
          StarterKit.configure(PLAIN_LETTER_STARTER_KIT),
          AnnotationsExtension.configure({ annotations: decorations }),
        ],
      });
    } catch {
      // setOptions is supported in modern Tiptap; ignore failures so the
      // editor remains functional even if the API surface shifts.
    }
  }, [editor, decorations, StarterKit, AnnotationsExtension]);

  if (!editor) {
    return (
      <div className="p-4 text-sm text-muted" aria-busy="true">
        Loading editor…
      </div>
    );
  }

  return (
    <EditorContent
      editor={editor}
      spellCheck={spellCheck}
      className={cn(disabled && 'opacity-60 cursor-not-allowed')}
    />
  );
}

/**
 * Annotation overlay — accessible summary list.
 *
 * The full inline highlighting happens via the ProseMirror decoration
 * plugin (`AnnotationsExtension` in `tiptap-annotations.ts`). This list
 * remains as the screen-reader fallback so AT users get the same data
 * the decorations expose visually. Wrapped in `aria-live="polite"` so
 * new feedback chunks (eg. after coach suggestions stream in) are
 * announced without interrupting the learner.
 */
function useAnnotationOverlay(annotations: WritingEditorAnnotation[]): ReactNode {
  return useMemo(() => {
    if (!annotations || annotations.length === 0) return null;
    return (
      <ul
        className="absolute bottom-0 left-0 right-0 max-h-32 overflow-y-auto bg-navy/60 dark:bg-black/60 text-white text-2xs px-3 py-2 space-y-1 backdrop-blur-sm"
        aria-label="Inline annotations"
        aria-live="polite"
        aria-atomic="false"
      >
        {annotations.map((a, idx) => (
          <li key={`${a.charStart}-${a.charEnd}-${idx}`} className="leading-snug">
            <span className="tile-label mr-1.5">{a.type}</span>
            <span>{a.note}</span>
            <span className="text-white/60 ml-2 tabular-nums">
              chars {a.charStart}-{a.charEnd}
            </span>
          </li>
        ))}
      </ul>
    );
  }, [annotations]);
}
