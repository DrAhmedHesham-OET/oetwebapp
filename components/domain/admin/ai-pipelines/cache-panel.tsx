'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { Database } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Card, CardContent } from '@/components/admin/ui/card';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { InfoTip } from './info-tip';
import { DASH, errorText, fmtCount, fmtPercent, fmtUsd } from '@/components/domain/admin/writing-paper/format';
import {
  fetchCacheReport,
  type AiMonitoringWindow,
  type CacheEffectivenessLine,
  type CacheEffectivenessReport,
} from '@/lib/api/ai-reports';

const th = 'px-3 py-2 text-end';
const td = 'px-3 py-2 text-end tabular-nums';

function RouteBadge({ attribution }: { attribution: CacheEffectivenessLine['attribution'] }) {
  if (attribution === 'paid_api') return <Badge variant="success" intensity="tinted" size="sm">paid API</Badge>;
  if (attribution === 'subscription') return <Badge variant="default" intensity="tinted" size="sm">not attributable</Badge>;
  return <Badge variant="default" intensity="tinted" size="sm">other route</Badge>;
}

function PromptCacheTable({ lines }: { lines: CacheEffectivenessLine[] }) {
  return (
    <div className="overflow-x-auto">
      <table className="w-full text-sm">
        <caption className="sr-only">Prompt cache by feature and route</caption>
        <thead>
          <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
            <th scope="col" className="px-3 py-2 text-start">Feature and route</th>
            <th scope="col" className={th}>Calls</th>
            <th scope="col" className={th}>Input tokens</th>
            <th scope="col" className={th}>Cache hit ratio</th>
            <th scope="col" className={th}>Est. net saving</th>
            <th scope="col" className={th}>Prompt starts</th>
            <th scope="col" className="px-3 py-2 text-start">Check</th>
          </tr>
        </thead>
        <tbody>
          {lines.length === 0 ? (
            <tr>
              <td colSpan={7} className="px-3 py-3 text-admin-fg-muted">
                No cache activity yet. A row appears once a call on the paid Anthropic API reports cache tokens, or a subscription
                route reports them.
              </td>
            </tr>
          ) : lines.map((l) => (
            <tr key={`${l.featureCode}:${l.providerId}:${l.model ?? ''}`} className="border-t border-admin-border align-top">
              <th scope="row" className="px-3 py-2 text-start font-medium text-admin-fg-strong">
                <span className="font-mono text-xs">{l.featureCode}</span>{' '}
                <RouteBadge attribution={l.attribution} />
                <span className="block font-mono text-2xs font-normal text-admin-fg-muted">
                  {l.providerId} / {l.model ?? DASH}
                </span>
              </th>
              <td className={td}>{fmtCount(l.calls)}</td>
              <td className={td}>
                {fmtCount(l.uncachedInputTokens)} <span className="text-2xs text-admin-fg-muted">uncached</span>
                <span className="block text-2xs text-admin-fg-muted">
                  {fmtCount(l.cacheWriteTokens)} written · {fmtCount(l.cacheReadTokens)} read
                </span>
              </td>
              <td className={td}>{fmtPercent(l.hitRatioPct)}</td>
              <td className={`${td} ${l.netSavingUsd !== null && l.netSavingUsd < 0 ? 'text-danger-strong' : ''}`}>
                {fmtUsd(l.netSavingUsd)}
              </td>
              <td className={td}>
                {fmtCount(l.distinctPrefixes)}
                <span className="block text-2xs text-admin-fg-muted">
                  {l.callsPerPrefixPer5Min === null ? DASH : l.callsPerPrefixPer5Min.toFixed(1)} calls per start / 5 min
                </span>
              </td>
              <td className="px-3 py-2 text-start text-xs">
                {l.writesWithoutReads ? (
                  <Badge variant="warning" intensity="tinted" size="sm">Written, never read</Badge>
                ) : null}
                {l.note ? <span className="block max-w-xs text-2xs text-admin-fg-muted">{l.note}</span> : null}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function ReportBody({ r, busy }: { r: CacheEffectivenessReport; busy: boolean }) {
  const t = r.totals;
  const inputTotal = t.uncachedInputTokens + t.cacheWriteTokens + t.cacheReadTokens;
  const repeatedFeatures = r.features.filter((f) => f.repeatedCalls > 0 || f.paidApiCalls > 0);
  const hiddenFeatures = r.features.length - repeatedFeatures.length;

  if (r.features.length === 0 && r.lines.length === 0 && r.resultCache.length === 0) {
    return (
      <EmptyState
        size="sm"
        illustration={<Database />}
        title="No cache activity yet"
        description="No successful AI calls and no served stored results in this window. Figures appear after the next call on the paid Anthropic API or the next stored answer served again."
      />
    );
  }

  return (
    <div className="space-y-8" aria-busy={busy || undefined}>
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
        <KpiTile
          size="sm"
          label="Cache hit ratio (paid API)"
          value={fmtPercent(t.hitRatioPct)}
          hint={`${fmtCount(t.cacheReadTokens)} of ${fmtCount(inputTotal)} input tokens were read back from the cache`}
        />
        <KpiTile
          size="sm"
          tone={t.netSavingUsd < 0 ? 'danger' : 'success'}
          label="Estimated net saving"
          value={fmtUsd(t.netSavingUsd)}
          hint="Cache reads saved, minus the extra price of writing to the cache. List prices, estimate, not a charge."
        />
        <KpiTile
          size="sm"
          tone={t.writesWithoutReadsLines > 0 ? 'warning' : 'default'}
          label="Written, never read"
          value={fmtCount(t.writesWithoutReadsLines)}
          hint="Paid-API routes that stored prompt text in the cache and never read it back in this window"
        />
        <KpiTile
          size="sm"
          label="Repeated identical requests"
          value={fmtPercent(t.repeatedSharePct)}
          hint={`${fmtCount(t.repeatedCalls)} of ${fmtCount(t.hashedCalls)} calls repeated an earlier identical request`}
        />
        <KpiTile
          size="sm"
          label="Calls that reached the paid API"
          value={fmtPercent(t.paidApiSharePct)}
          hint="Of the calls on features that used the paid Anthropic API at all. The credit guard can keep it out of grading."
        />
        <KpiTile
          size="sm"
          label="Stored answers served again"
          value={fmtUsd(r.resultCacheEstimatedSavingUsd)}
          hint="Estimated cost avoided by the result cache. Estimate, not a charge."
        />
      </div>

      <section aria-labelledby="prompt-cache-heading" className="space-y-3">
        <div>
          <h4 id="prompt-cache-heading" className="flex items-center gap-1 text-sm font-semibold text-admin-fg-strong">
            Prompt cache by feature and route
            <InfoTip label="prompt cache columns">
              Uncached: input sent at the full price. Written: input stored in the cache for reuse, billed at a premium. Read:
              input served from the cache at a fraction of the price. Prompt starts is the number of different fixed prompt
              beginnings; calls per start / 5 min near 1 means a five-minute cache is written but rarely read again.
            </InfoTip>
          </h4>
          <p className="mt-1 text-xs text-admin-fg-muted">
            Subscription routes (Claude Max, Codex) report the command-line tool&apos;s own prompt, so they are not attributable
            and are left out of the saving and the written-never-read check.
          </p>
        </div>
        <PromptCacheTable lines={r.lines} />
        {r.cadenceSampled ? (
          <p className="text-xs text-admin-fg-muted">Calls per start were read from the newest calls only (the usage-row scan limit was reached).</p>
        ) : null}
      </section>

      <section aria-labelledby="repeat-heading" className="space-y-3">
        <div>
          <h4 id="repeat-heading" className="flex items-center gap-1 text-sm font-semibold text-admin-fg-strong">
            Repeated identical requests by feature
            <InfoTip label="repeated requests">
              A call counts as repeated when its full prompt (fixed part and question) matches an earlier successful call in
              the window. A high share means the same answer is paid for more than once; a low share means a stored-answer
              cache would rarely be reused. Graded Writing and Speaking results are never reused, whatever this shows.
            </InfoTip>
          </h4>
        </div>
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <caption className="sr-only">Repeated identical requests and paid API share by feature</caption>
            <thead>
              <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
                <th scope="col" className="px-3 py-2 text-start">Feature</th>
                <th scope="col" className={th}>Calls</th>
                <th scope="col" className={th}>On the paid API</th>
                <th scope="col" className={th}>Repeated</th>
              </tr>
            </thead>
            <tbody>
              {repeatedFeatures.length === 0 ? (
                <tr><td colSpan={4} className="px-3 py-3 text-admin-fg-muted">No repeated identical requests and no paid API calls in this window.</td></tr>
              ) : repeatedFeatures.map((f) => (
                <tr key={f.featureCode} className="border-t border-admin-border">
                  <th scope="row" className="px-3 py-2 text-start font-mono text-xs font-medium text-admin-fg-strong">{f.featureCode}</th>
                  <td className={td}>{fmtCount(f.calls)}</td>
                  <td className={td}>
                    {fmtCount(f.paidApiCalls)}
                    <span className="block text-2xs text-admin-fg-muted">{fmtPercent(f.paidApiSharePct)}</span>
                  </td>
                  <td className={td}>
                    {fmtCount(f.repeatedCalls)}
                    <span className="block text-2xs text-admin-fg-muted">{fmtPercent(f.repeatedSharePct)}</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        {hiddenFeatures > 0 ? (
          <p className="text-xs text-admin-fg-muted">
            {fmtCount(hiddenFeatures)} other feature{hiddenFeatures === 1 ? '' : 's'} had no repeated identical requests and no paid API calls.
          </p>
        ) : null}
      </section>

      <section aria-labelledby="result-cache-heading" className="space-y-3">
        <div>
          <h4 id="result-cache-heading" className="flex items-center gap-2 text-sm font-semibold text-admin-fg-strong">
            Stored answers served again
            <Badge variant="info" intensity="tinted" size="sm">estimate, not a charge</Badge>
          </h4>
          <p className="mt-1 text-xs text-admin-fg-muted">
            Times served multiplied by the median cost of that feature&apos;s paid calls in the window. A served stored answer is
            not a provider call, so it writes no usage row.
          </p>
        </div>
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <caption className="sr-only">Stored answers served again, by feature</caption>
            <thead>
              <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
                <th scope="col" className="px-3 py-2 text-start">Feature</th>
                <th scope="col" className={th}>Stored answers</th>
                <th scope="col" className={th}>Times served</th>
                <th scope="col" className={th}>Typical call cost</th>
                <th scope="col" className={th}>Est. cost avoided</th>
              </tr>
            </thead>
            <tbody>
              {r.resultCache.length === 0 ? (
                <tr><td colSpan={5} className="px-3 py-3 text-admin-fg-muted">No stored answer has been served again in this window.</td></tr>
              ) : r.resultCache.map((c) => (
                <tr key={c.featureCode} className="border-t border-admin-border">
                  <th scope="row" className="px-3 py-2 text-start font-mono text-xs font-medium text-admin-fg-strong">{c.featureCode}</th>
                  <td className={td}>{fmtCount(c.entries)}</td>
                  <td className={td}>{fmtCount(c.timesServed)}</td>
                  <td className={td}>{fmtUsd(c.typicalCallCostUsd)}</td>
                  <td className={td}>{fmtUsd(c.estimatedAvoidedUsd)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>

      <ul className="space-y-1 text-xs text-admin-fg-muted">
        {r.notes.map((n) => <li key={n}>{n}</li>)}
      </ul>
    </div>
  );
}

/**
 * Cache effectiveness for the AI Pipelines monitoring panel (cache programme 2026-10-24). Read-only: it reads the usage
 * ledger and the result-cache counters and never changes a route, a budget, a credit or a quota.
 */
export function CachePanel({ range }: { range: AiMonitoringWindow }) {
  const [report, setReport] = useState<CacheEffectivenessReport | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const requestRef = useRef(0);

  const load = useCallback(async (w: AiMonitoringWindow) => {
    const request = ++requestRef.current;
    setLoading(true);
    setError(null);
    try {
      const result = await fetchCacheReport(w);
      if (request === requestRef.current) setReport(result);
    } catch (err) {
      if (request === requestRef.current) setError(errorText(err));
    } finally {
      if (request === requestRef.current) setLoading(false);
    }
  }, []);

  useEffect(() => {
    void load(range);
  }, [load, range]);

  return (
    <div className="space-y-6">
      <div>
        <h3 className="text-sm font-semibold text-admin-fg-strong">Cache effectiveness</h3>
        <p className="mt-1 text-xs text-admin-fg-muted">
          Whether the saved-prompt discount (prompt cache) and stored answers (result cache) are really saving money. Measurement
          only: nothing here changes routing, budgets, credits or quotas, and every dollar figure is an estimate at list prices.
        </p>
      </div>
      {error ? (
        <Card surface="tinted-danger">
          <CardContent className="p-4 text-sm text-danger-strong" role="alert">{error}</CardContent>
        </Card>
      ) : null}
      {!report && loading ? (
        <Skeleton className="h-48 w-full" />
      ) : report ? (
        <ReportBody r={report} busy={loading} />
      ) : null}
    </div>
  );
}
