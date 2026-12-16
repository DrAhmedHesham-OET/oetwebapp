'use client';

/**
 * Independent video libraries (owner brief 9 Dec 2026: Physiotherapy as its own library; 15 Dec 2026: the eight Modified
 * Allied Health professions too, with a "Several professions" tab that shares, removes or replaces one item across chosen
 * libraries or all of them).
 *
 * A library holds its own items (videos tagged with its scope, materials folders for its profession) plus items
 * copied or added from another library BY ID, so a video's id never changes. This page copies in bulk (preview
 * first, idempotent, an excluded collection always wins) and adds or removes single collections, videos,
 * materials folders and files. No code change, no per-plan list, no per-learner special case.
 */

import { useCallback, useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { Loader2, Plus, Minus, FolderOpen, FileText } from 'lucide-react';
import { AdminOperationsLayout } from '@/components/admin/layout/admin-operations-layout';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Button } from '@/components/admin/ui/button';
import { Badge } from '@/components/admin/ui/badge';
import { Input } from '@/components/admin/ui/input';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { EmptyState } from '@/components/admin/ui/empty-state';
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from '@/components/admin/ui/alert-dialog';
import { Toast } from '@/components/ui/alert';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import { useCurrentUser } from '@/lib/hooks/use-current-user';
import {
  adminAddLibraryItem,
  adminAddLibraryItemToMany,
  adminBrowseLibraryMaterials,
  adminCopyToLibraries,
  adminCopyToLibrary,
  adminListLibraries,
  adminListLibraryCollections,
  adminListLibraryVideos,
  adminRemoveLibraryItem,
  adminRemoveLibraryItemFromMany,
  adminReplaceLibraryItemInMany,
  type LibraryCollection,
  type LibraryCopyRequest,
  type LibraryCopyResult,
  type LibraryItemKind,
  type LibraryItemResult,
  type LibraryMaterials,
  type LibraryMultiResult,
  type LibrarySummary,
  type LibraryVideoPage,
} from '@/lib/api/video-library';

type Tab = 'copy' | 'several' | 'collections' | 'videos' | 'materials';

const TABS: Array<{ id: Tab; label: string }> = [
  { id: 'copy', label: 'Copy from another library' },
  { id: 'several', label: 'Several professions' },
  { id: 'collections', label: 'Collections' },
  { id: 'videos', label: 'Videos' },
  { id: 'materials', label: 'Materials' },
];

const CORE_SCOPES = ['FULL_MEDICINE', 'FULL_NURSING', 'FULL_PHARMACY'];

const SOURCE_OPTIONS = [
  { value: 'FULL_MEDICINE', label: 'Medicine: Full Course' },
  { value: 'FULL_NURSING', label: 'Nursing: Full Course' },
  { value: 'FULL_PHARMACY', label: 'Pharmacy: Full Course' },
  { value: 'CRASH', label: 'Crash / Fast-Track' },
];

const SUBTEST_OPTIONS = [
  { value: 'writing', label: 'Writing' },
  { value: 'speaking', label: 'Speaking' },
  { value: 'listening', label: 'Listening' },
  { value: 'reading', label: 'Reading' },
];

const VIDEO_FILTER_OPTIONS = [
  { value: 'in', label: 'In this library' },
  { value: 'out', label: 'Not in this library' },
  { value: 'member', label: 'Added from another library' },
  { value: 'native', label: 'Native to this library' },
];

type CollectionChoice = '' | 'only' | 'exclude';

function collectionChoiceRequest(choices: Record<string, CollectionChoice>) {
  const only = Object.entries(choices).filter(([, v]) => v === 'only').map(([id]) => id);
  const exclude = Object.entries(choices).filter(([, v]) => v === 'exclude').map(([id]) => id);
  return {
    collectionIds: only.length > 0 ? only : undefined,
    excludeCollectionIds: exclude.length > 0 ? exclude : undefined,
  };
}

function errorMessage(err: unknown, fallback: string): string {
  return err instanceof Error && err.message ? err.message : fallback;
}

const PAGE_SIZE = 50;

export default function AdminVideoLibrariesPage() {
  const { user } = useCurrentUser();
  const canWrite = hasPermission(user?.adminPermissions, AdminPermission.ContentWrite);

  const [libraries, setLibraries] = useState<LibrarySummary[]>([]);
  const [loadingLibraries, setLoadingLibraries] = useState(true);
  const [scope, setScope] = useState('');
  const [tab, setTab] = useState<Tab>('copy');
  const [toast, setToast] = useState<{ variant: 'success' | 'error'; message: string } | null>(null);

  const summary = libraries.find((l) => l.scope === scope) ?? null;

  const loadLibraries = useCallback(async () => {
    try {
      const list = await adminListLibraries();
      setLibraries(list);
      setScope((current) => current || list[0]?.scope || '');
    } catch (err) {
      setToast({ variant: 'error', message: errorMessage(err, 'Failed to load libraries.') });
    } finally {
      setLoadingLibraries(false);
    }
  }, []);

  useEffect(() => {
    void loadLibraries();
  }, [loadLibraries]);

  return (
    <>
      <AdminOperationsLayout
        eyebrow="Content"
        title="Independent video libraries"
        description="Each library holds its own videos and materials plus items copied or added from another library by id. Learners on that library's plans see exactly this set, and nothing else."
        breadcrumbs={[
          { label: 'Admin', href: '/admin' },
          { label: 'Content', href: '/admin/content' },
          { label: 'Video Library', href: '/admin/content/videos' },
          { label: 'Libraries' },
        ]}
      >
        {loadingLibraries ? (
          <div className="flex items-center gap-2 py-10 text-sm text-admin-fg-muted">
            <Loader2 className="h-4 w-4 animate-spin" /> Loading libraries…
          </div>
        ) : !summary ? (
          <Card>
            <CardContent className="p-5">
              <EmptyState title="No independent libraries" description="No library scope is configured on the server." />
            </CardContent>
          </Card>
        ) : (
          <div className="space-y-4">
            <Card>
              <CardContent className="space-y-3 p-4">
                <div className="flex flex-wrap items-end gap-4">
                  {libraries.length > 1 ? (
                    <NativeSelect
                      label="Library"
                      value={scope}
                      onChange={(e) => setScope(e.target.value)}
                      options={libraries.map((l) => ({ value: l.scope, label: l.label }))}
                      wrapperClassName="max-w-xs"
                    />
                  ) : (
                    <div>
                      <p className="text-xs text-admin-fg-muted">Library</p>
                      <p className="text-base font-bold text-admin-fg-strong">{summary.label}</p>
                    </div>
                  )}
                  <dl className="grid flex-1 grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-6">
                    <Stat label="Collections" value={summary.counts.collections} />
                    <Stat label="Added videos" value={summary.counts.videos} />
                    <Stat label="Native videos (published)" value={summary.counts.nativeVideosPublished} />
                    <Stat label="Native videos (not published)" value={summary.counts.nativeVideosNotPublished} />
                    <Stat label="Material folders added" value={summary.counts.materialFolders} />
                    <Stat label="Material files added" value={summary.counts.materialFiles} />
                  </dl>
                </div>
                <p className="text-xs text-admin-fg-muted">
                  Native videos are tagged <code>{summary.scope}</code> in the video&apos;s Access step; publish a library&apos;s own
                  videos and materials from{' '}
                  <Link href="/admin/content/videos" className="font-semibold underline">Videos</Link> and{' '}
                  <Link href="/admin/content/materials" className="font-semibold underline">Materials</Link>. Added items keep their
                  own ids and stay editable in their home library. Medicine, Nursing and Pharmacy keep their own course libraries.
                </p>
              </CardContent>
            </Card>

            <div role="group" aria-label="Library tools" className="flex flex-wrap gap-2">
              {TABS.map((t) => (
                <Button
                  key={t.id}
                  aria-pressed={tab === t.id}
                  size="sm"
                  variant={tab === t.id ? 'primary' : 'outline'}
                  onClick={() => setTab(t.id)}
                >
                  {t.label}
                </Button>
              ))}
            </div>

            {tab === 'copy' ? (
              <CopyPanel scope={scope} canWrite={canWrite} onDone={loadLibraries} setToast={setToast} />
            ) : tab === 'several' ? (
              <SeveralPanel libraries={libraries} canWrite={canWrite} onDone={loadLibraries} setToast={setToast} />
            ) : tab === 'collections' ? (
              <CollectionsPanel scope={scope} canWrite={canWrite} onChanged={loadLibraries} setToast={setToast} />
            ) : tab === 'videos' ? (
              <VideosPanel scope={scope} canWrite={canWrite} onChanged={loadLibraries} setToast={setToast} />
            ) : (
              <MaterialsPanel scope={scope} canWrite={canWrite} onChanged={loadLibraries} setToast={setToast} />
            )}
          </div>
        )}
      </AdminOperationsLayout>

      {toast ? (
        <Toast
          variant={toast.variant}
          message={toast.message}
          duration={toast.variant === 'error' ? 12000 : 5000}
          onClose={() => setToast(null)}
        />
      ) : null}
    </>
  );
}

type SetToast = (toast: { variant: 'success' | 'error'; message: string }) => void;

function Stat({ label, value }: { label: string; value: number }) {
  return (
    <div className="rounded-admin border border-admin-border bg-admin-bg-subtle px-3 py-2">
      <dt className="text-xs text-admin-fg-muted">{label}</dt>
      <dd className="text-lg font-bold text-admin-fg-strong">{value}</dd>
    </div>
  );
}

// Copy

function CopyPanel({
  scope,
  canWrite,
  onDone,
  setToast,
}: {
  scope: string;
  canWrite: boolean;
  onDone: () => Promise<void>;
  setToast: SetToast;
}) {
  const [sourceScope, setSourceScope] = useState('FULL_MEDICINE');
  const [subtest, setSubtest] = useState('writing');
  const [collections, setCollections] = useState<LibraryCollection[]>([]);
  const [choices, setChoices] = useState<Record<string, CollectionChoice>>({});
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [previewState, setPreviewState] = useState<{ key: string; result: LibraryCopyResult } | null>(null);
  const [confirmOpen, setConfirmOpen] = useState(false);

  useEffect(() => {
    let cancelled = false;
    setLoading(true);
    adminListLibraryCollections(scope)
      .then((list) => {
        if (!cancelled) setCollections(list);
      })
      .catch((err) => setToast({ variant: 'error', message: errorMessage(err, 'Failed to load collections.') }))
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [scope, setToast]);

  const request = useMemo<LibraryCopyRequest>(
    () => ({ sourceScope, subtest: subtest || undefined, ...collectionChoiceRequest(choices) }),
    [sourceScope, subtest, choices],
  );

  // Any change to the options makes the previous preview stale: it must be re-run before applying.
  const requestKey = JSON.stringify(request);
  const preview = previewState && previewState.key === requestKey ? previewState.result : null;

  async function run(dryRun: boolean) {
    setBusy(true);
    try {
      const result = await adminCopyToLibrary(scope, { ...request, dryRun });
      setPreviewState({ key: requestKey, result });
      if (!dryRun) {
        setToast({
          variant: 'success',
          message: `Copied: ${result.videosAdded} video${result.videosAdded === 1 ? '' : 's'} and ${result.collectionsAdded} collection${result.collectionsAdded === 1 ? '' : 's'} added (${result.videosAlreadyIn} already in).`,
        });
        await onDone();
      }
    } catch (err) {
      setToast({ variant: 'error', message: errorMessage(err, dryRun ? 'Preview failed.' : 'Copy failed.') });
    } finally {
      setBusy(false);
      setConfirmOpen(false);
    }
  }

  return (
    <Card>
      <CardContent className="space-y-4 p-4">
        <p className="text-sm text-admin-fg-muted">
          Copies the <strong>published</strong> videos and their collections from another library into this one, by id. Run
          the preview first: nothing is written until you apply. Running it again adds only what is missing. A collection you
          mark &ldquo;Leave out&rdquo; is never copied, even if another collection lists the same video. A video that is in no
          published collection is not copied; add it from the Videos tab.
        </p>

        <div className="grid gap-3 sm:grid-cols-2">
          <NativeSelect
            label="Copy from"
            value={sourceScope}
            onChange={(e) => setSourceScope(e.target.value)}
            options={SOURCE_OPTIONS}
          />
          <NativeSelect
            label="Subtest"
            value={subtest}
            onChange={(e) => setSubtest(e.target.value)}
            placeholder="All subtests"
            options={SUBTEST_OPTIONS}
          />
        </div>

        <div className="space-y-2">
          <h3 className="text-sm font-bold text-admin-fg-strong">Collections</h3>
          <p className="text-xs text-admin-fg-muted">
            Default copies every collection that holds matching videos. Choose &ldquo;Only&rdquo; on one or more to copy just
            those, or &ldquo;Leave out&rdquo; to skip a collection (for example the Batch 1 Sessions).
          </p>
          {loading ? (
            <div className="flex items-center gap-2 py-4 text-sm text-admin-fg-muted">
              <Loader2 className="h-4 w-4 animate-spin" /> Loading collections…
            </div>
          ) : collections.length === 0 ? (
            <p className="text-sm text-admin-fg-muted">No collections.</p>
          ) : (
            <CollectionChoiceList
              collections={collections}
              choices={choices}
              onChoose={(id, choice) => setChoices((prev) => ({ ...prev, [id]: choice }))}
              showInLibrary
            />
          )}
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <Button variant="outline" disabled={busy} onClick={() => void run(true)}>
            {busy ? <Loader2 className="mr-1 h-4 w-4 animate-spin" /> : null} Preview copy
          </Button>
          {canWrite ? (
            <Button variant="primary" disabled={busy || !preview || !preview.dryRun} onClick={() => setConfirmOpen(true)}>
              Apply copy
            </Button>
          ) : null}
          {!preview ? <span className="text-xs text-admin-fg-muted">Run the preview to enable Apply.</span> : null}
        </div>

        {preview ? <CopyResultView result={preview} /> : null}
      </CardContent>

      <AlertDialog open={confirmOpen} onOpenChange={setConfirmOpen}>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Apply this copy?</AlertDialogTitle>
            <AlertDialogDescription>
              {preview
                ? `${preview.videosAdded} video${preview.videosAdded === 1 ? '' : 's'} and ${preview.collectionsAdded} collection${preview.collectionsAdded === 1 ? '' : 's'} will be added to this library. Learners on its plans will see them straight away. Nothing is changed in the source library, and you can remove any item afterwards.`
                : ''}
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel disabled={busy}>Cancel</AlertDialogCancel>
            <AlertDialogAction
              disabled={busy}
              onClick={(e) => {
                e.preventDefault();
                void run(false);
              }}
            >
              Apply copy
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </Card>
  );
}

function CollectionChoiceList({
  collections,
  choices,
  onChoose,
  showInLibrary = false,
}: {
  collections: LibraryCollection[];
  choices: Record<string, CollectionChoice>;
  onChoose: (id: string, choice: CollectionChoice) => void;
  showInLibrary?: boolean;
}) {
  return (
    <ul className="max-h-80 divide-y divide-admin-border overflow-y-auto rounded-admin border border-admin-border">
      {collections.map((c) => (
        <li key={c.id} className="flex flex-wrap items-center gap-3 px-3 py-2">
          <div className="min-w-0 flex-1">
            <p className="truncate text-sm font-semibold text-admin-fg-strong">{c.title}</p>
            <p className="text-xs text-admin-fg-muted">
              {c.status} · {c.videos} video{c.videos === 1 ? '' : 's'} ({c.publishedVideos} published)
              {showInLibrary && c.inLibrary ? ' · already in this library' : ''}
            </p>
          </div>
          <NativeSelect
            aria-label={`Copy choice for ${c.title}`}
            value={choices[c.id] ?? ''}
            onChange={(e) => onChoose(c.id, e.target.value as CollectionChoice)}
            options={[
              { value: '', label: 'Default' },
              { value: 'only', label: 'Only copy this' },
              { value: 'exclude', label: 'Leave out' },
            ]}
            wrapperClassName="w-44"
          />
        </li>
      ))}
    </ul>
  );
}

function CopyResultView({ result }: { result: LibraryCopyResult }) {
  return (
    <div className="space-y-3 rounded-admin border border-admin-border bg-admin-bg-subtle p-3">
      <p className="text-sm font-semibold text-admin-fg-strong">
        {result.dryRun ? 'Preview: nothing has been written' : 'Applied'}
      </p>
      <dl className="grid grid-cols-2 gap-2 sm:grid-cols-4">
        <Stat label="Videos to add" value={result.videosAdded} />
        <Stat label="Videos already in" value={result.videosAlreadyIn} />
        <Stat label="Videos left out" value={result.videosExcluded} />
        <Stat label="Collections to add" value={result.collectionsAdded} />
      </dl>
      {result.excludedCollectionTitles.length > 0 ? (
        <p className="text-xs text-admin-fg-muted">Left out: {result.excludedCollectionTitles.join(', ')}</p>
      ) : null}
      {result.collections.length > 0 ? (
        <ul className="divide-y divide-admin-border rounded-admin border border-admin-border bg-admin-bg-surface text-sm">
          {result.collections.map((c) => (
            <li key={c.id} className="flex items-center justify-between gap-3 px-3 py-1.5">
              <span className="truncate">{c.title}</span>
              <span className="shrink-0 text-xs text-admin-fg-muted">
                {c.videos} video{c.videos === 1 ? '' : 's'} · {c.action}
              </span>
            </li>
          ))}
        </ul>
      ) : null}
    </div>
  );
}

// Several professions at once

type SeveralAction = 'add' | 'remove' | 'replace' | 'copy';

const SEVERAL_ACTIONS: Array<{ value: SeveralAction; label: string }> = [
  { value: 'add', label: 'Share an item' },
  { value: 'remove', label: 'Remove an item' },
  { value: 'replace', label: 'Replace one item with another' },
  { value: 'copy', label: 'Copy published videos from a library' },
];

function SeveralPanel({
  libraries,
  canWrite,
  onDone,
  setToast,
}: {
  libraries: LibrarySummary[];
  canWrite: boolean;
  onDone: () => Promise<void>;
  setToast: SetToast;
}) {
  const [allProfessions, setAllProfessions] = useState(false);
  const [allIndependent, setAllIndependent] = useState(false);
  const [picked, setPicked] = useState<string[]>([]);
  const [action, setAction] = useState<SeveralAction>('add');
  const [kind, setKind] = useState<'collection' | 'video'>('collection');
  const [known, setKnown] = useState<Record<string, string>>({});
  const [videoQuery, setVideoQuery] = useState('');
  const [itemId, setItemId] = useState('');
  const [removeId, setRemoveId] = useState('');
  const [sourceScope, setSourceScope] = useState('FULL_MEDICINE');
  const [subtest, setSubtest] = useState('writing');
  const [copyCollections, setCopyCollections] = useState<LibraryCollection[]>([]);
  const [copyChoices, setCopyChoices] = useState<Record<string, CollectionChoice>>({});
  const [busy, setBusy] = useState(false);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [itemResults, setItemResults] = useState<LibraryMultiResult<LibraryItemResult> | null>(null);
  const [copyPreview, setCopyPreview] = useState<LibraryMultiResult<LibraryCopyResult> | null>(null);

  const anyScope = libraries[0]?.scope ?? '';
  // Medicine, Nursing and Pharmacy are libraries a shared item can be added to, but only the other nine are independent libraries.
  const independent = libraries.filter((l) => !CORE_SCOPES.includes(l.scope));
  const everything = allProfessions || allIndependent;
  const targets = allProfessions ? libraries.map((l) => l.scope) : allIndependent ? independent.map((l) => l.scope) : picked;
  const target = allProfessions
    ? { allProfessions: true }
    : allIndependent
      ? { allIndependentLibraries: true }
      : { scopes: picked };

  // Collections are all listed once; videos are searched by title and accumulate so two can be picked for a replace.
  useEffect(() => {
    if (kind !== 'collection' || !anyScope) return;
    let cancelled = false;
    adminListLibraryCollections(anyScope)
      .then((list) => {
        if (!cancelled) setKnown(Object.fromEntries(list.map((c) => [c.id, c.title])));
      })
      .catch((err) => setToast({ variant: 'error', message: errorMessage(err, 'Failed to load collections.') }));
    return () => {
      cancelled = true;
    };
  }, [kind, anyScope, setToast]);

  useEffect(() => {
    if (action !== 'copy' || !anyScope) return;
    let cancelled = false;
    adminListLibraryCollections(anyScope)
      .then((list) => {
        if (!cancelled) setCopyCollections(list);
      })
      .catch((err) => setToast({ variant: 'error', message: errorMessage(err, 'Failed to load collections.') }));
    return () => {
      cancelled = true;
    };
  }, [action, anyScope, setToast]);

  function changeKind(next: 'collection' | 'video') {
    setKind(next);
    setKnown({});
    setItemId('');
    setRemoveId('');
  }

  async function searchVideos() {
    try {
      const page = await adminListLibraryVideos(anyScope, { q: videoQuery.trim(), pageSize: 30 });
      setKnown((prev) => ({ ...prev, ...Object.fromEntries(page.items.map((v) => [v.id, v.title])) }));
    } catch (err) {
      setToast({ variant: 'error', message: errorMessage(err, 'Video search failed.') });
    }
  }

  function clearResults() {
    setItemResults(null);
    setCopyPreview(null);
  }

  const itemOptions = Object.entries(known).map(([value, label]) => ({ value, label }));
  const needsItem = action !== 'copy';
  const ready =
    targets.length > 0
    && (!needsItem || itemId !== '')
    && (action !== 'replace' || (removeId !== '' && removeId !== itemId));

  async function run(dryRun: boolean) {
    setBusy(true);
    try {
      if (action === 'copy') {
        const result = await adminCopyToLibraries({
          ...target,
          sourceScope,
          subtest: subtest || undefined,
          ...collectionChoiceRequest(copyChoices),
          dryRun,
        });
        setCopyPreview(result);
        if (!dryRun) {
          setToast({ variant: 'success', message: `Copy applied to ${result.libraries.length} librar${result.libraries.length === 1 ? 'y' : 'ies'}.` });
          await onDone();
        }
        return;
      }
      const result =
        action === 'add'
          ? await adminAddLibraryItemToMany({ ...target, kind, itemId })
          : action === 'remove'
            ? await adminRemoveLibraryItemFromMany({ ...target, kind, itemId })
            : await adminReplaceLibraryItemInMany({ ...target, kind, removeItemId: removeId, addItemId: itemId });
      setItemResults(result);
      setToast({
        variant: 'success',
        message: `Done for ${result.libraries.length} librar${result.libraries.length === 1 ? 'y' : 'ies'}; ${result.libraries.filter((l) => l.result.changed).length} changed.`,
      });
      await onDone();
    } catch (err) {
      setToast({ variant: 'error', message: errorMessage(err, 'The change failed. It is safe to run it again.') });
    } finally {
      setBusy(false);
      setConfirmOpen(false);
    }
  }

  const copyPreviewReady = action === 'copy' && copyPreview !== null && copyPreview.libraries.every((l) => l.result.dryRun);

  return (
    <Card>
      <CardContent className="space-y-4 p-4">
        <p className="text-sm text-admin-fg-muted">
          Share, remove or replace one collection or video in several profession libraries in one step. &ldquo;All professions&rdquo;
          covers all 12 OET professions; &ldquo;All independent libraries&rdquo; covers the nine independent libraries only
          (Physiotherapy and the eight Modified Allied Health professions). Items are added by id, so nothing is uploaded twice.
          Each library is changed and recorded separately, and every step can be repeated safely. A library that already holds a
          video itself is left as it is. Replace changes only the libraries that hold the item being taken out. Nursing G9 and
          independent library videos stay with their own course and are not shared.
        </p>

        <fieldset className="space-y-2">
          <legend className="text-sm font-bold text-admin-fg-strong">Libraries</legend>
          <label className="flex items-center gap-2 text-sm font-semibold text-admin-fg-strong">
            <input
              type="checkbox"
              checked={allProfessions}
              onChange={(e) => {
                setAllProfessions(e.target.checked);
                if (e.target.checked) setAllIndependent(false);
                clearResults();
              }}
            />
            All professions (all {libraries.length} OET professions)
          </label>
          <label className="flex items-center gap-2 text-sm font-semibold text-admin-fg-strong">
            <input
              type="checkbox"
              checked={allIndependent}
              disabled={allProfessions}
              onChange={(e) => {
                setAllIndependent(e.target.checked);
                clearResults();
              }}
            />
            All independent libraries ({independent.length} libraries)
          </label>
          <div className="grid gap-1 sm:grid-cols-2 lg:grid-cols-3">
            {libraries.map((l) => (
              <label key={l.scope} className="flex items-center gap-2 text-sm text-admin-fg">
                <input
                  type="checkbox"
                  disabled={everything}
                  checked={allProfessions || (allIndependent && !CORE_SCOPES.includes(l.scope)) || picked.includes(l.scope)}
                  onChange={(e) => {
                    setPicked((prev) => (e.target.checked ? [...prev, l.scope] : prev.filter((x) => x !== l.scope)));
                    clearResults();
                  }}
                />
                {l.label}
              </label>
            ))}
          </div>
        </fieldset>

        <div className="grid gap-3 sm:grid-cols-2">
          <NativeSelect
            label="What to do"
            value={action}
            onChange={(e) => {
              setAction(e.target.value as SeveralAction);
              clearResults();
            }}
            options={SEVERAL_ACTIONS}
          />
          {action === 'copy' ? (
            <>
              <NativeSelect
                label="Copy from"
                value={sourceScope}
                onChange={(e) => {
                  setSourceScope(e.target.value);
                  clearResults();
                }}
                options={SOURCE_OPTIONS}
              />
              <NativeSelect
                label="Subtest"
                value={subtest}
                onChange={(e) => {
                  setSubtest(e.target.value);
                  clearResults();
                }}
                placeholder="All subtests"
                options={SUBTEST_OPTIONS}
              />
            </>
          ) : (
            <NativeSelect
              label="Item type"
              value={kind}
              onChange={(e) => changeKind(e.target.value as 'collection' | 'video')}
              options={[
                { value: 'collection', label: 'Collection (brings its videos)' },
                { value: 'video', label: 'Single video' },
              ]}
            />
          )}
        </div>

        {action === 'copy' && copyCollections.length > 0 ? (
          <div className="space-y-2">
            <h3 className="text-sm font-bold text-admin-fg-strong">Collections</h3>
            <p className="text-xs text-admin-fg-muted">
              Default copies every collection that holds matching videos. Choose &ldquo;Only&rdquo; on one or more to copy just
              those, or &ldquo;Leave out&rdquo; to skip a collection.
            </p>
            <CollectionChoiceList
              collections={copyCollections}
              choices={copyChoices}
              onChoose={(id, choice) => {
                setCopyChoices((prev) => ({ ...prev, [id]: choice }));
                clearResults();
              }}
            />
          </div>
        ) : null}

        {needsItem ? (
          <div className="space-y-3">
            {kind === 'video' ? (
              <div className="flex flex-wrap items-end gap-2">
                <Input
                  label="Find videos by title"
                  value={videoQuery}
                  onChange={(e) => setVideoQuery(e.target.value)}
                  wrapperClassName="max-w-sm"
                />
                <Button variant="outline" onClick={() => void searchVideos()}>Search</Button>
              </div>
            ) : null}
            {action === 'replace' ? (
              <NativeSelect
                label="Item to take out"
                value={removeId}
                onChange={(e) => {
                  setRemoveId(e.target.value);
                  clearResults();
                }}
                placeholder={itemOptions.length === 0 ? 'Search first' : 'Choose an item'}
                options={itemOptions}
              />
            ) : null}
            <NativeSelect
              label={action === 'replace' ? 'Item to put in' : action === 'add' ? 'Item to share' : 'Item to remove'}
              value={itemId}
              onChange={(e) => {
                setItemId(e.target.value);
                clearResults();
              }}
              placeholder={itemOptions.length === 0 ? 'Search first' : 'Choose an item'}
              options={itemOptions}
            />
          </div>
        ) : null}

        <div className="flex flex-wrap items-center gap-2">
          {action === 'copy' ? (
            <Button variant="outline" disabled={busy || !ready} onClick={() => void run(true)}>
              {busy ? <Loader2 className="mr-1 h-4 w-4 animate-spin" /> : null} Preview copy
            </Button>
          ) : null}
          {canWrite ? (
            <Button
              variant="primary"
              disabled={busy || !ready || (action === 'copy' && !copyPreviewReady)}
              onClick={() => setConfirmOpen(true)}
            >
              {action === 'copy' ? 'Apply copy' : 'Apply'}
            </Button>
          ) : null}
          {targets.length === 0 ? <span className="text-xs text-admin-fg-muted">Choose at least one library.</span> : null}
        </div>

        {copyPreview ? (
          <ul className="divide-y divide-admin-border rounded-admin border border-admin-border bg-admin-bg-subtle text-sm">
            {copyPreview.libraries.map((l) => (
              <li key={l.scope} className="flex flex-wrap items-center justify-between gap-2 px-3 py-1.5">
                <span className="font-semibold text-admin-fg-strong">{l.label}</span>
                <span className="text-xs text-admin-fg-muted">
                  {l.result.dryRun ? 'Preview' : 'Applied'}: {l.result.videosAdded} video{l.result.videosAdded === 1 ? '' : 's'} and{' '}
                  {l.result.collectionsAdded} collection{l.result.collectionsAdded === 1 ? '' : 's'} to add,{' '}
                  {l.result.videosAlreadyIn} already in
                </span>
              </li>
            ))}
          </ul>
        ) : null}
        {itemResults ? (
          <ul className="divide-y divide-admin-border rounded-admin border border-admin-border bg-admin-bg-subtle text-sm">
            {itemResults.libraries.map((l) => (
              <li key={l.scope} className="flex flex-wrap items-center justify-between gap-2 px-3 py-1.5">
                <span className="font-semibold text-admin-fg-strong">{l.label}</span>
                <span className="text-xs text-admin-fg-muted">
                  {l.result.changed ? `Changed (${l.result.videosAffected} video${l.result.videosAffected === 1 ? '' : 's'})` : 'No change needed'}
                </span>
              </li>
            ))}
          </ul>
        ) : null}
      </CardContent>

      <AlertDialog open={confirmOpen} onOpenChange={setConfirmOpen}>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Apply to {targets.length} librar{targets.length === 1 ? 'y' : 'ies'}?</AlertDialogTitle>
            <AlertDialogDescription>
              Learners of {allProfessions ? 'all 12 professions' : allIndependent ? 'the nine independent libraries' : 'the chosen professions'} see the change straight away.
              Nothing is changed in the item&apos;s home library, and it can be undone from this tab.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel disabled={busy}>Cancel</AlertDialogCancel>
            <AlertDialogAction
              disabled={busy}
              onClick={(e) => {
                e.preventDefault();
                void run(false);
              }}
            >
              Apply
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </Card>
  );
}

// Collections

function CollectionsPanel({
  scope,
  canWrite,
  onChanged,
  setToast,
}: {
  scope: string;
  canWrite: boolean;
  onChanged: () => Promise<void>;
  setToast: SetToast;
}) {
  const [items, setItems] = useState<LibraryCollection[]>([]);
  const [loading, setLoading] = useState(true);
  const [busyId, setBusyId] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      setItems(await adminListLibraryCollections(scope));
    } catch (err) {
      setToast({ variant: 'error', message: errorMessage(err, 'Failed to load collections.') });
    } finally {
      setLoading(false);
    }
  }, [scope, setToast]);

  useEffect(() => {
    void load();
  }, [load]);

  async function toggle(collection: LibraryCollection) {
    setBusyId(collection.id);
    try {
      const result = collection.inLibrary
        ? await adminRemoveLibraryItem(scope, { kind: 'collection', itemId: collection.id, includeContents: true })
        : await adminAddLibraryItem(scope, { kind: 'collection', itemId: collection.id });
      setToast({
        variant: 'success',
        message: `${collection.inLibrary ? 'Removed' : 'Added'} "${collection.title}" (${result.videosAffected} video${result.videosAffected === 1 ? '' : 's'}).`,
      });
      await Promise.all([load(), onChanged()]);
    } catch (err) {
      setToast({ variant: 'error', message: errorMessage(err, 'Update failed.') });
    } finally {
      setBusyId(null);
    }
  }

  return (
    <Card>
      <CardContent className="p-4">
        {loading ? (
          <div className="flex items-center gap-2 py-6 text-sm text-admin-fg-muted">
            <Loader2 className="h-4 w-4 animate-spin" /> Loading collections…
          </div>
        ) : items.length === 0 ? (
          <EmptyState title="No collections" description="There are no video collections yet." />
        ) : (
          <ul className="divide-y divide-admin-border">
            {items.map((c) => (
              <li key={c.id} className="flex flex-wrap items-center gap-3 py-2">
                <div className="min-w-0 flex-1">
                  <p className="truncate text-sm font-semibold text-admin-fg-strong">{c.title}</p>
                  <p className="text-xs text-admin-fg-muted">
                    {c.status} · {c.videos} video{c.videos === 1 ? '' : 's'} · {c.publishedVideos} published · {c.nativeVideos} native ·{' '}
                    {c.memberVideos} added
                  </p>
                </div>
                {c.inLibrary ? <Badge variant="success" size="sm">In library</Badge> : <Badge variant="muted" size="sm">Not in library</Badge>}
                {canWrite ? (
                  <Button
                    size="sm"
                    variant={c.inLibrary ? 'outline' : 'primary'}
                    disabled={busyId === c.id}
                    onClick={() => void toggle(c)}
                  >
                    {busyId === c.id ? <Loader2 className="mr-1 h-3.5 w-3.5 animate-spin" /> : c.inLibrary ? <Minus className="mr-1 h-3.5 w-3.5" /> : <Plus className="mr-1 h-3.5 w-3.5" />}
                    {c.inLibrary ? 'Remove' : 'Add'}
                  </Button>
                ) : null}
              </li>
            ))}
          </ul>
        )}
      </CardContent>
    </Card>
  );
}

// Videos

function VideosPanel({
  scope,
  canWrite,
  onChanged,
  setToast,
}: {
  scope: string;
  canWrite: boolean;
  onChanged: () => Promise<void>;
  setToast: SetToast;
}) {
  const [q, setQ] = useState('');
  const [query, setQuery] = useState('');
  const [subtest, setSubtest] = useState('');
  const [filter, setFilter] = useState('');
  const [page, setPage] = useState(1);
  const [data, setData] = useState<LibraryVideoPage | null>(null);
  const [loading, setLoading] = useState(true);
  const [busyId, setBusyId] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      setData(await adminListLibraryVideos(scope, { q: query, subtest, filter, page, pageSize: PAGE_SIZE }));
    } catch (err) {
      setToast({ variant: 'error', message: errorMessage(err, 'Failed to load videos.') });
    } finally {
      setLoading(false);
    }
  }, [scope, query, subtest, filter, page, setToast]);

  useEffect(() => {
    void load();
  }, [load]);

  async function toggle(video: LibraryVideoPage['items'][number]) {
    setBusyId(video.id);
    try {
      if (video.member) await adminRemoveLibraryItem(scope, { kind: 'video', itemId: video.id });
      else await adminAddLibraryItem(scope, { kind: 'video', itemId: video.id });
      setToast({ variant: 'success', message: `${video.member ? 'Removed' : 'Added'} "${video.title}".` });
      await Promise.all([load(), onChanged()]);
    } catch (err) {
      setToast({ variant: 'error', message: errorMessage(err, 'Update failed.') });
    } finally {
      setBusyId(null);
    }
  }

  const pageCount = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1;

  return (
    <Card>
      <CardContent className="space-y-3 p-4">
        <form
          className="grid gap-3 sm:grid-cols-[1fr_180px_220px_auto]"
          onSubmit={(e) => {
            e.preventDefault();
            setPage(1);
            setQuery(q);
          }}
        >
          <Input label="Search title" value={q} onChange={(e) => setQ(e.target.value)} placeholder="e.g. Writing" />
          <NativeSelect
            label="Subtest"
            value={subtest}
            onChange={(e) => {
              setPage(1);
              setSubtest(e.target.value);
            }}
            placeholder="All"
            options={SUBTEST_OPTIONS}
          />
          <NativeSelect
            label="Show"
            value={filter}
            onChange={(e) => {
              setPage(1);
              setFilter(e.target.value);
            }}
            placeholder="Everything"
            options={VIDEO_FILTER_OPTIONS}
          />
          <div className="flex items-end">
            <Button type="submit" variant="outline">Search</Button>
          </div>
        </form>

        {loading ? (
          <div className="flex items-center gap-2 py-6 text-sm text-admin-fg-muted">
            <Loader2 className="h-4 w-4 animate-spin" /> Loading videos…
          </div>
        ) : !data || data.items.length === 0 ? (
          <EmptyState title="No videos" description="No video matches these filters." />
        ) : (
          <>
            <ul className="divide-y divide-admin-border">
              {data.items.map((v) => (
                <li key={v.id} className="flex flex-wrap items-center gap-3 py-2">
                  <div className="min-w-0 flex-1">
                    <p className="truncate text-sm font-semibold text-admin-fg-strong">{v.title}</p>
                    <p className="truncate text-xs text-admin-fg-muted">
                      {v.status}
                      {v.subtestCode ? ` · ${v.subtestCode}` : ''}
                      {v.visibilityScope ? ` · ${v.visibilityScope}` : ''}
                      {v.collections.length > 0 ? ` · ${v.collections.join(', ')}` : ''}
                    </p>
                  </div>
                  {v.native ? (
                    <Badge variant="info" size="sm">Native</Badge>
                  ) : v.member ? (
                    <Badge variant="success" size="sm">Added</Badge>
                  ) : (
                    <Badge variant="muted" size="sm">Not in library</Badge>
                  )}
                  {canWrite && !v.native ? (
                    <Button
                      size="sm"
                      variant={v.member ? 'outline' : 'primary'}
                      disabled={busyId === v.id}
                      onClick={() => void toggle(v)}
                    >
                      {busyId === v.id ? <Loader2 className="mr-1 h-3.5 w-3.5 animate-spin" /> : v.member ? <Minus className="mr-1 h-3.5 w-3.5" /> : <Plus className="mr-1 h-3.5 w-3.5" />}
                      {v.member ? 'Remove' : 'Add'}
                    </Button>
                  ) : null}
                </li>
              ))}
            </ul>
            <div className="flex items-center justify-between gap-2 text-xs text-admin-fg-muted">
              <span>
                {data.total} video{data.total === 1 ? '' : 's'} · page {data.page} of {pageCount}
              </span>
              <div className="flex gap-2">
                <Button size="sm" variant="outline" disabled={page <= 1} onClick={() => setPage((p) => Math.max(1, p - 1))}>
                  Previous
                </Button>
                <Button size="sm" variant="outline" disabled={page >= pageCount} onClick={() => setPage((p) => p + 1)}>
                  Next
                </Button>
              </div>
            </div>
          </>
        )}
      </CardContent>
    </Card>
  );
}

// Materials

function MaterialsPanel({
  scope,
  canWrite,
  onChanged,
  setToast,
}: {
  scope: string;
  canWrite: boolean;
  onChanged: () => Promise<void>;
  setToast: SetToast;
}) {
  const [folderId, setFolderId] = useState<string | null>(null);
  const [data, setData] = useState<LibraryMaterials | null>(null);
  const [loading, setLoading] = useState(true);
  const [busyKey, setBusyKey] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      setData(await adminBrowseLibraryMaterials(scope, folderId));
    } catch (err) {
      setToast({ variant: 'error', message: errorMessage(err, 'Failed to load materials.') });
    } finally {
      setLoading(false);
    }
  }, [scope, folderId, setToast]);

  useEffect(() => {
    void load();
  }, [load]);

  async function toggle(kind: LibraryItemKind, id: string, name: string, member: boolean) {
    const key = `${kind}:${id}`;
    setBusyKey(key);
    try {
      if (member) await adminRemoveLibraryItem(scope, { kind, itemId: id });
      else await adminAddLibraryItem(scope, { kind, itemId: id });
      setToast({ variant: 'success', message: `${member ? 'Removed' : 'Added'} "${name}".` });
      await Promise.all([load(), onChanged()]);
    } catch (err) {
      setToast({ variant: 'error', message: errorMessage(err, 'Update failed.') });
    } finally {
      setBusyKey(null);
    }
  }

  return (
    <Card>
      <CardContent className="space-y-3 p-4">
        <p className="text-sm text-admin-fg-muted">
          Adding a folder adds everything inside it, including sub-folders. Learners keep the usual material rules (course
          family, subtest and any per-learner restrictions); only the profession match is waived for items you add.
        </p>

        <nav aria-label="Folder path" className="flex flex-wrap items-center gap-1 text-sm">
          <button type="button" className="font-semibold underline" onClick={() => setFolderId(null)}>
            All folders
          </button>
          {data?.path.map((p) => (
            <span key={p.id} className="flex items-center gap-1">
              <span aria-hidden="true">/</span>
              <button type="button" className="font-semibold underline" onClick={() => setFolderId(p.id)}>
                {p.name}
              </button>
            </span>
          ))}
        </nav>

        {loading ? (
          <div className="flex items-center gap-2 py-6 text-sm text-admin-fg-muted">
            <Loader2 className="h-4 w-4 animate-spin" /> Loading materials…
          </div>
        ) : !data || (data.folders.length === 0 && data.files.length === 0) ? (
          <EmptyState title="Nothing here" description="This folder has no sub-folders or files." />
        ) : (
          <ul className="divide-y divide-admin-border">
            {data.folders.map((f) => {
              const included = f.native || f.member || f.viaParent;
              return (
                <li key={f.id} className="flex flex-wrap items-center gap-3 py-2">
                  <FolderOpen className="h-4 w-4 shrink-0 text-admin-fg-muted" aria-hidden="true" />
                  <button
                    type="button"
                    className="min-w-0 flex-1 truncate text-left text-sm font-semibold text-admin-fg-strong underline"
                    onClick={() => setFolderId(f.id)}
                  >
                    {f.name}
                  </button>
                  <span className="text-xs text-admin-fg-muted">
                    {f.childFolders} folder{f.childFolders === 1 ? '' : 's'} · {f.files} file{f.files === 1 ? '' : 's'} · {f.status}
                  </span>
                  {f.native ? <Badge variant="info" size="sm">Native</Badge> : null}
                  {f.member ? <Badge variant="success" size="sm">Added</Badge> : null}
                  {f.viaParent ? <Badge variant="success" size="sm">Via parent folder</Badge> : null}
                  {!included ? <Badge variant="muted" size="sm">Not in library</Badge> : null}
                  {canWrite && !f.native && !f.viaParent ? (
                    <Button
                      size="sm"
                      variant={f.member ? 'outline' : 'primary'}
                      disabled={busyKey === `materialFolder:${f.id}`}
                      onClick={() => void toggle('materialFolder', f.id, f.name, f.member)}
                    >
                      {f.member ? <Minus className="mr-1 h-3.5 w-3.5" /> : <Plus className="mr-1 h-3.5 w-3.5" />}
                      {f.member ? 'Remove' : 'Add'}
                    </Button>
                  ) : null}
                </li>
              );
            })}
            {data.files.map((f) => (
              <li key={f.id} className="flex flex-wrap items-center gap-3 py-2">
                <FileText className="h-4 w-4 shrink-0 text-admin-fg-muted" aria-hidden="true" />
                <span className="min-w-0 flex-1 truncate text-sm text-admin-fg-strong">{f.title}</span>
                <span className="text-xs text-admin-fg-muted">
                  {f.kind}
                  {f.subtestCode ? ` · ${f.subtestCode}` : ''} · {f.status}
                </span>
                {f.member ? <Badge variant="success" size="sm">Added</Badge> : null}
                {f.viaFolder ? <Badge variant="success" size="sm">Via folder</Badge> : null}
                {!f.member && !f.viaFolder ? <Badge variant="muted" size="sm">Not added</Badge> : null}
                {canWrite && !f.viaFolder ? (
                  <Button
                    size="sm"
                    variant={f.member ? 'outline' : 'primary'}
                    disabled={busyKey === `materialFile:${f.id}`}
                    onClick={() => void toggle('materialFile', f.id, f.title, f.member)}
                  >
                    {f.member ? <Minus className="mr-1 h-3.5 w-3.5" /> : <Plus className="mr-1 h-3.5 w-3.5" />}
                    {f.member ? 'Remove' : 'Add'}
                  </Button>
                ) : null}
              </li>
            ))}
          </ul>
        )}
      </CardContent>
    </Card>
  );
}
