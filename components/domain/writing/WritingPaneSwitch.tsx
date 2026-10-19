'use client';

import { cn } from '@/lib/utils';
import { triggerImpactHaptic } from '@/lib/mobile/haptics';

export type WritingPane = 'notes' | 'letter';

interface WritingPaneSwitchProps {
  value: WritingPane;
  onChange: (pane: WritingPane) => void;
  notesLabel: string;
  letterLabel: string;
  className?: string;
}

/**
 * Phone-only switch between the case notes and the letter editor.
 *
 * On a phone the two panels used to stack, so the editor sat below a ~3000px case-notes PDF. Both panels stay
 * mounted (the page only hides the inactive one with `max-lg:hidden`), so the draft, autosave and timers are
 * untouched; this only controls what is visible. Hidden from `lg` up, where the panels sit side by side.
 */
export function WritingPaneSwitch({ value, onChange, notesLabel, letterLabel, className }: WritingPaneSwitchProps) {
  const options: Array<{ id: WritingPane; label: string }> = [
    { id: 'notes', label: notesLabel },
    { id: 'letter', label: letterLabel },
  ];

  return (
    <div
      role="tablist"
      aria-label={`${notesLabel} / ${letterLabel}`}
      className={cn(
        'sticky top-0 z-20 flex gap-1 rounded-2xl border border-border bg-surface/95 p-1 shadow-sm backdrop-blur lg:hidden',
        className,
      )}
    >
      {options.map((option) => {
        const selected = value === option.id;
        return (
          <button
            key={option.id}
            type="button"
            role="tab"
            aria-selected={selected}
            aria-controls={`writing-pane-${option.id}`}
            onClick={() => {
              if (!selected) void triggerImpactHaptic('LIGHT');
              onChange(option.id);
            }}
            className={cn(
              'min-h-11 flex-1 rounded-xl px-3 text-sm font-bold transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary',
              selected ? 'bg-primary text-white shadow-sm' : 'text-muted hover:bg-background-light hover:text-navy',
            )}
          >
            {option.label}
          </button>
        );
      })}
    </div>
  );
}
