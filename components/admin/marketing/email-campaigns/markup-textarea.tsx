'use client';

import { useId, useRef } from 'react';
import { Bold, Heading2, Italic, Link2, List } from 'lucide-react';

import { Button } from '@/components/admin/ui/button';
import { Label } from '@/components/admin/ui/label';
import { Textarea } from '@/components/admin/ui/textarea';
import { MARKUP_HELP, applyMarkup, type MarkupAction } from './shared';

const TOOLS: ReadonlyArray<{ action: MarkupAction; label: string; icon: typeof Bold }> = [
  { action: 'bold', label: 'Bold', icon: Bold },
  { action: 'italic', label: 'Italic', icon: Italic },
  { action: 'heading', label: 'Heading', icon: Heading2 },
  { action: 'bullet', label: 'Bullet', icon: List },
  { action: 'link', label: 'Link', icon: Link2 },
];

/**
 * The campaign message box. The toolbar only inserts the small safe markup around the selection; the server renders it and never
 * accepts raw HTML.
 */
export function MarkupTextarea({
  label,
  value,
  onChange,
  maxLength,
  disabled,
}: {
  label: string;
  value: string;
  onChange: (next: string) => void;
  maxLength: number;
  disabled?: boolean;
}) {
  const id = useId();
  const ref = useRef<HTMLTextAreaElement>(null);

  const run = (action: MarkupAction) => {
    const element = ref.current;
    if (!element) return;
    const edit = applyMarkup(action, value, element.selectionStart, element.selectionEnd);
    onChange(edit.text);
    // Put the cursor back after React has written the new text.
    requestAnimationFrame(() => {
      const target = ref.current;
      if (!target) return;
      target.focus();
      target.setSelectionRange(edit.start, edit.end);
    });
  };

  return (
    <div className="space-y-1.5">
      <Label htmlFor={id}>{label}</Label>
      <div className="flex flex-wrap items-center gap-1.5" role="toolbar" aria-label="Message formatting">
        {TOOLS.map(({ action, label: toolLabel, icon: Icon }) => (
          <Button
            key={action}
            type="button"
            size="sm"
            variant="secondary"
            disabled={disabled}
            onClick={() => run(action)}
            startIcon={<Icon className="h-3.5 w-3.5" />}
          >
            {toolLabel}
          </Button>
        ))}
      </div>
      <Textarea
        id={id}
        ref={ref}
        rows={12}
        maxLength={maxLength}
        value={value}
        disabled={disabled}
        onChange={(event) => onChange(event.target.value)}
        className="font-mono text-[13px]"
        placeholder={'Write your message here.\n\nA blank line starts a new paragraph.'}
        hint={`${MARKUP_HELP} ${value.length.toLocaleString('en-GB')} of ${maxLength.toLocaleString('en-GB')} characters.`}
      />
    </div>
  );
}
