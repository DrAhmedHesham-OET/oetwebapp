'use client';

import { useEffect, useState } from 'react';
import { apiClient } from '@/lib/api';
import { qa } from '@/lib/api/owner-qa';

type Pair = [string, string];
type Result = {
  model: string; effort: string; passed: boolean; limited: boolean; signal: string; at?: number;
};
type Plan = {
  pairs: Pair[]; rounds: Result[][]; due: number; finished?: number;
  errors?: number; lastError?: string;
};
type Report = { plan?: Plan; previous?: { ended: string; results: string[] } };

const format = new Intl.DateTimeFormat('en-GB', {
  timeZone: 'Asia/Karachi', day: 'numeric', month: 'short', year: 'numeric',
  hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false,
});
const when = (ms: number) => format.format(ms) + ' PKT';

function reason(row: Result) {
  if (row.passed) return 'Correctly clicked Allow';
  const [code, hint] = row.signal.split(' next=');
  if (row.limited) return (code === 'retry-free usage' ? 'Zen free usage limit reached' : 'Provider rate limit reached')
    + (hint ? ' · Provider suggested ' + when(Date.parse(hint)) : '');
  if (code.endsWith(':wrong-action')) return 'Returned the wrong control or action';
  if (code.endsWith(':invalid-json')) return 'Returned an unreadable action';
  const messages: Record<string, string> = {
    'exit-41': 'OpenCode could not refresh its catalog',
    'exit-42': 'Model missing from the client catalog',
    'exit-43': 'Model failed the free pricing or provider check',
    'exit-44': 'Client does not support this effort',
    'exit-124': 'Client timed out',
    'unexpected-model': 'OpenCode returned another model or provider',
    empty: 'No action returned', timeout: 'Client timed out',
    InterruptedError: 'Model, session or worker no longer available',
    ValueError: 'Invalid selection or default changed',
    CalledProcessError: 'Worker could not start the secure session',
    observed: 'Incorrect or unreadable action', unreported: 'Incorrect or unreadable action',
  };
  return messages[code] ?? 'OpenCode error · ' + code.replaceAll('-', ' ');
}

function schedule(plan: Plan, paused: boolean) {
  const retry = plan.rounds.length > 1 || plan.errors;
  if (plan.finished) return 'Finished ' + when(plan.finished * 1000) + ' · No further retry scheduled';
  const time = when(plan.due * 1000);
  const rows = plan.rounds[plan.rounds.length - 1];
  const label = retry ? 'Automatic retry' : 'Automatic retest';
  const status = plan.due * 1000 > Date.now()
    ? label + ' scheduled for ' + time
    : label + ' due since ' + time + ' · ' + rows.length + '/' + plan.pairs.length + ' checked';
  return (paused ? 'QA paused · ' : '') + status + (plan.lastError ? ' · Worker error · ' + plan.lastError : '');
}

export function ZenReport({ paused }: { paused: boolean }) {
  const [data, setData] = useState<Report>();
  const [failed, setFailed] = useState(false);
  const [choice, setChoice] = useState('latest');
  useEffect(() => {
    let active = true;
    let timer: ReturnType<typeof setTimeout>;
    async function load() {
      try {
        const result = await apiClient.get<Report>(qa + '/zen-report');
        if (active) { setData(result); setFailed(false); }
      } catch { if (active) setFailed(true); }
      if (active) timer = setTimeout(load, 15000);
    }
    void load();
    return () => { active = false; clearTimeout(timer); };
  }, []);

  const plan = data?.plan;
  const rounds = (plan?.rounds ?? []).map((rows, i) => ({
    id: String(i), label: i ? 'Automatic retry' : 'VPS retest', rows, pairs: plan?.pairs ?? [],
  }));
  if (data?.previous) {
    const rows = data.previous.results.map(line => {
      const [model, effort, status, ...parts] = line.split(' ');
      const signal = parts.join(' ');
      return { model, effort, passed: status === 'PASS', limited: signal === 'retry-free usage', signal };
    });
    rounds.push({ id: 'original', label: 'Initial run · ' + when(Date.parse(data.previous.ended)),
      rows, pairs: rows.map((r): Pair => [r.model, r.effort]) });
  }
  const latest = rounds.filter(r => r.rows.length && r.id !== 'original').at(-1)
    ?? rounds.find(r => r.id === 'original') ?? rounds[0];
  const view = rounds.find(r => r.id === choice) ?? latest;
  const passed = view?.rows.filter(r => r.passed).length ?? 0;
  const limited = view?.rows.filter(r => r.limited).length ?? 0;
  return <details className="rounded-admin-lg border border-admin-border bg-admin-bg-surface text-sm">
    <summary className="cursor-pointer p-3">
      <strong>Zen Free results</strong>
      {view && <span className="ml-2">{view.label} · {passed}/{view.pairs.length} passed · {limited} limited</span>}
      <span className="mt-1 block text-xs text-admin-fg-muted">
        {failed ? 'Refresh failed. Results may be stale. Retrying in 15 seconds.' : plan ? schedule(plan, paused)
          : data ? 'No VPS schedule reported' : 'Loading schedule…'}
      </span>
    </summary>
    {view && <div className="space-y-3 border-t border-admin-border p-3">
      <label className="flex flex-wrap items-center gap-2">Show run
        <select className="max-w-full rounded-admin border border-admin-border bg-admin-bg-surface p-2"
          value={choice} onChange={e => setChoice(e.target.value)}>
          <option value="latest">Latest results</option>
          {rounds.map(r => <option key={r.id} value={r.id}>{r.label} ({r.rows.length}/{r.pairs.length})</option>)}
        </select>
      </label>
      <p className="text-xs text-admin-fg-muted">A pass means the selected model returned the correct action. Reasoning activity is reported separately. OpenCode cannot confirm the exact amount of thinking. Updates every 15 seconds.</p>
      {plan && !plan.finished && plan.rounds.length === 1 && <p className="text-xs">If every check is limited, the VPS schedules one retry after the daily reset and any later provider delay.</p>}
      <div className="max-h-[60vh] overflow-auto">
        <table className="w-full text-left text-xs">
          <caption className="sr-only">Zen Free results for {view.label}</caption>
          <thead className="sticky top-0 bg-admin-bg-surface"><tr>
            {['Model', 'Effort', 'Result', 'Reasoning activity', 'Details', 'Checked'].map(h => <th key={h} className="p-2">{h}</th>)}
          </tr></thead>
          <tbody>{view.pairs.map(([model, effort]) => {
            const row = view.rows.find(r => r.model === model && r.effort === effort);
            const evidence = row?.signal.split(':')[0];
            return <tr key={model + '/' + effort} className="border-t border-admin-border align-top">
              <th scope="row" className="whitespace-nowrap p-2 font-medium">{model}</th>
              <td className="p-2 capitalize">{effort === 'xhigh' ? 'Extra high' : effort}</td>
              <td className={'p-2 font-semibold ' + (row?.passed ? 'text-[color:var(--admin-success-active)]' :
                row && !row.limited ? 'text-[color:var(--admin-danger-active)]' : '')}>
                {!row ? 'Pending' : row.passed ? 'Passed' : row.limited ? 'Limited' : 'Failed'}
              </td>
              <td className="p-2">{evidence === 'observed' ? 'Reported' : evidence === 'unreported' ? 'Not reported' : 'Unverified'}</td>
              <td className="min-w-48 p-2">{row ? reason(row) : 'Waiting for check'}</td>
              <td className="p-2 tabular-nums">{row?.at ? when(row.at * 1000) : row ? 'Run time only' : 'No timestamp'}</td>
            </tr>;
          })}</tbody>
        </table>
      </div>
    </div>}
  </details>;
}
