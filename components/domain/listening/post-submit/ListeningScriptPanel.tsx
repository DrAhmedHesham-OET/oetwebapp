'use client';

import { SelectionToVocab } from '@/components/domain/vocabulary';
import { ListeningQuestionPaperViewer } from '@/components/domain/listening/ListeningQuestionPaperViewer';
import type { ListeningScriptAccessDto } from '@/lib/listening-api';
import { cn } from '@/lib/utils';

const TAB_LABEL: Record<string, string> = {
  A1: 'A1',
  A2: 'A2',
  A: 'Part A',
  B: 'B',
  C1: 'C1',
  C2: 'C2',
  C: 'Part C',
};

interface ListeningScriptPanelProps {
  access: ListeningScriptAccessDto;
  attemptId: string;
  /** Section code currently shown (A1, A2, A, B, C1, C2, C). Falls back to the first section. */
  activeCode: string | null;
  onActiveCodeChange: (code: string) => void;
}

/**
 * The complete script of what the learner submitted, as readable text, directly under the "Show Script" control.
 * Sections (A1, A2, B, C1, C2) are tabs; only sections the learner is allowed to read are ever sent by the server.
 * When a full exam has no verified text the original script PDF is shown instead (never for a separate part, because
 * the whole-paper PDF would expose parts the learner did not sit).
 */
export function ListeningScriptPanel({
  access,
  attemptId,
  activeCode,
  onActiveCodeChange,
}: ListeningScriptPanelProps) {
  if (access.source === 'pdf' && access.pdfUrl) {
    return (
      <div id="listening-script-panel" className="space-y-3">
        <p className="text-sm leading-6 text-muted">Showing the original script PDF for this paper.</p>
        <ListeningQuestionPaperViewer url={access.pdfUrl} partLabel="Audio Script" />
      </div>
    );
  }

  const sections = access.sections;
  const active = sections.find((section) => section.code === activeCode) ?? sections[0] ?? null;
  if (!active) return null;

  return (
    <div id="listening-script-panel" className="space-y-4">
      {sections.length > 1 ? (
        <div role="tablist" aria-label="Script sections" className="flex flex-wrap gap-2">
          {sections.map((section) => {
            const selected = section.code === active.code;
            return (
              <button
                key={section.code}
                type="button"
                role="tab"
                aria-selected={selected}
                onClick={() => onActiveCodeChange(section.code)}
                className={cn(
                  'min-h-11 rounded-control px-3 py-2 text-sm font-semibold focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2',
                  selected
                    ? 'bg-primary text-white dark:bg-primary-700'
                    : 'hover-primary bg-background-light text-navy',
                )}
              >
                {TAB_LABEL[section.code] ?? section.code}
              </button>
            );
          })}
        </div>
      ) : null}

      {access.missingParts.length > 0 && access.message ? (
        <p className="rounded-xl border border-warning/30 bg-warning/10 px-3 py-2 text-sm text-warning-strong">
          {access.message} (Part {access.missingParts.join(', Part ')})
        </p>
      ) : null}

      <SelectionToVocab source="listening" sourceRefPrefix={`listening:script:${attemptId}:${active.code}`}>
        <div role="tabpanel" aria-label={active.title} className="space-y-3 text-[0.95rem] leading-7 text-navy">
          <h3 className="text-base font-black text-navy">{active.title}</h3>
          {active.lines.map((line, index) => {
            if (line.kind === 'heading') {
              return (
                <h4 key={index} className="pt-3 text-sm font-black uppercase tracking-wide text-primary">
                  {line.text}
                </h4>
              );
            }
            if (line.kind === 'cue') {
              return (
                <p key={index} className="text-xs italic text-muted">
                  {line.text}
                </p>
              );
            }
            const previous = index > 0 ? active.lines[index - 1] : null;
            const showSpeaker =
              Boolean(line.speaker) && !(previous && previous.kind === 'turn' && previous.speaker === line.speaker);
            return (
              <p key={index} className="break-words">
                {showSpeaker ? <span className="me-2 font-bold text-primary">{line.speaker}:</span> : null}
                {line.text}
              </p>
            );
          })}
        </div>
      </SelectionToVocab>
      <p className="text-xs leading-5 text-muted">Select any word to look it up.</p>
    </div>
  );
}
