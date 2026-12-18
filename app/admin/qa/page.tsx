'use client';

import { useEffect, useState } from 'react';
import Link from 'next/link';
import Image from 'next/image';
import { Check, X, Plus, Search, ArrowLeft, ArrowRight, RefreshCw, CircleCheck, Timer, Inbox } from 'lucide-react';
import { AdminOperationsLayout } from '@/components/admin/layout/admin-operations-layout';
import { Button } from '@/components/admin/ui/button';
import { Modal } from '@/components/ui/modal';
import { useAuth } from '@/contexts/auth-context';
import { apiClient } from '@/lib/api';
import { qa, type QaList, type QaDetail, type Tab } from '@/lib/api/owner-qa';
import { useIsOwnerAgentOwner } from '@/lib/owner-agent/owner-flag';
import { ZenReport } from './ZenReport';

const tabs = [
  { id: 'pending', label: 'Pending', icon: Inbox },
  { id: 'running', label: 'Running', icon: Timer },
  { id: 'completed', label: 'Completed', icon: CircleCheck },
] as const;
const field = 'rounded-admin border border-admin-border bg-admin-bg-surface px-3 py-2 text-sm text-admin-fg-strong';
const date = (d?: string) => d ? new Date(d).toLocaleString() : 'None';
const tone = (state: string) => state === 'passed' ? 'text-[color:var(--admin-success-active)]' : state === 'failed' ? 'text-[color:var(--admin-danger-active)]' : 'text-admin-fg-muted';
const empty = {
  pending: 'No pending requests. New changes appear here automatically, or you can add a QA request.',
  running: 'Nothing is running. Allow a pending request to queue it here.',
  completed: 'No history yet. Finished and cancelled requests will appear here.',
};

function Screenshot({ id }: { id: string }) {
  const [src, setSrc] = useState('');
  useEffect(() => {
    let active = true;
    setSrc('');
    void apiClient.get<{ jpeg: string }>(qa + '/images/' + id)
      .then(r => { if (active) setSrc('data:image/jpeg;base64,' + r.jpeg); })
      .catch(() => { if (active) setSrc('expired'); });
    return () => { active = false; };
  }, [id]);
  if (!src || src === 'expired') return <p>{src ? 'Screenshot unavailable' : 'Loading screenshot…'}</p>;
  return <Image unoptimized width={1280} height={800} src={src} alt="Browser evidence" className="h-auto w-full rounded-admin border border-admin-border" />;
}

function Report({ data: d, open }: { data: QaDetail; open: (id: string) => void }) {
  return (
    <div className="space-y-4 break-words text-sm">
      <p className={'font-semibold capitalize ' + tone(d.state)}>{d.state} · {d.area} · {d.author}</p>
      {d.progress && <p role="status">{d.progress}</p>}
      <details open={!d.ended}><summary className="cursor-pointer font-semibold">Requested checks</summary>
        <p className="mt-2 whitespace-pre-wrap">{d.instructions}</p>
      </details>
      <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-xs">
        <dt>Requested</dt><dd>{date(d.created)}</dd>
        <dt>Decision</dt><dd>{date(d.decided)}</dd>
        <dt>Started</dt><dd>{date(d.started)}</dd>
        <dt>Finished</dt><dd>{date(d.ended)}</dd>
        <dt>Run attempts</dt><dd>{d.attempts}</dd>
        <dt>Change</dt><dd className="break-all">{d.sha ?? 'Manual request'}</dd>
        <dt>Tested release</dt><dd className="break-all">{d.release ?? 'No run yet'}</dd>
        {d.model && <><dt>OpenCode</dt><dd>{d.model} · {d.effort}</dd></>}
      </dl>
      <p className="text-xs text-admin-fg-muted">Private copy. Payments, messages and grading use test responses.</p>
      {d.checks.map((c, i) => (
        <div key={i} className="border-t border-admin-border pt-2">
          <p className="font-semibold">{i + 1}. {c.step} <span className={tone(c.result ?? '')}>{c.result}</span></p>
          <p className="text-xs text-admin-fg-muted">{c.view}</p>
          {c.expected && <p>Expected · {c.expected}</p>}
          {c.actual && <p>Observed · {c.actual}</p>}
          {c.quote && <blockquote className="mt-1 border-l-2 border-admin-border pl-3">{c.quote}</blockquote>}
        </div>
      ))}
      {d.images.map(id => <Screenshot key={id} id={id} />)}
      {d.fix && <Link href={d.session ? '/admin/agent-console/' + d.session : '/admin/agent-console'} className="block underline">Fix task · {d.fix}</Link>}
      {d.parent && <button className="underline" onClick={() => open(d.parent!)}>Original request</button>}
      {d.originFix && <button className="underline" onClick={() => open(d.originFix!)}>Original failure</button>}
    </div>
  );
}

type ModelOption = { id: string; label: string; channel: string; free: boolean; efforts: string[] };
type Selection = { model: string; effort: string; channel: string };
function ModelSettings() {
  const [models, setModels] = useState<ModelOption[]>([]);
  const [saved, setSaved] = useState<Selection>();
  const [choice, setChoice] = useState<Selection>();
  const [message, setMessage] = useState('Loading models…');
  const [saving, setSaving] = useState(false);
  const [reload, setReload] = useState(0);
  const [remaining, setRemaining] = useState(300);
  const dirty = !!choice && (choice.model !== saved?.model || choice.channel !== saved?.channel || choice.effort !== saved?.effort);
  useEffect(() => {
    const deadline = Date.now() + 300000;
    const tick = () => {
      const seconds = Math.max(0, Math.ceil((deadline - Date.now()) / 1000));
      setRemaining(seconds);
      if (!seconds && !document.hidden && !saving) setReload(n => n + 1);
    };
    const timer = window.setInterval(tick, 1000);
    document.addEventListener('visibilitychange', tick);
    return () => { window.clearInterval(timer); document.removeEventListener('visibilitychange', tick); };
  }, [reload, saving]);
  useEffect(() => {
    if (saving) return;
    let active = true;
    void apiClient.get<{ models: ModelOption[]; selection: Selection }>(qa + '/models' + (reload ? '?refresh=1' : ''))
      .then(({ models, selection }) => {
        if (!active) return;
        setModels(models); setSaved(selection);
        if (!dirty) setChoice(selection);
        setMessage(previous => models.length <= 1 ? 'Catalog unavailable. Try refreshing.' :
          previous.startsWith('Saved') ? previous : '');
      }).catch(() => { if (active) setMessage('Could not load the model list.'); });
    return () => { active = false; };
  }, [reload, dirty, saving]);
  const current = models.find(m => m.id === choice?.model && m.channel === choice.channel);
  async function save() {
    if (!choice || !current || saving) return;
    setSaving(true);
    try {
      const result = await apiClient.post<Selection>(qa + '/models', choice);
      setSaved(result); setChoice(result); setMessage('Saved for all future QA runs.');
    } catch { setMessage('Could not save. Refresh the model list and try again.'); }
    finally { setSaving(false); }
  }
  return <section aria-label="QA model settings" className="flex flex-wrap items-end gap-2 text-xs">
    <label className="grid w-full gap-1 sm:w-72">QA model
      <select className={field + ' h-10 w-full min-w-0'} disabled={saving || !models.length} value={current?.id ?? ''}
        onChange={e => {
          const next = models.find(m => m.id === e.target.value);
          if (!next) return;
          setChoice({ model: next.id, channel: next.channel, effort: next.efforts.includes('high') ? 'high' : next.efforts[0] });
          setMessage('');
        }}>
        {!current && <option value="" disabled>{choice ? choice.model + ' (unavailable)' : 'Select model'}</option>}
        {models.filter(m => m.channel !== 'zen').map(m => <option key={m.id} value={m.id}>{m.label} · {m.free ? 'Go Free' : m.channel === 'auto' ? 'Auto' : 'Go'}</option>)}
        {models.some(m => m.channel === 'zen') && <optgroup label="Zen Free · OpenCode client">
          {models.filter(m => m.channel === 'zen').map(m => <option key={m.id} value={m.id}>{m.label} · Zen Free</option>)}
        </optgroup>}
      </select>
    </label>
    <label className="grid gap-1">Reasoning
      <select className={field + ' h-10'} value={choice?.effort ?? ''} disabled={saving || !current || current.efforts.length < 2}
        onChange={e => { if (choice) setChoice({ ...choice, effort: e.target.value }); setMessage(''); }}>
        {(current?.efforts ?? [choice?.effort ?? '']).map(e => <option key={e} value={e}>{e === 'xhigh' ? 'Extra high' : e.charAt(0).toUpperCase() + e.slice(1)}</option>)}
      </select>
    </label>
    <Button disabled={saving || !current || !choice || !current.efforts.includes(choice.effort) ||
      (saved?.model === choice.model && saved.channel === choice.channel && saved.effort === choice.effort)}
      onClick={() => void save()}>{saving ? 'Saving…' : 'Save'}</Button>
    <Button variant="outline" aria-label="Refresh models" disabled={saving} onClick={() => setReload(n => n+1)}><RefreshCw size={15} aria-hidden="true" /></Button>
    <span className="self-end pb-2 text-admin-fg-muted tabular-nums">Refresh in {Math.floor(remaining/60)}:{String(remaining%60).padStart(2,'0')}</span>
    {choice && (!current || !current.efforts.includes(choice.effort)) &&
      <p className="w-full" role="alert">This model or reasoning level is unavailable. Select another combination or refresh.</p>}
    {message && <p className="w-full" role="status">{message}</p>}
  </section>;
}

export default function OwnerQaPage() {
  const { user, loading } = useAuth();
  const owner = useIsOwnerAgentOwner(user?.userId, !loading && user?.role === 'admin');
  const [tab, setTab] = useState<Tab>('pending');
  const [query, setQuery] = useState('');
  const [page, setPage] = useState(0);
  const [list, setList] = useState<QaList>();
  const [selected, setSelected] = useState<string[]>([]);
  const [detail, setDetail] = useState<QaDetail>();
  const [creating, setCreating] = useState(false);
  const [text, setText] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [refresh, setRefresh] = useState(0);
  const [confirm, setConfirm] = useState<{ action: 'allow' | 'cancel' | 'stop'; ids: string[] }>();
  const search = encodeURIComponent(query.trim());
  const total = list?.rows[0]?.total ?? 0;
  const pending = tab === 'pending';
  const [now, setNow] = useState(0);
  useEffect(() => {
    if (!owner) return;
    let active = true;
    const load = async () => {
      if (document.hidden) return;
      try {
        const data = await apiClient.get<QaList>(qa + '?tab=' + tab + '&page=' + page + '&search=' + search);
        if (!active) return;
        if (page && !data.rows.length) setPage(0);
        setList(data);
        setNow(Date.now());
        if (detail?.id && !detail.ended) {
          const update = await apiClient.get<QaDetail>(qa + '/' + detail.id);
          if (active) setDetail(update);
        }
      } catch { if (active) setError('Could not refresh QA. Try again.'); }
    };
    const initial = window.setTimeout(load, query ? 300 : 0);
    const poll = window.setInterval(load, tab === 'running' || detail?.state === 'running' ? 5000 : 15000);
    return () => { active = false; window.clearInterval(poll); window.clearTimeout(initial); };
  }, [owner, tab, page, query, search, refresh, detail?.id, detail?.state, detail?.ended]);

  const change = (t: Tab, value = '') => { setTab(t); setSelected([]); setPage(0); setQuery(value); setList(undefined); };
  async function perform(fn: () => Promise<void>) {
    if (busy) return;
    setBusy(true); setError(''); setNotice('');
    try { await fn(); }
    catch (e) { setError(e instanceof Error ? e.message : 'Unable to update QA. Try again.'); }
    finally { setBusy(false); }
  }
  function reload() { setRefresh(n => n + 1); window.dispatchEvent(new Event('qa-change')); }
  function open(id: string) { void perform(async () => setDetail(await apiClient.get<QaDetail>(qa + '/' + id))); }
  async function decide(action: 'allow' | 'cancel' | 'stop', ids: string[]) {
    await perform(async () => {
      const r = await apiClient.post<{ count: number }>(qa + '/decide', { action, ids });
      setSelected([]); setDetail(undefined); setConfirm(undefined);
      setNotice(r.count + (action === 'allow' ? ' approved' : ' cancelled') + (r.count < ids.length ? '. Other requests had already changed.' : '.'));
      reload();
    });
  }
  function actions(id: string, title: string) {
    return <div className="flex shrink-0 gap-2">
      <button title="Allow" aria-label={'Allow ' + title} disabled={busy} onClick={() => void decide('allow', [id])}
        className={'grid size-11 place-items-center rounded-admin bg-admin-success/10 hover:bg-admin-success/20 disabled:opacity-50 ' + tone('passed')}><Check size={20} aria-hidden="true" /></button>
      <button title="Cancel" aria-label={'Cancel ' + title} disabled={busy} onClick={() => setConfirm({ action: 'cancel', ids: [id] })}
        className={'grid size-11 place-items-center rounded-admin bg-admin-danger/10 hover:bg-admin-danger/20 disabled:opacity-50 ' + tone('failed')}><X size={20} aria-hidden="true" /></button>
    </div>;
  }
  const alert = error && <p role="alert" className={'text-sm ' + tone('failed')}>{error}</p>;
  if (!owner) return <p className="p-6 text-sm">QA is restricted to the owner.</p>;
  return (
    <AdminOperationsLayout title="QA" actions={<Button onClick={() => setCreating(true)}><Plus size={16} aria-hidden="true" />New QA request</Button>}>
      <div className="space-y-4">
        <ModelSettings />
        <ZenReport paused={!!list?.paused} />
        <div className="grid grid-cols-3 gap-2" aria-label="QA requests">
          {tabs.map(({ id, icon: Icon, label }) => (
            <button key={id} disabled={busy} aria-pressed={tab === id} onClick={() => change(id)}
              className={'rounded-admin-lg border bg-admin-bg-surface p-3 text-left sm:p-4 ' + (tab === id ? 'border-admin-primary ring-1 ring-admin-primary' : 'border-admin-border')}>
              <span className="flex items-center gap-2 text-xs font-medium sm:text-sm"><Icon className="hidden sm:block" size={16} aria-hidden="true" />{label}</span>
              <span className="mt-1 block text-2xl font-semibold tabular-nums">{list?.counts[id] ?? '…'}</span>
            </button>
          ))}
        </div>
        {alert}
        <div className="flex flex-wrap items-center justify-between gap-2 text-xs text-admin-fg-muted">
          <p role="status">{notice || (list?.paused ? 'QA paused in Settings' : list?.counts.runner ?? (list ? 'Waiting for the QA worker' : 'Loading…'))}</p>
          <Link href="/admin/agent-console" className="underline">Fix tasks</Link>
        </div>
        <section className="divide-y divide-admin-border overflow-hidden rounded-admin-lg border border-admin-border bg-admin-bg-surface">
          <div className="flex flex-wrap items-center gap-3 p-3">
            <label className="relative min-w-40 flex-1"><Search className="absolute left-3 top-3" size={15} aria-hidden="true" />
              <input aria-label="Search requests" type="search" disabled={busy} maxLength={150} value={query} onChange={e => change(tab, e.target.value)}
                className={field + ' w-full pl-9'} placeholder="Search requests or status" /></label>
            <Button variant="outline" aria-label="Refresh" onClick={() => { setError(''); reload(); }}><RefreshCw size={15} aria-hidden="true" /></Button>
          </div>
          {pending && total > 0 && <div className="flex flex-wrap items-center gap-3 p-3 text-sm">
            <label className="mr-auto flex items-center gap-2">
              <input type="checkbox" disabled={busy} checked={selected.length > 0 && selected.length === total}
                onChange={e => e.target.checked ? void perform(async () => setSelected(await apiClient.get<string[]>(qa + '/pending?search=' + search))) : setSelected([])} />
              {selected.length ? selected.length + ' selected' : 'Select all (' + total + ')'}
            </label>
            <Button size="sm" disabled={busy || !selected.length} onClick={() => setConfirm({ action: 'allow', ids: selected })}>Allow {selected.length === total ? 'all' : 'selected'}</Button>
            <Button size="sm" variant="outline" disabled={busy || !selected.length} onClick={() => setConfirm({ action: 'cancel', ids: selected })}>Cancel {selected.length === total ? 'all' : 'selected'}</Button>
          </div>}
          {list?.rows.map(r => (
            <div key={r.id} className="flex items-center gap-2 px-3 py-3 hover:bg-admin-state-hover sm:gap-3">
              {pending && <input type="checkbox" className="size-5 shrink-0" disabled={busy} aria-label={'Select ' + r.title} checked={selected.includes(r.id)}
                onChange={() => setSelected(ids => ids.includes(r.id) ? ids.filter(x => x !== r.id) : [...ids, r.id])} />}
              <button onClick={() => open(r.id)} className="min-w-0 flex-1 space-y-1 text-left text-sm">
                <span className="block break-words font-semibold">{r.title}</span>
                <span className="block text-xs text-admin-fg-muted">{r.area} · {r.author} · {date(r.ended || r.created)}</span>
                {!pending && <span className="line-clamp-2 text-xs text-admin-fg-muted">{r.progress}</span>}
              </button>
              {pending ? actions(r.id, r.title) : <div className="flex flex-col items-end gap-2 text-xs">
                <span className={'font-semibold capitalize ' + tone(r.state)}>{r.state}</span>
                {r.state === 'running' && r.started && <span>{Math.max(0, Math.floor((now - Date.parse(r.started)) / 1000))}s</span>}
                {tab === 'running' && <Button size="sm" variant="outline" aria-label={'Stop ' + r.title} onClick={() => setConfirm({ action: 'stop', ids: [r.id] })}>Stop</Button>}
              </div>}
            </div>
          ))}
          {!total && <p className="p-8 text-center text-sm text-admin-fg-muted">{!list ? (error ? 'Refresh to load requests.' : 'Loading…') : query ? 'No matching requests. Try a different search.' : empty[tab]}</p>}
          {total > 40 && <div className="flex items-center justify-end gap-3 p-3 text-sm">
            <Button variant="outline" disabled={!page} onClick={() => setPage(page - 1)} aria-label="Previous page"><ArrowLeft size={16} aria-hidden="true" /></Button>
            {page + 1} / {Math.ceil(total / 40)}
            <Button variant="outline" disabled={(page + 1) * 40 >= total} onClick={() => setPage(page + 1)} aria-label="Next page"><ArrowRight size={16} aria-hidden="true" /></Button>
          </div>}
        </section>
      </div>
      <Modal open={creating} title="New QA request" onClose={() => setCreating(false)}>
        <form className="space-y-4" onSubmit={e => { e.preventDefault(); void perform(async () => {
          await apiClient.request(qa, { method: 'POST', body: JSON.stringify({ instructions: text }) }, { json: true, maxRetries: 0 });
          setText(''); setCreating(false); change('pending'); reload();
        }); }}>
          <label className="block text-sm">What should we check?
            <textarea className={field + ' mt-2 block w-full'} rows={5} required maxLength={6000} value={text}
              onChange={e => setText(e.target.value)} placeholder="As a learner, start a reading test, refresh and check that the answers are still there." />
          </label>
          <p className="text-xs text-admin-fg-muted">Use sample data only. The request waits for your approval.</p>
          {alert}<Button type="submit" disabled={busy || !text.trim()}>Add to pending</Button>
        </form>
      </Modal>
      <Modal open={!!detail} title={detail?.title} size="lg" onClose={() => setDetail(undefined)}>
        {detail && <div className="space-y-4"><Report data={detail} open={open} />{alert}
          {detail.state === 'pending' && actions(detail.id, detail.title)}
          {detail.ended && <Button disabled={busy} onClick={() => void perform(async () => {
            await apiClient.request(qa + '/' + detail.id + '/rerun', { method: 'POST', body: '{}' }, { json: true, maxRetries: 0 });
            setDetail(undefined); change('pending'); reload();
          })}>Request rerun</Button>}
        </div>}
      </Modal>
      <Modal open={!!confirm} title={(confirm?.action === 'allow' ? 'Allow' : confirm?.action === 'stop' ? 'Stop' : 'Cancel') + ' ' + confirm?.ids.length + (confirm?.ids.length === 1 ? ' request?' : ' requests?')} onClose={() => setConfirm(undefined)}>
        {confirm && <div className="space-y-4">{alert}
          <p>{confirm.action === 'allow' ? 'Checks run one at a time. You can close this page.' : 'The requests will stay in Completed as cancelled.'}</p>
          <div className="flex justify-end gap-2"><Button variant="outline" onClick={() => setConfirm(undefined)}>Go back</Button>
            <Button variant={confirm.action === 'allow' ? 'primary' : 'outline'} className={confirm.action === 'allow' ? undefined : tone('failed')} disabled={busy} onClick={() => void decide(confirm.action, confirm.ids)}>
              {confirm.action === 'allow' ? 'Allow' : confirm.action === 'stop' ? 'Stop' : 'Cancel request' + (confirm.ids.length === 1 ? '' : 's')}
            </Button></div>
        </div>}
      </Modal>
    </AdminOperationsLayout>
  );
}
