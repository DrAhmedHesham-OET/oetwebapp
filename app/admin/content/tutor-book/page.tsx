'use client';

import { useCallback, useEffect, useState } from 'react';
import Link from 'next/link';
import { ArrowLeft, BookOpen, Headphones, Laptop, Megaphone, Plus, Trash2 } from 'lucide-react';
import { AdminSettingsLayout, SettingsSection } from '@/components/admin/layout/admin-settings-layout';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/admin/ui/button';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { NoBillingPermission } from '@/components/admin/billing/no-billing-permission';
import {
  adminListTutorBookUpdates,
  adminUpsertTutorBookUpdate,
  adminDeleteTutorBookUpdate,
  adminListTutorBookAudioScripts,
  adminUpsertTutorBookAudioScript,
  adminDeleteTutorBookAudioScript,
  type AdminTutorBookUpdate,
  type AdminTutorBookAudioScript,
} from '@/lib/api';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import { fetchTutorBookDigitalReservations, type TutorBookDigitalReservations } from '@/lib/api/tutor-book-offer';

/**
 * Locked future digital-access entitlements recorded by the learner Tutor Book "Digital edition coming soon" offer (owner brief
 * v1.2, 8 Dec 2026). Read-only: a row is written only when a £45 Tutor Book order placed from the offer is paid, one per learner.
 */
function DigitalReservationsSection() {
  const [data, setData] = useState<TutorBookDigitalReservations | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let active = true;
    fetchTutorBookDigitalReservations()
      .then((next) => {
        if (active) setData(next);
      })
      .catch((err) => {
        if (active) setError(err instanceof Error ? err.message : 'The reservations could not be loaded.');
      });
    return () => {
      active = false;
    };
  }, []);

  return (
    <SettingsSection
      title={<span className="inline-flex items-center gap-2"><Laptop className="h-4 w-4 text-[var(--admin-info)]" /> Digital edition reservations</span>}
      description={
        <>
          Learners who bought the £45 Tutor Book from the learner Tutor Book page. Their digital access stays locked until the
          digital edition is released. The headline, the offer switch and the release lock are in{' '}
          <Link className="underline" href="/admin/settings/tunables">All backend tunables</Link> (area Tutor Book);
          the price is the Tutor Book package in Billing &gt; Pricing.
        </>
      }
    >
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      {!data && !error ? <Skeleton className="h-24 w-full" /> : null}
      {data ? (
        <>
          <p className="text-sm text-admin-fg-default">
            <span className="font-semibold">{data.total}</span> reserved · offer {data.offerOpen ? 'open' : 'closed'} · digital edition{' '}
            {data.released ? 'released' : 'locked (coming soon)'}
          </p>
          {data.items.length === 0 ? (
            <p className="mt-4 text-sm text-admin-fg-muted">No reservations yet.</p>
          ) : (
            <div className="mt-4 overflow-x-auto">
              <table className="w-full text-left text-sm">
                <thead className="text-xs uppercase text-admin-fg-muted">
                  <tr>
                    <th className="py-2 pe-3">Learner</th>
                    <th className="py-2 pe-3">Paid</th>
                    <th className="py-2 pe-3">Order</th>
                    <th className="py-2 pe-3">Status</th>
                    <th className="py-2">Recorded</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-admin-border">
                  {data.items.map((row) => (
                    <tr key={row.id}>
                      <td className="py-2 pe-3">
                        <div className="font-semibold text-admin-fg-strong">{row.learnerName ?? row.userId}</div>
                        {row.learnerEmail ? <div className="text-xs text-admin-fg-muted">{row.learnerEmail}</div> : null}
                      </td>
                      <td className="py-2 pe-3 tabular-nums">{row.amountPaid} {row.currency}</td>
                      <td className="py-2 pe-3 font-mono text-xs">{row.quoteId}</td>
                      <td className="py-2 pe-3">{row.status}</td>
                      <td className="py-2 text-xs">{new Date(row.createdAt).toLocaleString()}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </>
      ) : null}
    </SettingsSection>
  );
}

type LoadState = 'loading' | 'success' | 'error';

export default function AdminTutorBookPage() {
  const { user } = useAuth();
  const canWriteCatalog = hasPermission(
    user?.adminPermissions,
    AdminPermission.BillingWrite,
    AdminPermission.BillingCatalogWrite,
  );

  const [updates, setUpdates] = useState<AdminTutorBookUpdate[]>([]);
  const [scripts, setScripts] = useState<AdminTutorBookAudioScript[]>([]);
  const [status, setStatus] = useState<LoadState>('loading');
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [saveMessage, setSaveMessage] = useState<string | null>(null);

  // Update editor state
  const [updateDraft, setUpdateDraft] = useState({
    id: '' as string,
    title: '',
    bodyMarkdown: '',
    audience: 'all',
    isPublished: true,
  });

  // Audio script editor state
  const [scriptDraft, setScriptDraft] = useState({
    id: '' as string,
    chapter: '',
    title: '',
    audioUrl: '',
    transcriptUrl: '',
    displayOrder: 0,
    isPublished: true,
  });

  const reload = useCallback(async () => {
    if (!canWriteCatalog) return;
    setStatus('loading');
    try {
      const [u, s] = await Promise.all([adminListTutorBookUpdates(), adminListTutorBookAudioScripts()]);
      setUpdates(u);
      setScripts(s);
      setStatus('success');
      setErrorMessage(null);
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Failed to load.');
      setStatus('error');
    }
  }, [canWriteCatalog]);

  useEffect(() => {
    void reload();
  }, [reload]);

  if (!user) return null;
  if (!canWriteCatalog) return <NoBillingPermission />;

  const handleSaveUpdate = async () => {
    setSaveMessage(null);
    try {
      await adminUpsertTutorBookUpdate({
        id: updateDraft.id || undefined,
        title: updateDraft.title,
        bodyMarkdown: updateDraft.bodyMarkdown,
        audience: updateDraft.audience,
        isPublished: updateDraft.isPublished,
      });
      setSaveMessage('Update saved.');
      setUpdateDraft({ id: '', title: '', bodyMarkdown: '', audience: 'all', isPublished: true });
      await reload();
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Save failed.');
    }
  };

  const handleSaveScript = async () => {
    setSaveMessage(null);
    try {
      await adminUpsertTutorBookAudioScript({
        id: scriptDraft.id || undefined,
        chapter: scriptDraft.chapter,
        title: scriptDraft.title,
        audioUrl: scriptDraft.audioUrl,
        transcriptUrl: scriptDraft.transcriptUrl || null,
        displayOrder: scriptDraft.displayOrder,
        isPublished: scriptDraft.isPublished,
      });
      setSaveMessage('Audio script saved.');
      setScriptDraft({ id: '', chapter: '', title: '', audioUrl: '', transcriptUrl: '', displayOrder: 0, isPublished: true });
      await reload();
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Save failed.');
    }
  };

  const handleEditUpdate = (row: AdminTutorBookUpdate) => {
    setUpdateDraft({ id: row.id, title: row.title, bodyMarkdown: row.bodyMarkdown, audience: row.audience, isPublished: row.isPublished });
  };

  const handleEditScript = (row: AdminTutorBookAudioScript) => {
    setScriptDraft({
      id: row.id,
      chapter: row.chapter,
      title: row.title,
      audioUrl: row.audioUrl,
      transcriptUrl: row.transcriptUrl ?? '',
      displayOrder: row.displayOrder,
      isPublished: row.isPublished,
    });
  };

  const handleDeleteUpdate = async (id: string) => {
    if (!confirm('Delete this Tutor Book update? This cannot be undone.')) return;
    try {
      await adminDeleteTutorBookUpdate(id);
      await reload();
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Delete failed.');
    }
  };

  const handleDeleteScript = async (id: string) => {
    if (!confirm('Delete this audio script? This cannot be undone.')) return;
    try {
      await adminDeleteTutorBookAudioScript(id);
      await reload();
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Delete failed.');
    }
  };

  return (
    <AdminSettingsLayout
      title="The Tutor Book"
      description="Manage recall updates and audio scripts surfaced inside the Tutor Book reader. Candidate access uses the runtime Support WhatsApp number."
      eyebrow="Content"
      breadcrumbs={[
        { label: 'Admin', href: '/admin' },
        { label: 'Content', href: '/admin/content' },
        { label: 'Tutor Book' },
      ]}
      icon={<BookOpen aria-hidden className="h-5 w-5" />}
      actions={
        <Button asChild variant="ghost" size="sm" startIcon={<ArrowLeft className="h-4 w-4" />}>
          <Link href="/admin">Back to Admin</Link>
        </Button>
      }
    >
      {errorMessage && <InlineAlert variant="error">{errorMessage}</InlineAlert>}
      {saveMessage && <InlineAlert variant="success">{saveMessage}</InlineAlert>}

      <SettingsSection
        title={<span className="inline-flex items-center gap-2"><Megaphone className="h-4 w-4 text-[var(--admin-warning)]" /> Updates feed</span>}
        description={<>Recall amendments, errata, new card additions. Audience = <code>all</code>, <code>medicine</code>, <code>nursing</code>, <code>pharmacy</code>.</>}
      >
        <div className="grid gap-4 md:grid-cols-2">
          <input className="w-full rounded-admin border border-admin-border bg-admin-bg-surface px-3 py-2 text-sm text-admin-fg-default" placeholder="Title" value={updateDraft.title} onChange={(e) => setUpdateDraft({ ...updateDraft, title: e.target.value })} />
          <select className="w-full rounded-admin border border-admin-border bg-admin-bg-surface px-3 py-2 text-sm text-admin-fg-default" value={updateDraft.audience} onChange={(e) => setUpdateDraft({ ...updateDraft, audience: e.target.value })}>
            <option value="all">All disciplines</option>
            <option value="medicine">Medicine</option>
            <option value="nursing">Nursing</option>
            <option value="pharmacy">Pharmacy</option>
          </select>
        </div>
        <textarea className="mt-3 w-full rounded-admin border border-admin-border bg-admin-bg-surface px-3 py-2 text-sm font-mono text-admin-fg-default" rows={5} placeholder="Body (Markdown)" value={updateDraft.bodyMarkdown} onChange={(e) => setUpdateDraft({ ...updateDraft, bodyMarkdown: e.target.value })} />
        <label className="mt-3 flex items-center gap-2 text-sm text-admin-fg-default">
          <input type="checkbox" checked={updateDraft.isPublished} onChange={(e) => setUpdateDraft({ ...updateDraft, isPublished: e.target.checked })} /> Published
        </label>
        <div className="mt-4 flex gap-2">
          <Button onClick={handleSaveUpdate} startIcon={<Plus className="h-4 w-4" />}>
            {updateDraft.id ? 'Update' : 'Create'}
          </Button>
          {updateDraft.id && (
            <Button variant="outline" onClick={() => setUpdateDraft({ id: '', title: '', bodyMarkdown: '', audience: 'all', isPublished: true })}>
              Cancel edit
            </Button>
          )}
        </div>

        {status === 'loading' ? (
          <Skeleton className="mt-6 h-32 w-full" />
        ) : (
          <ul className="mt-6 divide-y divide-admin-border">
            {updates.length === 0 ? (
              <li className="py-6 text-center text-sm text-admin-fg-muted">No updates yet.</li>
            ) : (
              updates.map((row) => (
                <li key={row.id} className="flex items-start justify-between gap-3 py-3">
                  <div>
                    <div className="font-semibold text-admin-fg-strong">{row.title}</div>
                    <div className="text-xs text-admin-fg-muted">{new Date(row.publishedAt).toLocaleString()} · {row.audience} · {row.isPublished ? 'published' : 'draft'}</div>
                    <p className="mt-1 text-sm text-admin-fg-default line-clamp-2">{row.bodyMarkdown}</p>
                  </div>
                  <div className="flex flex-none gap-2">
                    <Button size="sm" variant="outline" onClick={() => handleEditUpdate(row)}>Edit</Button>
                    <Button size="sm" variant="outline" onClick={() => handleDeleteUpdate(row.id)}>
                      <Trash2 className="h-3 w-3" />
                    </Button>
                  </div>
                </li>
              ))
            )}
          </ul>
        )}
      </SettingsSection>

      <SettingsSection
        title={<span className="inline-flex items-center gap-2"><Headphones className="h-4 w-4 text-[var(--admin-warning)]" /> Audio scripts</span>}
        description={<>Per-chapter MP3 + optional transcript URLs. Surfaced inside the reader&apos;s Audio Scripts tab.</>}
      >
        <div className="grid gap-3 md:grid-cols-2">
          <input className="w-full rounded-admin border border-admin-border bg-admin-bg-surface px-3 py-2 text-sm text-admin-fg-default" placeholder="Chapter (e.g. Listening 1)" value={scriptDraft.chapter} onChange={(e) => setScriptDraft({ ...scriptDraft, chapter: e.target.value })} />
          <input className="w-full rounded-admin border border-admin-border bg-admin-bg-surface px-3 py-2 text-sm text-admin-fg-default" placeholder="Title" value={scriptDraft.title} onChange={(e) => setScriptDraft({ ...scriptDraft, title: e.target.value })} />
          <input className="w-full rounded-admin border border-admin-border bg-admin-bg-surface px-3 py-2 text-sm text-admin-fg-default" placeholder="Audio URL" value={scriptDraft.audioUrl} onChange={(e) => setScriptDraft({ ...scriptDraft, audioUrl: e.target.value })} />
          <input className="w-full rounded-admin border border-admin-border bg-admin-bg-surface px-3 py-2 text-sm text-admin-fg-default" placeholder="Transcript URL (optional)" value={scriptDraft.transcriptUrl} onChange={(e) => setScriptDraft({ ...scriptDraft, transcriptUrl: e.target.value })} />
          <input type="number" min={0} className="w-full rounded-admin border border-admin-border bg-admin-bg-surface px-3 py-2 text-sm text-admin-fg-default" placeholder="Display order" value={scriptDraft.displayOrder} onChange={(e) => setScriptDraft({ ...scriptDraft, displayOrder: Number(e.target.value) || 0 })} />
        </div>
        <label className="mt-3 flex items-center gap-2 text-sm text-admin-fg-default">
          <input type="checkbox" checked={scriptDraft.isPublished} onChange={(e) => setScriptDraft({ ...scriptDraft, isPublished: e.target.checked })} /> Published
        </label>
        <div className="mt-4 flex gap-2">
          <Button onClick={handleSaveScript} startIcon={<Plus className="h-4 w-4" />}>
            {scriptDraft.id ? 'Update' : 'Create'}
          </Button>
          {scriptDraft.id && (
            <Button variant="outline" onClick={() => setScriptDraft({ id: '', chapter: '', title: '', audioUrl: '', transcriptUrl: '', displayOrder: 0, isPublished: true })}>
              Cancel edit
            </Button>
          )}
        </div>

        {status === 'loading' ? (
          <Skeleton className="mt-6 h-32 w-full" />
        ) : (
          <ul className="mt-6 divide-y divide-admin-border">
            {scripts.length === 0 ? (
              <li className="py-6 text-center text-sm text-admin-fg-muted">No audio scripts yet.</li>
            ) : (
              scripts.map((row) => (
                <li key={row.id} className="flex items-start justify-between gap-3 py-3">
                  <div className="min-w-0 flex-1">
                    <div className="font-semibold text-admin-fg-strong">{row.chapter}: {row.title}</div>
                    <div className="truncate text-xs text-admin-fg-muted">{row.audioUrl}</div>
                    <div className="text-xs text-admin-fg-muted">order #{row.displayOrder} · {row.isPublished ? 'published' : 'draft'}</div>
                  </div>
                  <div className="flex flex-none gap-2">
                    <Button size="sm" variant="outline" onClick={() => handleEditScript(row)}>Edit</Button>
                    <Button size="sm" variant="outline" onClick={() => handleDeleteScript(row.id)}>
                      <Trash2 className="h-3 w-3" />
                    </Button>
                  </div>
                </li>
              ))
            )}
          </ul>
        )}
      </SettingsSection>

      <DigitalReservationsSection />
    </AdminSettingsLayout>
  );
}
