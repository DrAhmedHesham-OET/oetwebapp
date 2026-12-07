import type { MockExamResult, MockExamTargets } from '@/lib/api/mock-exams';

const SKILLS = [
  { key: 'listening', label: 'Listening', bar: 'bg-skill-listening', target: 'targetListeningScore' },
  { key: 'reading', label: 'Reading', bar: 'bg-skill-reading', target: 'targetReadingScore' },
  { key: 'writing', label: 'Writing', bar: 'bg-skill-writing', target: 'targetWritingScore' },
  { key: 'speaking', label: 'Speaking', bar: 'bg-skill-speaking', target: 'targetSpeakingScore' },
] as const;

/** Four-skill scores (0-500) of one or more Mock results, oldest first, with the learner's own target marked. Plain divs, no animation. */
export function CandidateScoreChart({ results, targets }: { results: MockExamResult[]; targets?: MockExamTargets | null }) {
  if (results.length === 0) return null;
  return (
    <div className="space-y-4">
      {SKILLS.map((skill) => {
        const target = targets?.[skill.target] ?? null;
        return (
          <div key={skill.key}>
            <div className="flex items-baseline justify-between gap-2 text-sm">
              <span className="font-semibold text-navy">{skill.label}</span>
              {target ? <span className="text-xs text-muted tabular-nums">Your target {target}</span> : null}
            </div>
            <ul className="mt-1 space-y-1">
              {results.map((r) => {
                const { scaled, grade } = r[skill.key];
                return (
                  <li key={r.sittingId} className="flex items-center gap-2 text-xs">
                    <span className="w-24 shrink-0 truncate text-muted">{r.reference}</span>
                    <div className="relative h-3 flex-1 rounded-full bg-background-light" aria-hidden>
                      {scaled != null ? (
                        <div className={`h-3 rounded-full ${skill.bar}`} style={{ width: `${Math.min(100, Math.max(0, scaled / 5))}%` }} />
                      ) : null}
                      {target ? (
                        <div className="absolute -top-0.5 h-4 w-0.5 bg-navy" style={{ left: `${Math.min(100, target / 5)}%` }} />
                      ) : null}
                    </div>
                    <span className="w-24 shrink-0 text-right font-semibold text-navy tabular-nums">
                      {scaled != null ? `${scaled}${grade ? ` (${grade})` : ''}` : 'Not scored'}
                    </span>
                  </li>
                );
              })}
            </ul>
          </div>
        );
      })}
    </div>
  );
}
