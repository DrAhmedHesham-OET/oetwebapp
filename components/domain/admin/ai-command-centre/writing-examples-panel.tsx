'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccWritingApi, type WrExample, type WrReadiness } from '@/lib/api/aicc-writing';
import { Notice, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData } from './shared';
import { Field, clip } from './writing-ui';

interface Props {
  readiness: WrReadiness | null;
  canEdit: boolean;
  isSuper: boolean;
}

const STATUS_TONE: Record<string, 'success' | 'info' | 'muted'> = { approved: 'success', proposed: 'info', retired: 'muted' };

/** Approved before/after corrections (AT-W10). An editor proposes one; a Super Admin approves it; only an approved example is shown to the generator, with
 *  its id recorded on the asset it guided. An example is never a rule: the note below asks the Knowledge area to consider one and activates nothing. */
export default function WritingExamplesPanel({ readiness, canEdit, isSuper }: Props) {
  const [profession, setProfession] = useState('');
  const [status, setStatus] = useState('');
  const list = useAccData(() => aiccWritingApi.examples({ profession, status }), `${profession}|${status}`);
  const [openId, setOpenId] = useState<string | null>(null);
  const [reason, setReason] = useState('');
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);

  async function act(label: string, fn: () => Promise<unknown>) {
    setBusy(true);
    setMessage(null);
    try {
      await fn();
      setMessage({ tone: 'ok', text: `${label} done.` });
      list.reload();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  const items: WrExample[] = list.data?.items ?? [];
  const open = items.find((x) => x.id === openId) ?? null;

  return (
    <Card>
      <CardHeader>
        <CardTitle>Correction examples</CardTitle>
        <CardDescription>
          Style guidance tagged with profession, letter type and rule ids. Approving an example changes no rule and no rulebook version; it only lets the generator see it.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        <div className="flex flex-wrap gap-2">
          <select aria-label="Profession" className={`${fieldClass} w-auto`} value={profession} onChange={(e) => setProfession(e.target.value)}>
            <option value="">All professions</option>
            {(readiness?.professions ?? []).map((p) => (
              <option key={p} value={p}>
                {p}
              </option>
            ))}
          </select>
          <select aria-label="Status" className={`${fieldClass} w-auto`} value={status} onChange={(e) => setStatus(e.target.value)}>
            <option value="">All statuses</option>
            <option value="proposed">Proposed</option>
            <option value="approved">Approved</option>
            <option value="retired">Retired</option>
          </select>
          <Button size="sm" variant="ghost" onClick={() => list.reload()}>
            Refresh
          </Button>
        </div>
        {list.error ? <Notice tone="error">{list.error}</Notice> : null}
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        <div className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Status</th>
                <th className={thClass}>Tags</th>
                <th className={thClass}>Before / after</th>
                <th className={thClass}>Saved</th>
                <th className={thClass} />
              </tr>
            </thead>
            <tbody>
              {items.map((x) => (
                <tr key={x.id}>
                  <td className={tdClass}>
                    <Badge variant={STATUS_TONE[x.status] ?? 'default'}>{x.status}</Badge>
                    <span className="mt-1 block font-mono text-[10px] text-admin-fg-muted">{x.id.slice(0, 8)}</span>
                  </td>
                  <td className={tdClass}>
                    {x.profession} / {x.letterType}
                    <span className="block text-xs text-admin-fg-muted">{x.ruleIds.length > 0 ? x.ruleIds.join(', ') : 'no rule ids'}</span>
                  </td>
                  <td className={tdClass}>
                    <span className="block line-through decoration-red-500/60">{clip(x.before, 90)}</span>
                    <span className="block">{clip(x.after, 90)}</span>
                  </td>
                  <td className={tdClass}>{formatTime(x.updatedAt)}</td>
                  <td className={tdClass}>
                    <div className="flex flex-wrap gap-1">
                      <Button size="sm" variant="ghost" onClick={() => setOpenId(openId === x.id ? null : x.id)}>
                        {openId === x.id ? 'Hide' : 'Details'}
                      </Button>
                      {isSuper && x.status === 'proposed' ? (
                        <Button size="sm" disabled={busy} onClick={() => void act('Approval', () => aiccWritingApi.approveExample(x.id))}>
                          Approve
                        </Button>
                      ) : null}
                      {isSuper && x.status !== 'retired' ? (
                        <Button size="sm" variant="destructive" disabled={busy || reason.trim().length < 3} onClick={() => void act('Retirement', () => aiccWritingApi.retireExample(x.id, reason.trim()))}>
                          Retire
                        </Button>
                      ) : null}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {!list.loading && items.length === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No examples yet. Propose one from the scoped-edit card of a version.</p> : null}
        </div>

        {open ? (
          <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
            <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Before</p>
            <p className="whitespace-pre-line">{open.before}</p>
            <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">After</p>
            <p className="whitespace-pre-line">{open.after}</p>
            {open.note ? <p className="text-xs text-admin-fg-muted">Note: {open.note}</p> : null}
            {open.promotionNote ? <p className="text-xs">Promotion note for the Knowledge area: {open.promotionNote}</p> : null}
            {canEdit ? (
              <div className="flex flex-wrap items-end gap-2">
                <Field label="Ask the Knowledge area to consider a rule (a note only; nothing is activated)" className="min-w-64 flex-1">
                  <input className={fieldClass} value={note} maxLength={1000} onChange={(e) => setNote(e.target.value)} />
                </Field>
                <Button
                  size="sm"
                  variant="outline"
                  disabled={busy || note.trim().length < 5}
                  onClick={() =>
                    void act('Note', async () => {
                      await aiccWritingApi.promotionNote(open.id, note.trim());
                      setNote('');
                    })
                  }
                >
                  Add the note
                </Button>
              </div>
            ) : null}
          </div>
        ) : null}

        {isSuper ? (
          <Field label="Reason (needed to retire an example)">
            <input className={fieldClass} value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
          </Field>
        ) : null}
      </CardContent>
    </Card>
  );
}
