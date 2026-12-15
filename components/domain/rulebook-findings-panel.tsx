'use client';

import Link from 'next/link';
import { useMemo, useState } from 'react';
import { AlertTriangle, CheckCircle2, FileWarning, Info, ShieldAlert } from 'lucide-react';
import { Card } from '@/components/ui/card';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { InlineAlert } from '@/components/ui/alert';
import { cn } from '@/lib/utils';
import type { LintFinding, RuleSeverity } from '@/lib/rulebook';

type FilterMode = 'all' | 'critical';

export interface RulebookFindingsPanelProps {
  title: string;
  subtitle: string;
  findings: LintFinding[];
  className?: string;
  inactiveMessage?: string;
  ruleHref?: (ruleId: string) => string;
  /** Candidate-facing surfaces never show internal rule ids (Speaking spec §R3). */
  hideRuleIds?: boolean;
}

const severityBadge: Record<RuleSeverity, { label: string; variant: 'danger' | 'warning' | 'success' | 'muted'; icon: typeof ShieldAlert }> = {
  critical: { label: 'Critical', variant: 'danger', icon: ShieldAlert },
  major: { label: 'Major', variant: 'warning', icon: AlertTriangle },
  minor: { label: 'Minor', variant: 'muted', icon: FileWarning },
  info: { label: 'Info', variant: 'muted', icon: Info },
};

function normalizeSeverity(value: unknown): RuleSeverity {
  if (typeof value === 'number') {
    return (['critical', 'major', 'minor', 'info'] as const)[value] ?? 'info';
  }

  if (typeof value === 'string') {
    const normalized = value.trim().toLowerCase();
    if (normalized === 'critical' || normalized === 'major' || normalized === 'minor' || normalized === 'info') {
      return normalized;
    }
  }

  return 'info';
}

export function RulebookFindingsPanel({
  title,
  subtitle,
  findings,
  className,
  inactiveMessage,
  ruleHref,
  hideRuleIds = false,
}: RulebookFindingsPanelProps) {
  const [filter, setFilter] = useState<FilterMode>('all');

  const normalizedFindings = useMemo(
    () => findings.map((finding) => ({ ...finding, severity: normalizeSeverity(finding.severity) })),
    [findings],
  );

  const counts = useMemo(() => ({
    critical: normalizedFindings.filter((f) => f.severity === 'critical').length,
    major: normalizedFindings.filter((f) => f.severity === 'major').length,
    minor: normalizedFindings.filter((f) => f.severity === 'minor').length,
    info: normalizedFindings.filter((f) => f.severity === 'info').length,
  }), [normalizedFindings]);

  const visible = useMemo(
    () => (filter === 'critical' ? normalizedFindings.filter((f) => f.severity === 'critical') : normalizedFindings),
    [filter, normalizedFindings],
  );

  return (
    <Card className={cn('border-border bg-surface p-4', className)}>
      <div className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
        <div>
          <div className="flex items-center gap-2">
            <ShieldAlert className="h-4 w-4 text-primary" aria-hidden="true" />
            <h3 className="eyebrow text-navy">{title}</h3>
          </div>
          <p className="mt-2 text-sm leading-6 text-muted">{subtitle}</p>
        </div>

        <div className="flex items-center gap-2">
          <Button
            type="button"
            size="sm"
            variant={filter === 'all' ? 'primary' : 'outline'}
            onClick={() => setFilter('all')}
          >
            All ({findings.length})
          </Button>
          <Button
            type="button"
            size="sm"
            variant={filter === 'critical' ? 'primary' : 'outline'}
            onClick={() => setFilter('critical')}
          >
            Critical ({counts.critical})
          </Button>
        </div>
      </div>

      <div className="mt-4 flex flex-wrap gap-2">
        <Badge variant={counts.critical > 0 ? 'danger' : 'success'} size="sm">Critical {counts.critical}</Badge>
        <Badge variant={counts.major > 0 ? 'warning' : 'muted'} size="sm">Major {counts.major}</Badge>
        <Badge variant="muted" size="sm">Minor {counts.minor}</Badge>
        <Badge variant="muted" size="sm">Info {counts.info}</Badge>
      </div>

      {inactiveMessage ? (
        <div className="mt-4">
          <InlineAlert variant="info">{inactiveMessage}</InlineAlert>
        </div>
      ) : findings.length === 0 ? (
        <div className="mt-4 rounded-2xl border border-success/20 bg-success/10 p-4">
          <div className="flex items-start gap-3">
            <CheckCircle2 className="mt-0.5 h-5 w-5 shrink-0 text-success-strong" />
            <div>
              <p className="text-sm font-bold text-success-strong">No rulebook issues detected</p>
              <p className="mt-1 text-sm leading-6 text-success-strong">
                This draft currently respects the active rules that the engine can check automatically.
              </p>
            </div>
          </div>
        </div>
      ) : (
        <div className="mt-4 max-h-[24rem] space-y-3 overflow-auto pr-1">
          {visible.map((finding) => {
            const severity = severityBadge[finding.severity];
            const Icon = severity.icon;

            const ruleLabel = hideRuleIds ? null : ruleHref ? (
              <Link
                href={ruleHref(finding.ruleId)}
                className="text-xs font-black uppercase tracking-widest text-primary underline-offset-4 hover:underline"
              >
                {finding.ruleId}
              </Link>
            ) : (
              <span className="eyebrow text-primary">{finding.ruleId}</span>
            );

            return (
              <div key={`${finding.ruleId}-${finding.message}-${finding.quote ?? ''}`} className="rounded-2xl border border-border bg-background-light p-4">
                <div className="flex items-start gap-3">
                  <Icon className="mt-0.5 h-5 w-5 shrink-0 text-primary" />
                  <div className="min-w-0 flex-1">
                    <div className="flex flex-wrap items-center gap-2">
                      {ruleLabel}
                      <Badge variant={severity.variant} size="sm">{severity.label}</Badge>
                    </div>
                    <p className="mt-2 text-sm font-medium leading-6 text-navy">{finding.message}</p>
                    {finding.quote ? (
                      <div className="mt-3 rounded-xl border border-border bg-surface px-3 py-2 text-sm text-muted">
                        “{finding.quote}”
                      </div>
                    ) : null}
                    {finding.fixSuggestion ? (
                      <p className="mt-3 text-sm leading-6 text-muted">
                        <span className="font-bold text-navy">Suggested fix:</span> {finding.fixSuggestion}
                      </p>
                    ) : null}
                  </div>
                </div>
              </div>
            );
          })}
        </div>
      )}
    </Card>
  );
}
