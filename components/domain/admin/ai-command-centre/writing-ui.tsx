'use client';

import type { ReactNode } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import type { WrRuleClass, WrWordCount } from '@/lib/api/aicc-writing';

type Tone = 'success' | 'warning' | 'danger' | 'info' | 'muted' | 'default' | 'primary' | 'secondary' | 'outline';

const RELEVANCE_TONE: Record<string, Tone> = {
  essential: 'primary',
  supporting: 'info',
  background: 'muted',
  irrelevant: 'outline',
  unlabelled: 'warning',
};

export function RelevanceChip({ value }: { value: string }) {
  return (
    <Badge variant={RELEVANCE_TONE[value] ?? 'default'} size="sm">
      {value}
    </Badge>
  );
}

const SEVERITY_TONE: Record<string, Tone> = { critical: 'danger', high: 'danger', medium: 'warning', low: 'muted' };

export function SeverityBadge({ severity }: { severity: string }) {
  return (
    <Badge variant={SEVERITY_TONE[severity] ?? 'default'} size="sm">
      {severity}
    </Badge>
  );
}

const CLASS_TONE: Record<string, Tone> = { OFFICIAL_CRITERION: 'primary', HOUSE_STYLE: 'secondary', AUTHORING_INTEGRITY: 'outline' };

const CLASS_LABEL: Record<string, string> = {
  OFFICIAL_CRITERION: 'official criterion',
  HOUSE_STYLE: 'house style',
  AUTHORING_INTEGRITY: 'authoring integrity',
};

export function RuleClassBadge({ ruleClass }: { ruleClass: WrRuleClass | string }) {
  if (!ruleClass) return null;
  return (
    <Badge variant={CLASS_TONE[ruleClass] ?? 'default'} size="sm" title={ruleClass}>
      {CLASS_LABEL[ruleClass] ?? ruleClass}
    </Badge>
  );
}

const EVIDENCE_TONE: Record<string, Tone> = { included: 'success', excluded: 'muted', missing: 'danger', not_evaluated: 'outline' };

export function EvidenceChip({ status }: { status: string }) {
  return (
    <Badge variant={EVIDENCE_TONE[status] ?? 'default'} size="sm">
      {status.replace(/_/g, ' ')}
    </Badge>
  );
}

/** The body word count against the platform band, with the convention spelled out (letter body only, whitespace tokens). */
export function WordBand({ wordCount }: { wordCount: WrWordCount }) {
  const { bodyWords, min, max, withinBand, delta } = wordCount;
  return (
    <span className="inline-flex flex-wrap items-center gap-2 text-sm">
      <Badge variant={withinBand ? 'success' : 'warning'}>
        {bodyWords} words
      </Badge>
      <span className="text-admin-fg-muted">
        target {min} to {max}
        {withinBand ? '' : delta < 0 ? `, ${Math.abs(delta)} short` : `, ${delta} over`}
      </span>
    </span>
  );
}

/** A labelled form control wrapper with a plain hint line. */
export function Field({ label, hint, className, children }: { label: string; hint?: string; className?: string; children: ReactNode }) {
  return (
    <label className={`block text-xs font-medium text-admin-fg-muted ${className ?? ''}`}>
      {label}
      <span className="mt-1 block">{children}</span>
      {hint ? <span className="mt-1 block font-normal">{hint}</span> : null}
    </label>
  );
}

export function clip(value: string | null | undefined, max: number): string {
  if (!value) return '';
  return value.length <= max ? value : `${value.slice(0, max)}...`;
}

/** Downloads a Blob as a file. */
export function saveBlob(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = fileName;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

export function newKey(): string {
  try {
    return globalThis.crypto.randomUUID().replace(/-/g, '').slice(0, 24);
  } catch {
    return `${Date.now().toString(36)}${Math.random().toString(36).slice(2, 10)}`;
  }
}
