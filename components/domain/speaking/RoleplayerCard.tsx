'use client';

/**
 * Speaking module rebuild (2026-06-11 spec).
 *
 * The official OET-style ROLEPLAYER (patient) card. Mirrors the candidate card
 * layout but renders the patient's background + tasks.
 *
 * ┌───────────────────────────────────────────────┐
 * │ ROLEPLAYER CARD B                     MEDICINE │
 * ├───────────────────────────────────────────────┤
 * │ SETTING    General Practice                    │
 * │ PATIENT    You are an 18-year-old …            │
 * │ TASK       • Explain your current symptoms …   │
 * └───────────────────────────────────────────────┘
 *
 * ⚠️ MISSION CRITICAL — TUTOR / ADMIN / AI ONLY ⚠️
 * The student must NEVER see this card. Do NOT import this component from any
 * route under `app/(learner)/speaking/**` that a learner can reach. It belongs only to
 * `app/expert/**`, `app/admin/**`, and previews behind admin auth. The data it
 * renders comes from the hidden `InterlocutorScript` and is never serialized to
 * learner endpoints (pinned by SpeakingExamLeakageTests).
 */
import { cn } from '@/lib/utils';

export interface RoleplayerCardData {
  professionId: string;
  setting: string;
  interlocutorRole: string;
  patientName?: string | null;
  patientAge?: string | null;
  patientBackground: string;
  patientTasks: string[];
  displayCardNumber?: number | null;
}

export interface RoleplayerCardProps {
  card: RoleplayerCardData;
  cardNumber?: number;
  /** Exam slot letter ("A" / "B"): the tutor's card is named like the candidate's, and it wins over the printed number. */
  slotLabel?: string;
  className?: string;
}

function titleCaseProfession(raw: string): string {
  if (!raw) return '';
  return raw.charAt(0).toUpperCase() + raw.slice(1);
}

export function RoleplayerCard({ card, cardNumber, slotLabel, className }: RoleplayerCardProps) {
  const number = card.displayCardNumber ?? cardNumber;
  const heading = slotLabel ? `Roleplayer Card ${slotLabel}` : `Roleplayer Card${number != null ? ` No. ${number}` : ''}`;
  const roleLabel = (card.interlocutorRole || 'Patient').toUpperCase();
  const tasks = (card.patientTasks ?? []).filter((t) => t && t.trim().length > 0);

  return (
    <article
      className={cn(
        'overflow-hidden rounded-lg border border-warning/40 bg-warning/10 text-navy shadow-sm',
        className,
      )}
      data-testid="roleplayer-card"
      aria-label="Roleplayer card (tutor only)"
    >
      <header className="flex items-center justify-between gap-3 border-b border-warning/30 bg-warning/15 px-4 py-2 text-navy">
        <h3 className="text-sm font-bold uppercase tracking-wide">{heading}</h3>
        <span className="eyebrow text-muted">
          {titleCaseProfession(card.professionId)}
        </span>
      </header>

      <div className="divide-y divide-warning/30">
        <Row label="Setting">
          <p className="text-sm">{card.setting}</p>
        </Row>

        <Row label={roleLabel}>
          {(card.patientName || card.patientAge) && (
            <p className="mb-1 text-sm font-medium text-muted">
              {[card.patientName, card.patientAge].filter(Boolean).join(', ')}
            </p>
          )}
          <p className="whitespace-pre-line text-sm leading-relaxed">{card.patientBackground}</p>
        </Row>

        {tasks.length > 0 && (
          <Row label="Task">
            <ul className="list-disc space-y-1.5 pl-4 text-sm leading-relaxed">
              {tasks.map((task, i) => (
                <li key={i}>{task}</li>
              ))}
            </ul>
          </Row>
        )}
      </div>

      <footer className="border-t border-warning/30 bg-warning/10 px-4 py-1.5 eyebrow text-warning-strong">
        Tutor or examiner only. Not shown to the candidate.
      </footer>
    </article>
  );
}

function Row({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="grid grid-cols-[88px_1fr] gap-3 px-4 py-3 sm:grid-cols-[110px_1fr]">
      <div className="eyebrow text-warning-strong">{label}</div>
      <div className="min-w-0">{children}</div>
    </div>
  );
}

export default RoleplayerCard;
