'use client';

import { useState, type FormEvent, type ReactNode } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccLibraryApi, type LibSearchItem, type LibTutorBookPreflight } from '@/lib/api/aicc-library';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useCanEdit } from './shared';

type Msg = { tone: 'error' | 'ok'; text: string } | null;

interface BookItem {
  versionId: string;
  title: string;
  status: string;
  includeAnswerKey: boolean;
}

const PAGE = 25;
const SKILLS = ['writing', 'speaking', 'reading', 'listening'] as const;
/** Only these can go into a Tutor Book (the server enforces the same rule and says why when it refuses). */
const BOOK_STATUSES = ['approved', 'staged', 'published'] as const;

function Label({ text, children, className = '' }: { text: string; children: ReactNode; className?: string }) {
  return (
    <label className={`block text-xs font-medium text-admin-fg-muted ${className}`}>
      {text}
      <span className="mt-1 block">{children}</span>
    </label>
  );
}

/** Tutor Book builder (F23, AT-X11): picks approved asset versions and compiles a print-ready book with verified answer keys.
 *  It refuses, and lists why, when any included version is not approved, was changed after approval, or has an open critical or high finding. */
export default function TutorBookPanel() {
  const canEdit = useCanEdit();
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<Msg>(null);

  // Picker: only versions that are approved, staged or published can be listed here.
  const [form, setForm] = useState({ q: '', skill: '', status: 'approved' });
  const [applied, setApplied] = useState({ q: '', skill: '', status: 'approved' });
  const [skip, setSkip] = useState(0);
  const search = useAccData(
    () => aiccLibraryApi.search({ q: applied.q || undefined, skill: applied.skill || undefined, status: applied.status || undefined, take: PAGE, skip }),
    `tb:${applied.q}|${applied.skill}|${applied.status}|${skip}`,
  );

  // The book.
  const [title, setTitle] = useState('');
  const [subtitle, setSubtitle] = useState('');
  const [format, setFormat] = useState<'pdf' | 'docx'>('pdf');
  const [items, setItems] = useState<BookItem[]>([]);
  const [pasted, setPasted] = useState('');
  const [pre, setPre] = useState<{ key: string; result: LibTutorBookPreflight } | null>(null);
  const builds = useAccData(() => aiccLibraryApi.tutorBookBuilds(), 'builds');

  const itemsKey = JSON.stringify(items.map((i) => [i.versionId, i.includeAnswerKey]));
  const checked = pre && pre.key === itemsKey ? pre.result : null;

  async function run<T>(fn: () => Promise<T>, okText: (value: T) => string): Promise<T | undefined> {
    setBusy(true);
    setMessage(null);
    try {
      const value = await fn();
      setMessage({ tone: 'ok', text: okText(value) });
      return value;
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
      return undefined;
    } finally {
      setBusy(false);
    }
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    setApplied(form);
    setSkip(0);
  }

  function addVersion(versionId: string, itemTitle: string, status: string) {
    setItems((current) =>
      current.some((i) => i.versionId === versionId) ? current : [...current, { versionId, title: itemTitle, status, includeAnswerKey: true }],
    );
  }

  function add(item: LibSearchItem) {
    addVersion(item.currentVersionId, item.title, item.currentStatus);
  }

  // A published version that has a newer draft is no longer the asset's current version, so it gets its own button.
  const publishedElsewhere = (row: LibSearchItem) => !!row.publishedVersionId && row.publishedVersionId !== row.currentVersionId;

  function addPasted() {
    const ids = pasted
      .split(/[\n,]/)
      .map((part) => part.trim())
      .filter(Boolean);
    setItems((current) => {
      const next = [...current];
      for (const id of ids) {
        if (!next.some((i) => i.versionId === id)) next.push({ versionId: id, title: id, status: 'unknown', includeAnswerKey: true });
      }
      return next;
    });
    setPasted('');
  }

  function move(index: number, by: -1 | 1) {
    setItems((current) => {
      const target = index + by;
      if (target < 0 || target >= current.length) return current;
      const next = [...current];
      [next[index], next[target]] = [next[target], next[index]];
      return next;
    });
  }

  const request = () => items.map((i) => ({ versionId: i.versionId, includeAnswerKey: i.includeAnswerKey }));
  const total = search.data?.total ?? 0;
  const rows = search.data?.items ?? [];
  const canBuild = canEdit && items.length > 0 && title.trim().length > 0 && checked?.ok === true;

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Tutor Book builder</CardTitle>
          <CardDescription>
            Compiles approved asset versions into one print-ready book: title page, contents, each asset&rsquo;s printed document and, at the back, the answer keys and model answers the
            content carries. The build is refused, with the reasons listed, if any version is not approved, was changed after approval, has an open critical or high finding, or has a blocked
            or degraded review. Each build is recorded with its included versions, content hashes and a fingerprint.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
          {!canEdit ? <Notice tone="info">Building a Tutor Book needs the Content Editor role. You can check a selection and read earlier builds.</Notice> : null}

          <div className="grid gap-2 md:grid-cols-2">
            <Label text="Book title">
              <input className={fieldClass} value={title} onChange={(e) => setTitle(e.target.value)} maxLength={200} />
            </Label>
            <Label text="Subtitle (optional)">
              <input className={fieldClass} value={subtitle} onChange={(e) => setSubtitle(e.target.value)} maxLength={300} />
            </Label>
            <Label text="Format">
              <select className={fieldClass} value={format} onChange={(e) => setFormat(e.target.value === 'docx' ? 'docx' : 'pdf')}>
                <option value="pdf">PDF (print-ready)</option>
                <option value="docx">Editable document (.docx)</option>
              </select>
            </Label>
          </div>

          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>#</th>
                  <th className={thClass}>Asset version</th>
                  <th className={thClass}>Status</th>
                  <th className={thClass}>Answer key</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {items.map((item, index) => {
                  const refusal = checked?.refused.find((r) => r.versionId === item.versionId);
                  return (
                    <tr key={item.versionId}>
                      <td className={tdClass}>{index + 1}</td>
                      <td className={tdClass}>
                        {item.title}
                        {item.title !== item.versionId ? <span className="block font-mono text-xs text-admin-fg-muted">{item.versionId}</span> : null}
                        {refusal ? (
                          <span className="mt-1 block text-xs text-red-700 dark:text-red-300" role="alert">
                            Cannot be included: {refusal.reasons.join(' ')}
                          </span>
                        ) : null}
                      </td>
                      <td className={tdClass}>
                        <StatusBadge status={item.status} />
                      </td>
                      <td className={tdClass}>
                        <label className="flex items-center gap-2 text-xs">
                          <input
                            type="checkbox"
                            checked={item.includeAnswerKey}
                            onChange={(e) => setItems((current) => current.map((i) => (i.versionId === item.versionId ? { ...i, includeAnswerKey: e.target.checked } : i)))}
                          />
                          Include verified key
                        </label>
                      </td>
                      <td className={tdClass}>
                        <div className="flex gap-1">
                          <Button variant="ghost" size="sm" aria-label={`Move ${item.title} up`} disabled={index === 0} onClick={() => move(index, -1)}>
                            Up
                          </Button>
                          <Button variant="ghost" size="sm" aria-label={`Move ${item.title} down`} disabled={index === items.length - 1} onClick={() => move(index, 1)}>
                            Down
                          </Button>
                          <Button variant="ghost" size="sm" aria-label={`Remove ${item.title}`} onClick={() => setItems((current) => current.filter((i) => i.versionId !== item.versionId))}>
                            Remove
                          </Button>
                        </div>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
            {items.length === 0 ? <p className="py-3 text-admin-fg-muted">Choose asset versions below. The order here is the order in the book.</p> : null}
          </div>

          <div className="grid gap-2 md:grid-cols-[1fr_auto]">
            <Label text="Add by version id (one per line or comma separated)">
              <input className={`${fieldClass} font-mono`} value={pasted} onChange={(e) => setPasted(e.target.value)} />
            </Label>
            <div className="flex items-end">
              <Button variant="outline" size="sm" disabled={!pasted.trim()} onClick={addPasted}>
                Add
              </Button>
            </div>
          </div>

          {checked ? (
            <div className="space-y-1">
              <p>
                <Badge variant={checked.ok ? 'success' : 'danger'}>{checked.ok ? 'ready to build' : `${checked.refused.length} item(s) refused`}</Badge>{' '}
                <span className="text-admin-fg-muted">{checked.items} version(s) checked</span>
              </p>
              {checked.warnings.map((w, index) => (
                <Notice key={`${index}|${w}`} tone="info">
                  {w}
                </Notice>
              ))}
            </div>
          ) : items.length > 0 ? (
            <p className="text-admin-fg-muted">Check the selection before building: the check names every version that cannot go into the book.</p>
          ) : null}

          <div className="flex flex-wrap gap-2">
            <Button
              variant="outline"
              size="sm"
              disabled={busy || items.length === 0}
              onClick={() =>
                void run(
                  async () => {
                    const result = await aiccLibraryApi.tutorBookPreflight(request());
                    setPre({ key: itemsKey, result });
                    return result;
                  },
                  (r) => (r.ok ? `All ${r.items} version(s) can go into the book.` : `${r.refused.length} of ${r.items} version(s) cannot go into the book: see the list.`),
                )
              }
            >
              Check selection
            </Button>
            <Button
              size="sm"
              disabled={busy || !canBuild}
              onClick={() =>
                void run(
                  () => aiccLibraryApi.buildTutorBook({ title: title.trim(), subtitle: subtitle.trim() || undefined, items: request(), format }),
                  (r) => `Built ${r.fileName}${r.fingerprint ? ` (fingerprint ${r.fingerprint.slice(0, 12)})` : ''}. The build is recorded below.`,
                ).then(() => builds.reload())
              }
            >
              Build Tutor Book
            </Button>
          </div>
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Choose asset versions</CardTitle>
          <CardDescription>
            Lists assets by the status of their current version. Choose &ldquo;any status&rdquo; to also find an asset whose published version has a newer draft: its published version can be added
            with its own button. Add the ones the book should contain.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          <form onSubmit={submit} className="grid gap-2 md:grid-cols-4">
            <Label text="Title or id">
              <input className={fieldClass} value={form.q} onChange={(e) => setForm((f) => ({ ...f, q: e.target.value }))} />
            </Label>
            <Label text="Skill">
              <select className={fieldClass} value={form.skill} onChange={(e) => setForm((f) => ({ ...f, skill: e.target.value }))}>
                <option value="">All skills</option>
                {SKILLS.map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
              </select>
            </Label>
            <Label text="Status of the current version">
              <select className={fieldClass} value={form.status} onChange={(e) => setForm((f) => ({ ...f, status: e.target.value }))}>
                <option value="">any status</option>
                {BOOK_STATUSES.map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
              </select>
            </Label>
            <div className="flex items-end">
              <Button type="submit" size="sm" disabled={search.loading}>
                Search
              </Button>
            </div>
          </form>
          {search.error ? <Notice tone="error">{search.error}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Title</th>
                  <th className={thClass}>Skill and type</th>
                  <th className={thClass}>Version</th>
                  <th className={thClass}>Approvals</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {rows.map((row) => (
                  <tr key={row.assetId}>
                    <td className={tdClass}>{row.title}</td>
                    <td className={tdClass}>
                      {row.skill} / {row.assetType}
                    </td>
                    <td className={tdClass}>
                      v{row.currentVersionNumber} <StatusBadge status={row.currentStatus} />
                    </td>
                    <td className={tdClass}>{row.approvalCount}</td>
                    <td className={tdClass}>
                      <div className="flex flex-wrap gap-1">
                        <Button
                          variant="outline"
                          size="sm"
                          disabled={items.some((i) => i.versionId === row.currentVersionId) || !(BOOK_STATUSES as readonly string[]).includes(row.currentStatus)}
                          onClick={() => add(row)}
                        >
                          {items.some((i) => i.versionId === row.currentVersionId) ? 'Added' : 'Add to book'}
                        </Button>
                        {publishedElsewhere(row) ? (
                          <Button
                            variant="outline"
                            size="sm"
                            disabled={items.some((i) => i.versionId === row.publishedVersionId)}
                            onClick={() => addVersion(row.publishedVersionId as string, row.title, 'published')}
                          >
                            {items.some((i) => i.versionId === row.publishedVersionId) ? 'Published version added' : 'Add published version'}
                          </Button>
                        ) : null}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!search.loading && rows.length === 0 ? <p className="py-3 text-admin-fg-muted">No assets match.</p> : null}
          </div>
          <div className="flex flex-wrap items-center gap-2">
            <Button variant="outline" size="sm" disabled={skip === 0 || search.loading} onClick={() => setSkip(Math.max(0, skip - PAGE))}>
              Previous
            </Button>
            <Button variant="outline" size="sm" disabled={skip + PAGE >= total || search.loading} onClick={() => setSkip(skip + PAGE)}>
              Next
            </Button>
            <span className="text-admin-fg-muted">{total === 0 ? '0 assets' : `${skip + 1} to ${Math.min(skip + PAGE, total)} of ${total}`}</span>
          </div>
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Earlier builds</CardTitle>
          <CardDescription>Every build is recorded with the exact versions and content hashes it used. The file itself is not stored: build again from the same versions to get the same book.</CardDescription>
        </CardHeader>
        <CardContent>
          {builds.error ? <Notice tone="error">{builds.error}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Book</th>
                  <th className={thClass}>Format</th>
                  <th className={thClass}>Assets</th>
                  <th className={thClass}>Answer keys</th>
                  <th className={thClass}>Fingerprint</th>
                  <th className={thClass}>Built</th>
                </tr>
              </thead>
              <tbody>
                {(builds.data?.items ?? []).map((b) => (
                  <tr key={b.id}>
                    <td className={tdClass}>
                      {b.title}
                      {b.subtitle ? <span className="block text-xs text-admin-fg-muted">{b.subtitle}</span> : null}
                    </td>
                    <td className={tdClass}>{b.format}</td>
                    <td className={tdClass}>{b.items}</td>
                    <td className={tdClass}>{b.answerKeySections}</td>
                    <td className={`${tdClass} font-mono text-xs`}>{b.bookFingerprint.slice(0, 16)}</td>
                    <td className={tdClass}>
                      {formatTime(b.builtAt)}
                      <span className="block text-xs text-admin-fg-muted">{b.builtBy}</span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {builds.data && builds.data.items.length === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No Tutor Book has been built yet.</p> : null}
          </div>
        </CardContent>
      </Card>
    </div>
  );
}
