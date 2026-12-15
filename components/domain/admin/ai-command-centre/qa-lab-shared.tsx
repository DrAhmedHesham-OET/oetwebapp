'use client';

import { useEffect, type ReactNode } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import type { QaSeverity, QaVerdict } from '@/lib/api/aicc-qa';

/** The categories a reviewer may use (mirrors AiccReviewerPrompts.Categories on the server). */
export const QA_CATEGORIES = [
  'clinical_error',
  'unsupported_clinical_fact',
  'wrong_answer_key',
  'hidden_fact_leak',
  'missing_listening_evidence',
  'source_contradiction',
  'rule_violation',
  'house_style',
  'language',
  'ambiguity',
  'weak_distractor',
  'inconsistency',
  'other',
] as const;

export const QA_SKILLS = ['writing', 'speaking', 'reading', 'listening'] as const;

const ROLE_LABELS: Record<string, string> = {
  clinical: 'R1 Clinical reviewer',
  clinical_second: 'R1b Second clinical reviewer',
  blueprint: 'R2 OET blueprint reviewer',
  language: 'R3 Language and style reviewer',
  blind_solver: 'R4 Blind solver',
  adversarial: 'R5 Adversarial reviewer',
  code_validator: 'R6 Code validator',
  audio_auditor: 'R7 Audio auditor',
  conversation_qa: 'R8 Conversation QA',
  question_only: 'R9 Question-only solver',
};

export function roleLabel(role: string): string {
  return ROLE_LABELS[role] ?? role.replace(/_/g, ' ');
}

/** A ratio from 0 to 1 as a percentage; a missing value shows 'No data', never 0. */
export function pct(value: number | null | undefined, digits = 0): string {
  if (value === null || value === undefined || Number.isNaN(value)) return 'No data';
  return `${(value * 100).toFixed(digits)}%`;
}

/** "found of planted", or a dash when there is nothing to count. */
export function ratio(found: number, total: number): string {
  return total === 0 ? 'No data' : `${found} of ${total}`;
}

const SEVERITY_TONE = { critical: 'danger', high: 'danger', medium: 'warning', low: 'muted' } as const;

export function SeverityBadge({ severity }: { severity: QaSeverity }) {
  return <Badge variant={SEVERITY_TONE[severity] ?? 'default'}>{severity}</Badge>;
}

const VERDICT: Record<QaVerdict, { label: string; tone: 'info' | 'warning' | 'success' | 'danger' }> = {
  pending: { label: 'Reviews still running', tone: 'info' },
  sample_too_small: { label: 'Sample too small', tone: 'warning' },
  meets_target: { label: 'Meets target', tone: 'success' },
  below_target: { label: 'Below target', tone: 'danger' },
};

export function VerdictBadge({ verdict }: { verdict: QaVerdict }) {
  const v = VERDICT[verdict] ?? { label: verdict, tone: 'info' as const };
  return <Badge variant={v.tone}>{v.label}</Badge>;
}

export function Stat({ label, value, hint }: { label: string; value: ReactNode; hint?: ReactNode }) {
  return (
    <div className="rounded-admin-lg border border-admin-border bg-admin-bg-surface px-3 py-2">
      <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">{label}</p>
      <p className="mt-0.5 text-lg font-semibold text-admin-fg-default">{value}</p>
      {hint ? <p className="mt-0.5 text-xs text-admin-fg-muted">{hint}</p> : null}
    </div>
  );
}

/** A labelled form field with an optional plain-language hint. */
export function Field({ label, htmlFor, hint, children }: { label: string; htmlFor: string; hint?: ReactNode; children: ReactNode }) {
  return (
    <div className="space-y-1">
      <label htmlFor={htmlFor} className="block text-xs font-medium text-admin-fg-muted">
        {label}
      </label>
      {children}
      {hint ? <p className="text-xs text-admin-fg-muted">{hint}</p> : null}
    </div>
  );
}

/** Calls `reload` every `ms` while `active` is true (a queued review finishes in the ai-worker, so the page refreshes by itself). */
export function useAutoRefresh(active: boolean, reload: () => void, ms = 15000) {
  useEffect(() => {
    if (!active) return;
    const t = setInterval(reload, ms);
    return () => clearInterval(t);
  }, [active, reload, ms]);
}

/** Today's date as yyyy-mm-dd in the browser's own calendar, shifted by `days`. */
export function dateInput(offsetDays = 0): string {
  const d = new Date();
  d.setDate(d.getDate() + offsetDays);
  const month = String(d.getMonth() + 1).padStart(2, '0');
  const day = String(d.getDate()).padStart(2, '0');
  return `${d.getFullYear()}-${month}-${day}`;
}

/** The start of a yyyy-mm-dd day (or the start of the next day when `endOfDay`) as an ISO instant. */
export function dayToIso(value: string, endOfDay = false): string {
  const d = new Date(`${value}T00:00:00`);
  if (endOfDay) d.setDate(d.getDate() + 1);
  return d.toISOString();
}
