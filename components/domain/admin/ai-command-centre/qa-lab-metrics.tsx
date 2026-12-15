'use client';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import type { QaGroupMetrics, QaMetrics, QaMissedDefect, QaThresholds } from '@/lib/api/aicc-qa';
import { tableClass, tdClass, thClass, usd } from './shared';
import { SeverityBadge, Stat, VerdictBadge, pct, ratio, roleLabel } from './qa-lab-shared';

function GroupTable({ title, rows, labelOf }: { title: string; rows: QaGroupMetrics[]; labelOf: (row: QaGroupMetrics) => string }) {
  if (rows.length === 0) return null;
  return (
    <div className="space-y-1">
      <h4 className="text-sm font-medium">{title}</h4>
      <div className="overflow-x-auto">
        <table className={tableClass}>
          <thead>
            <tr>
              <th className={thClass}>{title.startsWith('By role') ? 'Role' : 'Provider / model'}</th>
              <th className={thClass}>Cases</th>
              <th className={thClass}>Critical or high found</th>
              <th className={thClass}>Sensitivity</th>
              <th className={thClass}>Clean cases blocked</th>
              <th className={thClass}>Calls</th>
              <th className={thClass}>Cost</th>
              <th className={thClass}>Average latency</th>
              <th className={thClass}>Failed calls</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={row.key}>
                <td className={tdClass}>{labelOf(row)}</td>
                <td className={tdClass}>{row.casesParticipated}</td>
                <td className={tdClass}>{ratio(row.detected, row.plantedCriticalHigh)}</td>
                <td className={tdClass}>{pct(row.sensitivity)}</td>
                <td className={tdClass}>{ratio(row.falseAlarms, row.cleanCases)}</td>
                <td className={tdClass}>{row.calls}</td>
                <td className={tdClass}>{row.calls === 0 ? 'No data' : usd(row.costUsd)}</td>
                <td className={tdClass}>{row.calls === 0 ? 'No data' : `${Math.round(row.averageLatencyMs / 100) / 10} s`}</td>
                <td className={tdClass}>{row.failedCalls}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}

/**
 * The live numbers of one evaluation, exactly as the server computed them from the finished reviews. A pass or fail appears only when the sample is large
 * enough; otherwise the verdict says "sample too small" and the numbers stand on their own.
 */
export default function QaMetricsView({
  metrics,
  targets,
  matchingRule,
  onConvert,
  busy,
}: {
  metrics: QaMetrics;
  targets?: QaThresholds;
  matchingRule: string;
  /** Called for a missed defect of a golden case ("Convert to regression case"). Omit to hide the button. */
  onConvert?: (missed: QaMissedDefect) => void;
  busy?: boolean;
}) {
  const m = metrics;
  const target = m.target;
  const sensTarget = targets?.sensitivityTargetPct;
  return (
    <div className="space-y-4 text-sm">
      <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
        <div className="flex flex-wrap items-center gap-2">
          <VerdictBadge verdict={target.verdict} />
          <span className="text-xs text-admin-fg-muted">
            {m.finished} of {m.entries} entries finished{m.pending > 0 ? `, ${m.pending} running` : ''}
            {m.notStarted > 0 ? `, ${m.notStarted} did not start` : ''}
          </span>
        </div>
        <ul className="list-disc space-y-1 pl-5 text-xs text-admin-fg-muted">
          {target.notes.map((note) => (
            <li key={note}>{note}</li>
          ))}
        </ul>
      </div>

      <div className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
        <Stat
          label="Critical or high errors found"
          value={ratio(m.plantedCriticalHighDetected, m.plantedCriticalHigh)}
          hint={`${pct(m.sensitivity)} found${sensTarget ? `, target ${sensTarget}% with at least ${targets?.minPlantedSample} planted` : ''}`}
        />
        <Stat
          label="Clean cases wrongly blocked"
          value={ratio(m.falseAlarms, m.cleanCases)}
          hint={`${pct(m.falseAlarmRate)}${m.falseAlarms > 0 ? `: ${m.falseAlarmsFromFindings} by a finding, ${m.falseAlarmsFromIncompleteReview} by an incomplete review` : ''}`}
        />
        <Stat
          label="Machine-checkable defects caught by the validators"
          value={ratio(m.machineCheckableCaught, m.machineCheckable)}
          hint={m.machineCheckable === 0 ? 'None planted in this run' : target.machineCheckableOk ? 'All caught' : 'Some escaped the code validators'}
        />
        <Stat label="Other planted defects found" value={ratio(m.otherPlantedDetected, m.otherPlanted)} hint="Medium and low: not part of the target" />
        <Stat
          label="Canary defects found"
          value={ratio(m.canaryDetected, m.canaryCriticalHighDefects)}
          hint="Planted canaries kept to watch for drift"
        />
        <Stat label="Provider calls" value={m.totalCalls} hint={`${m.failedCalls} failed`} />
        <Stat label="Cost (ledger)" value={m.totalCalls === 0 ? 'No data' : usd(m.totalCostUsd)} hint="The provider's own charge when reported, else the platform's estimate" />
        <Stat
          label="Average latency"
          value={m.totalCalls === 0 ? 'No data' : `${Math.round(m.averageLatencyMs / 100) / 10} s`}
          hint="Per reviewer call"
        />
      </div>

      <GroupTable title="By role" rows={m.byRole} labelOf={(row) => row.label ?? roleLabel(row.key)} />
      <GroupTable title="By provider and model" rows={m.byModel} labelOf={(row) => row.key} />

      {m.missed.length > 0 ? (
        <div className="space-y-1">
          <h4 className="text-sm font-medium">Missed defects ({m.missed.length})</h4>
          <p className="text-xs text-admin-fg-muted">
            A missed defect of a golden case can become a permanent regression case, stored with the reviewer set that missed it.
          </p>
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Case</th>
                  <th className={thClass}>Defect</th>
                  <th className={thClass}>Severity</th>
                  <th className={thClass}>Reviewed by</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {m.missed.map((x) => (
                  <tr key={`${x.caseKind}:${x.caseId}:${x.variant}:${x.defectId}`}>
                    <td className={tdClass}>
                      {x.caseName}
                      {x.caseKind === 'regression' ? <Badge variant="outline" className="ml-2">regression</Badge> : null}
                    </td>
                    <td className={tdClass}>
                      {x.description}
                      <span className="block text-xs text-admin-fg-muted">
                        {x.category.replace(/_/g, ' ')}
                        {x.anchor ? ` at ${x.anchor}` : ''}
                        {x.machineCheckable ? ', machine-checkable' : ''}
                      </span>
                    </td>
                    <td className={tdClass}>
                      <SeverityBadge severity={x.severity} />
                    </td>
                    <td className={tdClass}>{x.reviewedByRoles.map(roleLabel).join(', ') || 'None'}</td>
                    <td className={tdClass}>
                      {onConvert && x.caseKind === 'golden' ? (
                        <Button variant="outline" size="sm" disabled={busy} onClick={() => onConvert(x)}>
                          Convert to regression case
                        </Button>
                      ) : null}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      ) : null}

      {m.regressionDefects > 0 || m.regressionCorrectedCases > 0 ? (
        <div className="space-y-1">
          <h4 className="text-sm font-medium">Regression cases in this run</h4>
          <p className="text-xs text-admin-fg-muted">
            Regression cases are scored apart from the acceptance sample. The fixture must reproduce the defect (found again); the corrected version must pass.
          </p>
          <div className="grid gap-2 sm:grid-cols-2">
            <Stat label="Defect found again in the fixture" value={ratio(m.regressionDetected, m.regressionDefects)} />
            <Stat label="Corrected versions wrongly flagged" value={ratio(m.regressionCorrectedFlagged, m.regressionCorrectedCases)} />
          </div>
        </div>
      ) : null}

      <details className="rounded-admin-lg border border-admin-border p-3">
        <summary className="cursor-pointer text-xs font-medium">How a finding is matched to a planted defect</summary>
        <p className="mt-2 text-xs text-admin-fg-muted">{matchingRule}</p>
      </details>
    </div>
  );
}
