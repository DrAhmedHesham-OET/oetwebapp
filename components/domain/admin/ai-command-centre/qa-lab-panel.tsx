'use client';

import { useState } from 'react';
import dynamic from 'next/dynamic';
import Link from 'next/link';
import { RefreshCw, ShieldCheck } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccQaApi, type QaOverview, type QaTrendPoint } from '@/lib/api/aicc-qa';
import type { AccSelfCheckReport } from '@/lib/api/ai-command-centre';
import { Notice, errorText, formatTime, tableClass, tdClass, thClass, useAccData, usd } from './shared';
import { Stat, VerdictBadge, pct, ratio, useAutoRefresh } from './qa-lab-shared';

const loading = () => <p className="text-sm text-admin-fg-muted">Loading...</p>;
const Cases = dynamic(() => import('./qa-lab-cases'), { loading });
const Evaluations = dynamic(() => import('./qa-lab-evaluations'), { loading });
const Regressions = dynamic(() => import('./qa-lab-regressions'), { loading });
const Incidents = dynamic(() => import('./qa-lab-incidents'), { loading });
const Disagreements = dynamic(() => import('./qa-lab-disagreements'), { loading });
const Sampling = dynamic(() => import('./qa-lab-sampling'), { loading });

const SECTIONS = [
  { id: 'overview', label: 'Overview' },
  { id: 'cases', label: 'Golden cases' },
  { id: 'evaluations', label: 'Evaluations' },
  { id: 'regressions', label: 'Regression cases' },
  { id: 'incidents', label: 'Escapes' },
  { id: 'disagreements', label: 'Disagreements' },
  { id: 'sampling', label: 'Human sampling' },
] as const;

type SectionId = (typeof SECTIONS)[number]['id'];

function TrendTable({ rows, title, description }: { rows: QaTrendPoint[]; title: string; description: string }) {
  return (
    <Card>
      <CardHeader>
        <CardTitle>{title}</CardTitle>
        <CardDescription>{description}</CardDescription>
      </CardHeader>
      <CardContent className="overflow-x-auto">
        {rows.length === 0 ? (
          <p className="text-sm text-admin-fg-muted">No finished evaluation yet.</p>
        ) : (
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Run</th>
                <th className={thClass}>Profile and bundle</th>
                <th className={thClass}>Critical or high found</th>
                <th className={thClass}>Clean cases wrongly blocked</th>
                <th className={thClass}>Canaries found</th>
                <th className={thClass}>By model</th>
                <th className={thClass}>Cost</th>
                <th className={thClass}>Verdict</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((t) => (
                <tr key={t.evaluationId}>
                  <td className={tdClass}>
                    {t.name}
                    <span className="block text-xs text-admin-fg-muted">{formatTime(t.createdAt)}</span>
                  </td>
                  <td className={tdClass}>
                    {t.profile}
                    <span className="block text-xs text-admin-fg-muted">{t.bundles.length > 0 ? t.bundles.join(', ') : 'no bundle recorded'}</span>
                  </td>
                  <td className={tdClass}>
                    {ratio(t.detected, t.plantedCriticalHigh)}
                    <span className="block text-xs text-admin-fg-muted">{pct(t.sensitivity)}</span>
                  </td>
                  <td className={tdClass}>
                    {ratio(t.falseAlarms, t.cleanCases)}
                    <span className="block text-xs text-admin-fg-muted">{pct(t.falseAlarmRate)}</span>
                  </td>
                  <td className={tdClass}>{ratio(t.canaryDetected, t.canaryDefects)}</td>
                  <td className={tdClass}>
                    {t.models.length === 0 ? (
                      '-'
                    ) : (
                      <ul className="space-y-0.5 text-xs">
                        {t.models.map((m) => (
                          <li key={m.key}>
                            {m.key}: {pct(m.sensitivity)} ({ratio(m.detected, m.plantedCriticalHigh)})
                          </li>
                        ))}
                      </ul>
                    )}
                  </td>
                  <td className={tdClass}>{t.finished === 0 ? '-' : usd(t.costUsd)}</td>
                  <td className={tdClass}>
                    <VerdictBadge verdict={t.verdict} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </CardContent>
    </Card>
  );
}

function Overview({ goTo }: { goTo: (id: SectionId) => void }) {
  const overview = useAccData<QaOverview>(() => aiccQaApi.overview());
  const o = overview.data;
  const anyPending = (o?.trend ?? []).some((t) => t.pending > 0);
  useAutoRefresh(anyPending, overview.reload);
  const [selfCheck, setSelfCheck] = useState<AccSelfCheckReport | null>(null);
  const [checkError, setCheckError] = useState<string | null>(null);
  const [checking, setChecking] = useState(false);

  async function runSelfCheck() {
    setChecking(true);
    setCheckError(null);
    try {
      setSelfCheck(await aiccQaApi.selfCheck());
    } catch (e) {
      setCheckError(errorText(e));
    } finally {
      setChecking(false);
    }
  }

  return (
    <div className="space-y-4">
      {overview.error ? <Notice tone="error">{overview.error}</Notice> : null}
      {o ? (
        <>
          <Card>
            <CardHeader>
              <CardTitle>What the QA Lab measures</CardTitle>
              <CardDescription>
                Whether the independent reviewers really find planted errors (and do not cry wolf on clean content), by role and by model, with their cost and latency. A planted-error
                test measures sensitivity; it does not certify that content is 100% correct, so the human sampling policy still applies. Switches and providers are set on the{' '}
                <Link className="underline" href="/admin/settings/tunables">
                  Tunables page
                </Link>
                .
              </CardDescription>
            </CardHeader>
            <CardContent className="space-y-3 text-sm">
              <div className="flex flex-wrap gap-2">
                <Badge variant={o.reviewEnabled ? 'success' : 'warning'}>{o.reviewEnabled ? 'model reviews ON' : 'model reviews OFF'}</Badge>
                <Badge variant={o.allowedProviders.length > 0 ? 'info' : 'warning'}>providers: {o.allowedProviders.length > 0 ? o.allowedProviders.join(', ') : 'none allowed yet'}</Badge>
                <Badge variant={o.writingPaidCallsAllowed ? 'info' : 'muted'}>Writing paid calls {o.writingPaidCallsAllowed ? 'allowed' : 'off ($0 rule)'}</Badge>
                <Badge variant="muted">
                  spent today {usd(o.spentTodayUsd)}
                  {o.dailyCapUsd > 0 ? ` of ${usd(o.dailyCapUsd)}` : ' (no daily limit)'}
                </Badge>
              </div>
              <div className="grid gap-2 sm:grid-cols-3 lg:grid-cols-5">
                <Stat label="Golden cases" value={o.goldenCases} hint={`${o.plantedCases} planted, ${o.cleanCases} clean, ${o.canaryCases} canary; ${o.archivedCases} archived`} />
                <Stat label="Regression cases" value={o.regressionCases} hint="Permanent tests from misses" />
                <Stat label="Evaluation runs" value={o.evaluationRuns} />
                <Stat label="Release incidents" value={o.incidentsConfirmed} hint={`confirmed; ${o.incidentsReported} reported, not yet decided`} />
                <Stat label="Waiting for a human" value={o.samplingItemsPending} hint="Sampled or flagged versions" />
              </div>
              <div className="flex flex-wrap gap-2">
                <Button variant="outline" size="sm" onClick={() => goTo('cases')}>
                  Add golden cases
                </Button>
                <Button variant="outline" size="sm" onClick={() => goTo('evaluations')}>
                  Run an evaluation
                </Button>
                <Button variant="outline" size="sm" onClick={() => goTo('sampling')}>
                  Human sampling
                </Button>
                <Button variant="ghost" size="sm" disabled={overview.loading} onClick={overview.reload}>
                  <RefreshCw className="h-4 w-4" aria-hidden="true" />
                  Refresh
                </Button>
              </div>
              <div className="rounded-admin-lg border border-admin-border p-3 text-xs text-admin-fg-muted">
                <p>
                  Targets (spec AT-W3, set on the Tunables page): at least {o.targets.sensitivityTargetPct}% of planted critical or high errors found and at most {o.targets.maxFalseAlarmPct}% of
                  clean cases wrongly blocked, judged only with at least {o.targets.minPlantedSample} planted critical or high defects and {o.targets.minCleanSample} clean cases. With a smaller
                  sample the lab shows the numbers and says &quot;sample too small&quot;.
                </p>
                <details className="mt-2">
                  <summary className="cursor-pointer font-medium">How a finding is matched to a planted defect</summary>
                  <p className="mt-1">{o.matchingRule}</p>
                </details>
              </div>
            </CardContent>
          </Card>

          <TrendTable rows={o.lastPerProfile} title="Latest evaluation per review profile" description="The most recent run with finished reviews for each profile (light, standard, deep)." />
          <TrendTable rows={o.trend} title="Sensitivity trend" description="The most recent evaluations, newest first. A drop in a canary or model figure is the early sign of reviewer drift." />
        </>
      ) : null}
      {overview.loading && !o ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}

      <Card>
        <CardHeader>
          <CardTitle>Self-check of the lab&apos;s measurement rules</CardTitle>
          <CardDescription>
            Runs invented fixtures through the real matching, scoring, target and sampling functions on the server: that a finding is matched to the right planted defect, that a sample
            that is too small never claims a pass, and that the human sample re-derives exactly. Nothing is stored and no AI is called.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          <Button variant="outline" size="sm" disabled={checking} onClick={() => void runSelfCheck()}>
            <ShieldCheck className="h-4 w-4" aria-hidden="true" />
            Run self-check
          </Button>
          {checkError ? <Notice tone="error">{checkError}</Notice> : null}
          {selfCheck ? (
            <div className="space-y-2">
              <p className="text-admin-fg-muted">
                Ran {formatTime(selfCheck.ranAt)}: <strong>{selfCheck.passed}</strong> of {selfCheck.total} passed{selfCheck.failed > 0 ? `, ${selfCheck.failed} FAILED` : ''}.
              </p>
              <ul className="space-y-1">
                {selfCheck.cases.map((c) => (
                  <li key={`${c.group}-${c.name}`} className="flex flex-wrap items-start gap-2">
                    {c.ok ? <Badge variant="success">Pass</Badge> : <Badge variant="danger">Fail</Badge>}
                    <span className="min-w-0 flex-1">
                      {c.group}: {c.name} <span className="text-admin-fg-muted">({c.detail})</span>
                    </span>
                  </li>
                ))}
              </ul>
            </div>
          ) : null}
        </CardContent>
      </Card>
    </div>
  );
}

/**
 * QA Lab (owner specification v2.1 sections 05 and 13): measure how well the independent reviewers find planted errors, keep misses as permanent regression cases, track
 * problems found after release back to the reviewers that missed them, mine recurring disagreements, and sample passed content for a human. It calls no provider itself:
 * an evaluation queues reviews through the review engine, under the usual switches and daily dollar limit.
 */
export default function QaLabPanel() {
  const [section, setSection] = useState<SectionId>('overview');

  return (
    <div className="space-y-4">
      <div role="tablist" aria-label="QA Lab sections" className="flex flex-wrap gap-1 border-b border-admin-border pb-2">
        {SECTIONS.map((s) => (
          <Button
            key={s.id}
            role="tab"
            id={`qa-tab-${s.id}`}
            aria-selected={section === s.id}
            aria-controls={`qa-panel-${s.id}`}
            variant={section === s.id ? 'primary' : 'ghost'}
            size="sm"
            onClick={() => setSection(s.id)}
          >
            {s.label}
          </Button>
        ))}
      </div>
      <div role="tabpanel" id={`qa-panel-${section}`} aria-labelledby={`qa-tab-${section}`}>
        {section === 'overview' ? <Overview goTo={setSection} /> : null}
        {section === 'cases' ? <Cases /> : null}
        {section === 'evaluations' ? <Evaluations /> : null}
        {section === 'regressions' ? <Regressions /> : null}
        {section === 'incidents' ? <Incidents /> : null}
        {section === 'disagreements' ? <Disagreements /> : null}
        {section === 'sampling' ? <Sampling /> : null}
      </div>
    </div>
  );
}
