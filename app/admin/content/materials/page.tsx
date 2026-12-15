'use client';

import { Suspense, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { usePathname, useRouter } from 'next/navigation';
import {
  ChevronRight,
  ChevronDown,
  FolderOpen,
  FolderPlus,
  FileText,
  Music,
  Image as ImageIcon,
  Video,
  File as FileIcon,
  Plus,
  Pencil,
  Trash2,
  Users,
  RotateCcw,
  Eye,
  EyeOff,
} from 'lucide-react';

import { AdminCatalogLayout } from '@/components/admin/layout/admin-catalog-layout';
import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Badge } from '@/components/admin/ui/badge';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { Modal } from '@/components/ui/modal';
import { Input, Select } from '@/components/ui/form-controls';
import { Toast } from '@/components/ui/alert';
import { AudiencePicker } from '@/components/admin/audience-picker';
import {
  adminListMaterialFolders,
  adminCreateMaterialFolder,
  adminUpdateMaterialFolder,
  adminDeleteMaterialFolder,
  adminSetFolderAudience,
  adminListMaterialFiles,
  adminCreateMaterialFile,
  adminUpdateMaterialFile,
  adminDeleteMaterialFile,
  type MaterialFolderDto,
  type MaterialFileDto,
  type MaterialAudienceMode,
  type MaterialStatus,
  type MaterialScopeKind,
  type AudienceRow,
} from '@/lib/materials-api';
import { uploadFileChunked, type PaperAssetRole } from '@/lib/content-upload-api';
import { CourseMaterialsMap } from '@/components/domain/materials/course-materials-map';
import { MaterialsDownloadAudit } from '@/components/domain/materials/admin/materials-download-audit';
import { titleFromFilename } from '@/lib/filename-utils';
import { useProfessions } from '@/lib/hooks/use-professions';

// ── Constants ────────────────────────────────────────────────────────────────

const SUBTEST_OPTIONS = [
  { value: '', label: 'All subtests' },
  { value: 'listening', label: 'Listening' },
  { value: 'reading', label: 'Reading' },
  { value: 'writing', label: 'Writing' },
  { value: 'speaking', label: 'Speaking' },
];

const STATUS_OPTIONS = [
  { value: '', label: 'All statuses' },
  { value: 'Draft', label: 'Draft' },
  { value: 'Published', label: 'Published' },
  { value: 'Archived', label: 'Archived' },
];

const BREADCRUMBS = [
  { label: 'Admin', href: '/admin' },
  { label: 'Content', href: '/admin/content' },
  { label: 'Materials' },
];

type ToastState = { variant: 'success' | 'error'; message: string } | null;

// ── Folder form defaults ──────────────────────────────────────────────────────

const defaultFolderForm = {
  name: '',
  description: '',
  subtestCode: '',
  scopeKind: '' as '' | MaterialScopeKind,
  professionId: '',
  audienceMode: 'Inherit' as MaterialAudienceMode,
  audiences: [] as AudienceRow[],
};

// ── File form defaults ────────────────────────────────────────────────────────

const defaultFileForm = {
  title: '',
  description: '',
  subtestCode: 'listening',
  folderId: '',
};

// ── Folder hierarchy helpers ────────────────────────────────────────────────

interface FlatFolder {
  id: string;
  name: string;
  depth: number;
  subtestCode: string | null;
  parentFolderId: string | null;
  status: MaterialStatus;
}

/** Depth-first flatten of the nested folder tree into a depth-ordered list. */
function flattenFolders(folders: MaterialFolderDto[], depth = 0): FlatFolder[] {
  const out: FlatFolder[] = [];
  for (const f of folders) {
    out.push({
      id: f.id,
      name: f.name,
      depth,
      subtestCode: f.subtestCode ?? null,
      parentFolderId: f.parentFolderId ?? null,
      status: f.status,
    });
    if (f.folders?.length) out.push(...flattenFolders(f.folders, depth + 1));
  }
  return out;
}

function findFolder(folders: MaterialFolderDto[], id: string): MaterialFolderDto | null {
  for (const folder of folders) {
    if (folder.id === id) return folder;
    const nested = findFolder(folder.folders ?? [], id);
    if (nested) return nested;
  }
  return null;
}

function findFile(folders: MaterialFolderDto[], id: string): MaterialFileDto | null {
  for (const folder of folders) {
    const file = folder.files?.find((item) => item.id === id);
    if (file) return file;
    const nested = findFile(folder.folders ?? [], id);
    if (nested) return nested;
  }
  return null;
}

/** Breadcrumb path for a folder id, e.g. "Medicine Profession / Reading / Reading 1". */
function buildFolderPath(flat: FlatFolder[], id: string | null): string {
  if (!id) return 'Root (no folder)';
  const byId = new Map(flat.map((f) => [f.id, f]));
  const parts: string[] = [];
  let cur = byId.get(id);
  let guard = 0;
  while (cur && guard++ < 20) {
    parts.unshift(cur.name);
    cur = cur.parentFolderId ? byId.get(cur.parentFolderId) : undefined;
  }
  return parts.join(' / ') || 'Root (no folder)';
}

/** Effective subtest for a folder, walking up to the nearest classified ancestor. */
function resolveFolderSubtest(flat: FlatFolder[], id: string | null): string {
  if (!id) return '';
  const byId = new Map(flat.map((f) => [f.id, f]));
  let cur = byId.get(id);
  let guard = 0;
  while (cur && guard++ < 20) {
    if (cur.subtestCode) return cur.subtestCode;
    cur = cur.parentFolderId ? byId.get(cur.parentFolderId) : undefined;
  }
  return '';
}

/** Ancestor chain (self → root) that is still in Draft, in publish order (root first). */
function draftAncestorChain(flat: FlatFolder[], id: string | null): FlatFolder[] {
  if (!id) return [];
  const byId = new Map(flat.map((f) => [f.id, f]));
  const chain: FlatFolder[] = [];
  let cur = byId.get(id);
  let guard = 0;
  while (cur && guard++ < 20) {
    if (cur.status !== 'Published') chain.push(cur);
    cur = cur.parentFolderId ? byId.get(cur.parentFolderId) : undefined;
  }
  return chain.reverse(); // publish root-most first
}

/** True if the folder (or any descendant) has at least one Published file. */
function folderHasPublishedContent(folder: MaterialFolderDto): boolean {
  if (folder.files?.some((f) => f.status === 'Published')) return true;
  return folder.folders?.some(folderHasPublishedContent) ?? false;
}

/**
 * Computes whether a folder will actually appear to candidates, and if not, WHY.
 * Mirrors the backend visibility rules (published + audience + ≥1 published file
 * in subtree). This is the admin-side guard rail that surfaces silent
 * preconditions instead of leaving the admin guessing.
 */
function folderVisibilityHint(
  folder: MaterialFolderDto,
  flat: FlatFolder[],
): { ok: boolean; label: string; reason: string } {
  // 1) Self + every ancestor must be Published.
  const byId = new Map(flat.map((f) => [f.id, f]));
  let cur: FlatFolder | undefined = byId.get(folder.id);
  let guard = 0;
  let anyDraftInChain = false;
  while (cur && guard++ < 20) {
    if (cur.status !== 'Published') anyDraftInChain = true;
    cur = cur.parentFolderId ? byId.get(cur.parentFolderId) : undefined;
  }
  if (folder.status !== 'Published') {
    return { ok: false, label: 'Draft', reason: 'Not published. Click Publish to make it live.' };
  }
  if (anyDraftInChain) {
    return { ok: false, label: 'Parent draft', reason: 'A parent folder is still Draft. Publish the whole chain.' };
  }
  // 2) Must contain at least one Published file somewhere in its subtree.
  if (!folderHasPublishedContent(folder)) {
    return { ok: false, label: 'Empty', reason: 'No published file inside. Add a file and publish it.' };
  }
  // 3) Audience. We only have this folder's own audience here; sub-folders set to
  //    Inherit correctly inherit a concrete ancestor audience, so only flag the
  //    cases we can be sure about: a top-level folder with no audience, or a
  //    Restricted folder with no plans/cohorts selected.
  if (folder.audienceMode === 'Inherit' && !folder.parentFolderId) {
    return { ok: false, label: 'No audience', reason: 'Set who can see it (Everyone or specific plans).' };
  }
  if (folder.audienceMode === 'Restricted' && (folder.audiences?.length ?? 0) === 0) {
    return { ok: false, label: 'No plans', reason: 'Restricted but no plans/cohorts selected.' };
  }
  return { ok: true, label: 'Live', reason: 'Visible to matching candidates.' };
}

// ── Component ─────────────────────────────────────────────────────────────────

export default function AdminMaterialsPage() {
  // HubTabs reads the open tab from ?tab= through useSearchParams, which needs a Suspense boundary.
  return (
    <Suspense fallback={null}>
      <AdminMaterialsPageInner />
    </Suspense>
  );
}

function AdminMaterialsPageInner() {
  const { options: professionOptions } = useProfessions();
  const router = useRouter();
  const pathname = usePathname();
  // The two views are the Course and Folders tabs. The in-page links that used to flip the view mode
  // (Advanced / Folder Tree, Course Materials, the "refresh and try again" fallbacks) switch tabs the way the strip does.
  const setViewMode = useCallback(
    (mode: 'course' | 'tree') => {
      router.replace(`${pathname ?? '/admin/content/materials'}?tab=${mode === 'tree' ? 'folders' : 'course'}`, { scroll: false });
    },
    [pathname, router],
  );
  const [tree, setTree] = useState<MaterialFolderDto[]>([]);
  const [selectedFolder, setSelectedFolder] = useState<MaterialFolderDto | null>(null);
  const [files, setFiles] = useState<MaterialFileDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [filesLoading, setFilesLoading] = useState(false);
  const [toast, setToast] = useState<ToastState>(null);
  const [busyId, setBusyId] = useState<string | null>(null);

  // Folder modal
  const [folderModalOpen, setFolderModalOpen] = useState(false);
  const [editingFolder, setEditingFolder] = useState<MaterialFolderDto | null>(null);
  const [parentFolderIdForNew, setParentFolderIdForNew] = useState<string | null>(null);
  const [folderForm, setFolderForm] = useState(defaultFolderForm);
  const [savingFolder, setSavingFolder] = useState(false);

  // Audience modal
  const [audienceModalOpen, setAudienceModalOpen] = useState(false);
  const [audienceTargetFolder, setAudienceTargetFolder] = useState<MaterialFolderDto | null>(null);
  const [audienceForm, setAudienceForm] = useState({
    audienceMode: 'Inherit' as MaterialAudienceMode,
    audiences: [] as AudienceRow[],
  });
  const [savingAudience, setSavingAudience] = useState(false);

  // File modal
  const [fileModalOpen, setFileModalOpen] = useState(false);
  const [editingFile, setEditingFile] = useState<MaterialFileDto | null>(null);
  const [fileForm, setFileForm] = useState(defaultFileForm);
  const [uploadFiles, setUploadFiles] = useState<File[]>([]);
  const [uploadProgress, setUploadProgress] = useState(0);
  const [uploadFileIndex, setUploadFileIndex] = useState(0);
  const [savingFile, setSavingFile] = useState(false);
  const fileInputRef = useRef<HTMLInputElement>(null);

  // ── Data loading ─────────────────────────────────────────────────────────

  const loadTree = useCallback(async () => {
    setLoading(true);
    try {
      const data = await adminListMaterialFolders();
      setTree(Array.isArray(data) ? data : []);
    } catch (e) {
      setToast({ variant: 'error', message: (e as Error).message });
    } finally {
      setLoading(false);
    }
  }, []);

  const loadFiles = useCallback(async (folderId: string | null) => {
    setFilesLoading(true);
    try {
      const data = await adminListMaterialFiles({ folderId: folderId ?? undefined, pageSize: 100 });
      setFiles(data.items ?? []);
    } catch (e) {
      setToast({ variant: 'error', message: (e as Error).message });
    } finally {
      setFilesLoading(false);
    }
  }, []);

  useEffect(() => { void loadTree(); }, [loadTree]);

  useEffect(() => {
    void loadFiles(selectedFolder?.id ?? null);
  }, [selectedFolder, loadFiles]);

  // Flattened folder list (depth-ordered) for the destination picker, breadcrumbs,
  // subtest inheritance and publish-chain resolution.
  const flatFolders = useMemo(() => flattenFolders(tree), [tree]);

  // Folder picker options: "Root" + every folder rendered as an indented path.
  const folderOptions = useMemo(
    () => [
      { value: '', label: 'Root (no folder)' },
      ...flatFolders.map((f) => ({
        value: f.id,
        label: `${'\u00a0\u00a0\u00a0'.repeat(f.depth)}${f.name}`,
      })),
    ],
    [flatFolders],
  );

  /** Publish a folder's whole Draft ancestor chain (root-first). Returns published names. */
  const publishFolderChain = useCallback(
    async (folderId: string): Promise<string[]> => {
      const chain = draftAncestorChain(flatFolders, folderId);
      for (const f of chain) {
        await adminUpdateMaterialFolder(f.id, { status: 'Published' });
      }
      return chain.map((f) => f.name);
    },
    [flatFolders],
  );

  // ── Folder actions ────────────────────────────────────────────────────────

  function openCreateFolder(parentId: string | null = null) {
    setEditingFolder(null);
    setParentFolderIdForNew(parentId);
    // Inherit the parent's subtest classification (nearest classified ancestor),
    // so nested folders stay consistently classified. Overridable in the form.
    setFolderForm({ ...defaultFolderForm, subtestCode: resolveFolderSubtest(flatFolders, parentId) });
    setFolderModalOpen(true);
  }

  function openEditFolder(folder: MaterialFolderDto) {
    setEditingFolder(folder);
    setFolderForm({
      name: folder.name,
      description: folder.description ?? '',
      subtestCode: folder.subtestCode ?? '',
      scopeKind: folder.scopeKind ?? '',
      professionId: folder.professionId ?? '',
      audienceMode: folder.audienceMode,
      audiences: folder.audiences?.map((a) => ({ targetType: a.targetType as AudienceRow['targetType'], targetId: a.targetId })) ?? [],
    });
    setFolderModalOpen(true);
  }

  async function saveFolder() {
    if (!folderForm.name.trim()) {
      setToast({ variant: 'error', message: 'Folder name is required.' });
      return;
    }
    setSavingFolder(true);
    try {
      if (editingFolder) {
        await adminUpdateMaterialFolder(editingFolder.id, {
          name: folderForm.name.trim(),
          description: folderForm.description || null,
          subtestCode: folderForm.subtestCode || null,
          scopeKind: folderForm.scopeKind,
          professionId: folderForm.scopeKind === 'profession' ? folderForm.professionId : null,
          audienceMode: folderForm.audienceMode,
        });
        setToast({ variant: 'success', message: 'Folder updated.' });
      } else {
        await adminCreateMaterialFolder({
          parentFolderId: parentFolderIdForNew,
          name: folderForm.name.trim(),
          description: folderForm.description || null,
          subtestCode: folderForm.subtestCode || null,
          scopeKind: folderForm.scopeKind || null,
          professionId: folderForm.scopeKind === 'profession' ? folderForm.professionId : null,
          audienceMode: folderForm.audienceMode,
        });
        setToast({ variant: 'success', message: 'Folder created.' });
      }
      setFolderModalOpen(false);
      await loadTree();
    } catch (e) {
      setToast({ variant: 'error', message: (e as Error).message });
    } finally {
      setSavingFolder(false);
    }
  }

  async function deleteFolder(folder: MaterialFolderDto) {
    if (!confirm(`Delete folder "${folder.name}"? This will also delete all its contents.`)) return;
    setBusyId(folder.id);
    try {
      await adminDeleteMaterialFolder(folder.id, true);
      setToast({ variant: 'success', message: `Deleted "${folder.name}".` });
      if (selectedFolder?.id === folder.id) setSelectedFolder(null);
      await loadTree();
    } catch (e) {
      setToast({ variant: 'error', message: (e as Error).message });
    } finally {
      setBusyId(null);
    }
  }

  async function publishFolder(folder: MaterialFolderDto) {
    setBusyId(folder.id);
    try {
      // Publish this folder AND any still-Draft ancestors, so a nested folder
      // actually becomes reachable instead of staying hidden behind a Draft parent.
      const published = await publishFolderChain(folder.id);
      const ancestors = published.filter((n) => n !== folder.name);
      setToast({
        variant: 'success',
        message: ancestors.length
          ? `"${folder.name}" is now live (also published parent folder${ancestors.length > 1 ? 's' : ''}: ${ancestors.join(', ')}).`
          : `"${folder.name}" is now live. Candidates with matching access will see it.`,
      });
      await loadTree();
    } catch (e) {
      setToast({ variant: 'error', message: (e as Error).message });
    } finally {
      setBusyId(null);
    }
  }

  async function unpublishFolder(folder: MaterialFolderDto) {
    setBusyId(folder.id);
    try {
      await adminUpdateMaterialFolder(folder.id, { status: 'Draft' });
      setToast({ variant: 'success', message: `"${folder.name}" unpublished and hidden from candidates.` });
      await loadTree();
    } catch (e) {
      setToast({ variant: 'error', message: (e as Error).message });
    } finally {
      setBusyId(null);
    }
  }

  // ── Audience actions ──────────────────────────────────────────────────────

  function openAudienceModal(folder: MaterialFolderDto) {
    setAudienceTargetFolder(folder);
    setAudienceForm({
      audienceMode: folder.audienceMode,
      audiences: folder.audiences?.map((a) => ({ targetType: a.targetType as AudienceRow['targetType'], targetId: a.targetId })) ?? [],
    });
    setAudienceModalOpen(true);
  }

  async function saveAudience() {
    if (!audienceTargetFolder) return;
    setSavingAudience(true);
    try {
      await adminSetFolderAudience(audienceTargetFolder.id, {
        audienceMode: audienceForm.audienceMode,
        audiences: audienceForm.audiences.map((a) => ({ targetType: a.targetType, targetId: a.targetId })),
      });
      setToast({ variant: 'success', message: 'Audience updated.' });
      setAudienceModalOpen(false);
      await loadTree();
    } catch (e) {
      setToast({ variant: 'error', message: (e as Error).message });
    } finally {
      setSavingAudience(false);
    }
  }

  // ── File actions ──────────────────────────────────────────────────────────

  function openCreateFile() {
    setEditingFile(null);
    const folderId = selectedFolder?.id ?? '';
    // Auto-classify by the destination folder's subtest (nearest classified
    // ancestor); fall back to 'listening'. Still editable in the modal.
    const inherited = resolveFolderSubtest(flatFolders, folderId || null);
    setFileForm({
      ...defaultFileForm,
      folderId,
      subtestCode: inherited || defaultFileForm.subtestCode,
    });
    setUploadFiles([]);
    setUploadProgress(0);
    setUploadFileIndex(0);
    if (fileInputRef.current) fileInputRef.current.value = '';
    setFileModalOpen(true);
  }

  /** Change the destination folder in the file modal and auto-inherit its subtest. */
  function changeFileFolder(folderId: string) {
    const inherited = resolveFolderSubtest(flatFolders, folderId || null);
    setFileForm((f) => ({
      ...f,
      folderId,
      subtestCode: inherited || f.subtestCode,
    }));
  }

  function openEditFile(file: MaterialFileDto) {
    setEditingFile(file);
    setFileForm({
      title: file.title,
      description: file.description ?? '',
      subtestCode: file.subtestCode,
      folderId: file.folderId ?? '',
    });
    setUploadFiles([]);
    setUploadProgress(0);
    setUploadFileIndex(0);
    setFileModalOpen(true);
  }

  async function saveFile() {
    // Batch mode: creating brand-new files from 2+ selected files. Each becomes
    // its own MaterialFile record, sharing folder/subtest/description, with the
    // title auto-derived per file (no per-file title UI to fill in).
    const isBatch = !editingFile && uploadFiles.length > 1;

    if (!isBatch && !fileForm.title.trim()) {
      setToast({ variant: 'error', message: 'Title is required.' });
      return;
    }
    if (!editingFile && uploadFiles.length === 0) {
      setToast({ variant: 'error', message: 'Please select a file to upload.' });
      return;
    }

    setSavingFile(true);
    setUploadProgress(0);
    setUploadFileIndex(0);
    try {
      if (isBatch) {
        const failures: string[] = [];
        for (let i = 0; i < uploadFiles.length; i++) {
          const file = uploadFiles[i];
          setUploadFileIndex(i);
          setUploadProgress(0);
          try {
            const isMedia = /\.(mp3|m4a|wav|ogg|mp4|webm|mov)$/i.test(file.name);
            const role: PaperAssetRole = isMedia ? 'Audio' : 'Supplementary';
            const result = await uploadFileChunked(file, role, setUploadProgress);
            await adminCreateMaterialFile({
              folderId: fileForm.folderId || null,
              mediaAssetId: result.mediaAssetId,
              subtestCode: fileForm.subtestCode,
              title: titleFromFilename(file.name),
              description: fileForm.description || null,
            });
          } catch (e) {
            failures.push(`${file.name} (${(e as Error).message})`);
          }
        }
        const addedCount = uploadFiles.length - failures.length;
        setToast(
          failures.length === 0
            ? { variant: 'success', message: `Added ${addedCount} file${addedCount === 1 ? '' : 's'}.` }
            : { variant: 'error', message: `Added ${addedCount} of ${uploadFiles.length} files. Failed: ${failures.join('; ')}` },
        );
        setFileModalOpen(false);
        await loadFiles(selectedFolder?.id ?? null);
        return;
      }

      let mediaAssetId = editingFile?.mediaAssetId ?? '';
      const singleFile = uploadFiles[0];

      if (singleFile) {
        // Audio and video use the larger media size slot (150 MB); everything else
        // (PDF, docs, images) uses the Supplementary slot (25 MB).
        const isMedia = /\.(mp3|m4a|wav|ogg|mp4|webm|mov)$/i.test(singleFile.name);
        const role: PaperAssetRole = isMedia ? 'Audio' : 'Supplementary';
        const result = await uploadFileChunked(singleFile, role, setUploadProgress);
        mediaAssetId = result.mediaAssetId;
      }

      if (editingFile) {
        await adminUpdateMaterialFile(editingFile.id, {
          title: fileForm.title.trim(),
          description: fileForm.description || null,
          subtestCode: fileForm.subtestCode,
          folderId: fileForm.folderId || null,
          ...(singleFile ? { mediaAssetId } : {}),
        });
        setToast({ variant: 'success', message: 'File updated.' });
      } else {
        await adminCreateMaterialFile({
          folderId: fileForm.folderId || null,
          mediaAssetId,
          subtestCode: fileForm.subtestCode,
          title: fileForm.title.trim(),
          description: fileForm.description || null,
        });
        setToast({ variant: 'success', message: 'File created.' });
      }

      setFileModalOpen(false);
      await loadFiles(selectedFolder?.id ?? null);
    } catch (e) {
      setToast({ variant: 'error', message: (e as Error).message });
    } finally {
      setSavingFile(false);
      setUploadProgress(0);
      setUploadFileIndex(0);
    }
  }

  async function publishFile(file: MaterialFileDto) {
    setBusyId(file.id);
    try {
      await adminUpdateMaterialFile(file.id, { status: 'Published' });
      // Ensure the file's folder chain is published too, otherwise a published
      // file in a Draft folder stays invisible to candidates.
      let ancestorMsg = '';
      if (file.folderId) {
        const published = await publishFolderChain(file.folderId);
        if (published.length) ancestorMsg = ` Also published folder${published.length > 1 ? 's' : ''}: ${published.join(', ')}.`;
      }
      setToast({ variant: 'success', message: `Published "${file.title}".${ancestorMsg}` });
      await Promise.all([loadFiles(selectedFolder?.id ?? null), loadTree()]);
    } catch (e) {
      setToast({ variant: 'error', message: (e as Error).message });
    } finally {
      setBusyId(null);
    }
  }

  async function unpublishFile(file: MaterialFileDto) {
    setBusyId(file.id);
    try {
      await adminUpdateMaterialFile(file.id, { status: 'Draft' });
      setToast({ variant: 'success', message: `Unpublished "${file.title}".` });
      await loadFiles(selectedFolder?.id ?? null);
    } catch (e) {
      setToast({ variant: 'error', message: (e as Error).message });
    } finally {
      setBusyId(null);
    }
  }

  async function deleteFile(file: MaterialFileDto) {
    if (!confirm(`Delete file "${file.title}"?`)) return;
    setBusyId(file.id);
    try {
      await adminDeleteMaterialFile(file.id);
      setToast({ variant: 'success', message: `Deleted "${file.title}".` });
      await loadFiles(selectedFolder?.id ?? null);
    } catch (e) {
      setToast({ variant: 'error', message: (e as Error).message });
    } finally {
      setBusyId(null);
    }
  }

  // ── Render ────────────────────────────────────────────────────────────────

  function renderFolderTree(folders: MaterialFolderDto[], depth = 0): React.ReactNode {
    return folders.map((folder) => (
      <FolderTreeNode
        key={folder.id}
        folder={folder}
        depth={depth}
        selected={selectedFolder?.id === folder.id}
        busyId={busyId}
        visibility={folderVisibilityHint(folder, flatFolders)}
        onSelect={() => setSelectedFolder(folder)}
        onEdit={() => openEditFolder(folder)}
        onDelete={() => void deleteFolder(folder)}
        onAudience={() => openAudienceModal(folder)}
        onCreateChild={() => openCreateFolder(folder.id)}
        onPublish={() => void publishFolder(folder)}
        onUnpublish={() => void unpublishFolder(folder)}
      >
        {folder.folders && folder.folders.length > 0 && renderFolderTree(folder.folders, depth + 1)}
      </FolderTreeNode>
    ));
  }

  function openCourseCreateFolder(
    professionId: string | null,
    professionLabel: string,
    subtestCode: string | null,
    parentFolderId: string | null = null,
  ) {
    const isGeneralEnglish = professionId === null;
    const isShared = subtestCode === 'listening' || subtestCode === 'reading';
    const sectionLabel = subtestCode ? `${subtestCode[0].toUpperCase()}${subtestCode.slice(1)}` : '';
    // Only auto-name/auto-classify when creating a section's top-level
    // canonical folder. A subfolder created from inside the drill-down
    // browser (parentFolderId set) gets a blank name and inherits its
    // parent's scope — auto-filling "Listening" here would recreate the
    // exact duplicate-name confusion this feature exists to fix.
    const isTopLevel = parentFolderId === null;
    setEditingFolder(null);
    setParentFolderIdForNew(parentFolderId);
    setFolderForm({
      ...defaultFolderForm,
      name: isTopLevel
        ? (isGeneralEnglish ? 'General English' : isShared ? sectionLabel : `${professionLabel} ${sectionLabel}`)
        : '',
      subtestCode: subtestCode ?? '',
      scopeKind: isTopLevel ? (isGeneralEnglish ? 'general_english' : isShared ? 'shared' : 'profession') : '',
      professionId: isTopLevel && !isGeneralEnglish && !isShared ? professionId ?? '' : '',
    });
    setFolderModalOpen(true);
  }

  function openCourseEditFolder(folderId: string) {
    const folder = findFolder(tree, folderId);
    if (!folder) {
      setToast({ variant: 'error', message: 'The canonical folder could not be loaded. Refresh and try again.' });
      setViewMode('tree');
      return;
    }
    setSelectedFolder(folder);
    openEditFolder(folder);
  }

  function openCourseAddFile(folderId: string, subtestCode: string) {
    const folder = findFolder(tree, folderId);
    if (!folder) {
      setToast({ variant: 'error', message: 'Create or refresh the destination folder before uploading a file.' });
      setViewMode('tree');
      return;
    }
    setSelectedFolder(folder);
    setEditingFile(null);
    setFileForm({ ...defaultFileForm, folderId, subtestCode });
    setUploadFiles([]);
    setUploadProgress(0);
    setUploadFileIndex(0);
    setFileModalOpen(true);
  }

  function openCourseEditFile(fileId: string) {
    const file = findFile(tree, fileId);
    if (!file) {
      setToast({ variant: 'error', message: 'The canonical file could not be loaded. Refresh and try again.' });
      setViewMode('tree');
      return;
    }
    setSelectedFolder(file.folderId ? findFolder(tree, file.folderId) : null);
    openEditFile(file);
  }


  // Folder/file/audience modals and the toast render regardless of
  // the open tab, so editing from Course Materials (or the new Browse view)
  // opens the modal in place instead of navigating away.
  const modals = (
    <>
      {/* Folder create/edit modal */}
      <Modal open={folderModalOpen} onClose={() => setFolderModalOpen(false)} title={editingFolder ? 'Edit Folder' : 'New Folder'}>
        <div className="space-y-4 p-4">
          <Input
            label="Name"
            value={folderForm.name}
            onChange={(e) => setFolderForm((f) => ({ ...f, name: e.target.value }))}
            placeholder="e.g. Mock Test 1"
            maxLength={200}
          />
          <Input
            label="Description (optional)"
            value={folderForm.description}
            onChange={(e) => setFolderForm((f) => ({ ...f, description: e.target.value }))}
            placeholder="Short description"
            maxLength={1024}
          />
          <Select
            label="Subtest hint (optional)"
            value={folderForm.subtestCode}
            onChange={(e) => setFolderForm((f) => ({ ...f, subtestCode: e.target.value }))}
            options={SUBTEST_OPTIONS}
          />
          <Select
            label="Course scope"
            value={folderForm.scopeKind}
            onChange={(e) => setFolderForm((f) => ({ ...f, scopeKind: e.target.value as '' | MaterialScopeKind, professionId: e.target.value === 'profession' ? f.professionId : '' }))}
            options={[
              { value: '', label: 'Inherit / legacy' },
              { value: 'shared', label: 'Shared across professions' },
              { value: 'profession', label: 'Profession-specific' },
              { value: 'general_english', label: 'General English' },
            ]}
          />
          {folderForm.scopeKind === 'profession' ? <Select
            label="Profession"
            value={folderForm.professionId}
            onChange={(e) => setFolderForm((f) => ({ ...f, professionId: e.target.value }))}
            options={[
              { value: '', label: 'Select a profession' },
              ...professionOptions,
            ]}
          /> : null}
          <div className="flex justify-end gap-2 pt-2">
            <Button variant="outline" onClick={() => setFolderModalOpen(false)}>Cancel</Button>
            <Button onClick={() => void saveFolder()} disabled={savingFolder}>
              {savingFolder ? 'Saving…' : editingFolder ? 'Save changes' : 'Create folder'}
            </Button>
          </div>
        </div>
      </Modal>

      {/* Audience modal */}
      <Modal open={audienceModalOpen} onClose={() => setAudienceModalOpen(false)} title={`Audience: ${audienceTargetFolder?.name ?? ''}`}>
        <div className="p-4 space-y-4">
          <p className="text-xs text-admin-fg-muted">
            Control which learners can see this folder and its contents.
            Child folders set to &quot;Inherit&quot; will use this setting.
          </p>
          <AudiencePicker
            audienceMode={audienceForm.audienceMode}
            audiences={audienceForm.audiences}
            onChange={(mode, audiences) => setAudienceForm({ audienceMode: mode, audiences })}
          />
          <div className="flex justify-end gap-2 pt-2">
            <Button variant="outline" onClick={() => setAudienceModalOpen(false)}>Cancel</Button>
            <Button onClick={() => void saveAudience()} disabled={savingAudience}>
              {savingAudience ? 'Saving…' : 'Save audience'}
            </Button>
          </div>
        </div>
      </Modal>

      {/* File create/edit modal */}
      <Modal open={fileModalOpen} onClose={() => setFileModalOpen(false)} title={editingFile ? 'Edit File' : 'Add File'}>
        <div className="p-4 space-y-4">
          {editingFile || uploadFiles.length <= 1 ? (
            <Input
              label="Title"
              value={fileForm.title}
              onChange={(e) => setFileForm((f) => ({ ...f, title: e.target.value }))}
              placeholder="e.g. Listening Practice, Case 3"
              maxLength={200}
            />
          ) : (
            <p className="text-xs text-admin-fg-muted">
              Adding <span className="font-medium text-admin-fg-default">{uploadFiles.length} files</span>. Each will be
              added as its own entry, titled from its filename.
            </p>
          )}
          <Input
            label="Description (optional)"
            value={fileForm.description}
            onChange={(e) => setFileForm((f) => ({ ...f, description: e.target.value }))}
            maxLength={1024}
          />
          <div>
            <Select
              label="Destination folder"
              value={fileForm.folderId}
              onChange={(e) => changeFileFolder(e.target.value)}
              options={folderOptions}
            />
            <p className="mt-1 text-xs text-admin-fg-muted">
              Saving to: <span className="font-medium text-admin-fg-default">{buildFolderPath(flatFolders, fileForm.folderId || null)}</span>
            </p>
          </div>
          <Select
            label="Subtest (auto-set from folder; change if needed)"
            value={fileForm.subtestCode}
            onChange={(e) => setFileForm((f) => ({ ...f, subtestCode: e.target.value }))}
            options={SUBTEST_OPTIONS.filter((o) => o.value !== '')}
          />
          <div>
            <label className="block text-xs font-semibold text-admin-fg-muted mb-1.5">
              {editingFile ? 'Replace file (leave blank to keep current)' : 'File(s): select multiple to add them all at once'}
            </label>
            <input
              ref={fileInputRef}
              type="file"
              multiple={!editingFile}
              accept=".pdf,.doc,.docx,.txt,.csv,.rtf,.xls,.xlsx,.ppt,.pptx,.jpg,.jpeg,.png,.gif,.webp,.mp3,.m4a,.wav,.ogg,.mp4,.webm,.mov"
              // Name order (2 before 10): the OS hands a multi-selection over with the last-clicked file first.
              onChange={(e) => setUploadFiles(Array.from(e.target.files ?? []).sort((a, b) => a.name.localeCompare(b.name, undefined, { numeric: true })))}
              className="block w-full text-sm text-admin-fg-default file:mr-3 file:rounded-md file:border-0 file:bg-admin-bg-subtle file:px-3 file:py-1.5 file:text-xs file:font-semibold"
            />
            {uploadFiles.length === 1 && (
              <p className="mt-1 text-xs text-admin-fg-muted">{uploadFiles[0].name} ({formatBytes(uploadFiles[0].size)})</p>
            )}
            {uploadFiles.length > 1 && (
              <ul className="mt-1 max-h-28 space-y-0.5 overflow-y-auto text-xs text-admin-fg-muted list-disc pl-4">
                {uploadFiles.map((f, i) => (
                  <li key={`${f.name}-${i}`}>{f.name} ({formatBytes(f.size)})</li>
                ))}
              </ul>
            )}
            {savingFile && uploadFiles.length > 1 && (
              <p className="mt-2 text-xs text-admin-fg-muted">
                Uploading {uploadFileIndex + 1} of {uploadFiles.length}: {uploadFiles[uploadFileIndex]?.name}
              </p>
            )}
            {savingFile && uploadProgress > 0 && uploadProgress < 1 && (
              <div className="mt-2 h-1.5 rounded-full bg-border overflow-hidden">
                <div className="h-full bg-primary transition-all" style={{ width: `${Math.round(uploadProgress * 100)}%` }} />
              </div>
            )}
          </div>
          <div className="flex justify-end gap-2 pt-2">
            <Button variant="outline" onClick={() => setFileModalOpen(false)}>Cancel</Button>
            <Button onClick={() => void saveFile()} disabled={savingFile}>
              {savingFile
                ? 'Saving…'
                : editingFile
                  ? 'Save changes'
                  : uploadFiles.length > 1
                    ? `Add ${uploadFiles.length} files`
                    : 'Add file'}
            </Button>
          </div>
        </div>
      </Modal>

      {toast && (
        <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} />
      )}
    </>
  );

  // Course tab: the profession map. Its own drill-down browser stays inside it.
  const renderCourse = () => (
    <CourseMaterialsMap
      onAdvanced={() => setViewMode('tree')}
      onCreateFolder={openCourseCreateFolder}
      onAddFile={openCourseAddFile}
      onEditFolder={openCourseEditFolder}
      onEditFile={openCourseEditFile}
    />
  );

  // Folders tab: the advanced folder tree beside the file list, exactly as the old tree view.
  // The modals and toast render once, below the tabs, so they work from both tabs.
  const renderFolders = () => (
    <AdminCatalogLayout
      title="Advanced Material Folder Tree"
      description="Upload and organise downloadable study materials for candidates. Assign folders to specific plans or cohorts to control access."
      breadcrumbs={BREADCRUMBS}
      eyebrow="CMS"
      hideViewModeToggle
      actions={<div className="flex gap-2"><Button variant="outline" onClick={() => setViewMode('course')}>Course Materials</Button><Button onClick={() => openCreateFolder(null)}><FolderPlus className="h-4 w-4 mr-1" /> New Root Folder</Button></div>}
    >
      <div className="col-span-full grid grid-cols-1 lg:grid-cols-3 gap-6">
        {/* Folder tree */}
        <div className="lg:col-span-1 space-y-2">
          <div className="flex items-center justify-between mb-2">
            <h2 className="text-sm font-semibold text-admin-fg-strong">Folders</h2>
            <button
              type="button"
              onClick={() => void loadTree()}
              className="text-xs text-admin-fg-muted hover:text-admin-fg-strong"
              aria-label="Refresh"
            >
              <RotateCcw className="w-3.5 h-3.5" />
            </button>
          </div>

          {/* Publish requirements hint */}
          <div className="rounded-admin-md bg-[var(--admin-warning-tint)] border border-[var(--admin-warning-tint-strong)] px-3 py-2 text-xs text-admin-fg-strong mb-2 space-y-0.5">
            <p className="font-semibold">For a folder to show to candidates:</p>
            <p>🟢 Status = <strong>Published</strong> &nbsp;·&nbsp; 🔒 Audience assigned &nbsp;·&nbsp; 📄 ≥1 published file inside</p>
          </div>

          {loading ? (
            <div className="space-y-2">
              {[1, 2, 3].map((i) => <Skeleton key={i} className="h-10 rounded-lg" />)}
            </div>
          ) : tree.length === 0 ? (
            <div className="rounded-lg border border-dashed border-border p-4 text-center text-xs text-admin-fg-muted">
              No folders yet. Create one to get started.
            </div>
          ) : (
            <div className="space-y-1">
              {/* Root-level "all files" entry */}
              <button
                type="button"
                onClick={() => setSelectedFolder(null)}
                className={[
                  'w-full flex items-center gap-2 rounded-lg px-3 py-2 text-sm text-left transition-colors',
                  selectedFolder === null
                    ? 'bg-primary/10 text-primary-dark font-semibold'
                    : 'text-admin-fg-default hover:bg-[var(--admin-state-hover)]',
                ].join(' ')}
              >
                <FolderOpen className="w-4 h-4 shrink-0" /> All files
              </button>
              {renderFolderTree(tree)}
            </div>
          )}
        </div>

        {/* File list */}
        <div className="lg:col-span-2 space-y-3">
          <div className="flex items-center justify-between">
            <h2 className="text-sm font-semibold text-admin-fg-strong truncate">
              {selectedFolder ? buildFolderPath(flatFolders, selectedFolder.id) : 'All files'}
            </h2>
            <Button size="sm" onClick={openCreateFile}>
              <Plus className="h-3.5 w-3.5 mr-1" /> Add file
            </Button>
          </div>

          {filesLoading ? (
            <div className="space-y-2">
              {[1, 2, 3].map((i) => <Skeleton key={i} className="h-16 rounded-lg" />)}
            </div>
          ) : files.length === 0 ? (
            <EmptyState
              illustration={<FileText />}
              title="No files"
              description={selectedFolder ? `No files in "${selectedFolder.name}" yet.` : 'No files yet.'}
            />
          ) : (
            <div className="space-y-2">
              {files.map((file) => (
                <Card key={file.id}>
                  <CardContent className="p-3">
                    <div className="flex items-start gap-3">
                      <span className="mt-0.5 shrink-0 text-muted">
                        <MaterialKindIcon kind={file.kind} />
                      </span>
                      <div className="flex-1 min-w-0">
                        <div className="flex items-center gap-2 flex-wrap">
                          <span className="text-sm font-semibold text-admin-fg-strong truncate">{file.title}</span>
                          <Badge variant={file.status === 'Published' ? 'success' : file.status === 'Archived' ? 'danger' : 'secondary'}>{file.status}</Badge>
                          <Badge variant="outline">{file.subtestCode}</Badge>
                          <Badge variant="outline">{file.kind}</Badge>
                          {!file.folderId && (
                            <Badge variant="warning" title="Files not inside a folder are never shown to candidates. Edit the file and pick a Destination folder.">
                              Not in a folder
                            </Badge>
                          )}
                        </div>
                        {file.description && (
                          <p className="text-xs text-admin-fg-muted mt-0.5 truncate">{file.description}</p>
                        )}
                        {file.media && (
                          <p className="text-xs text-admin-fg-muted mt-0.5">
                            {file.media.originalFilename} &middot; {formatBytes(file.media.sizeBytes)}
                          </p>
                        )}
                      </div>
                      <div className="flex items-center gap-1 shrink-0">
                        {file.status === 'Draft' && (
                          <Button
                            size="sm"
                            disabled={busyId === file.id}
                            onClick={() => void publishFile(file)}
                          >
                            Publish
                          </Button>
                        )}
                        {file.status === 'Published' && (
                          <Button
                            size="sm"
                            variant="outline"
                            disabled={busyId === file.id}
                            onClick={() => void unpublishFile(file)}
                          >
                            Unpublish
                          </Button>
                        )}
                        <Button size="sm" variant="ghost" onClick={() => openEditFile(file)} aria-label={`Edit file ${file.title}`}>
                          <Pencil className="w-3.5 h-3.5" aria-hidden="true" />
                        </Button>
                        <Button
                          size="sm"
                          variant="destructive"
                          disabled={busyId === file.id}
                          onClick={() => void deleteFile(file)}
                          aria-label={`Delete file ${file.title}`}
                        >
                          <Trash2 className="w-3.5 h-3.5" aria-hidden="true" />
                        </Button>
                      </div>
                    </div>
                  </CardContent>
                </Card>
              ))}
            </div>
          )}
        </div>
      </div>
    </AdminCatalogLayout>
  );

  const tabs: HubTab[] = [
    { id: 'course', label: 'Course', render: renderCourse },
    { id: 'folders', label: 'Folders', render: renderFolders },
    { id: 'downloads', label: 'Download audit', render: () => <MaterialsDownloadAudit /> },
  ];

  return (
    <>
      <AdminPageShell>
        <PageHeader
          title="Materials"
          description="Choose a profession first. Listening and Reading project the same canonical records; Writing and Speaking stay profession-specific. Upload and organise downloadable study materials for candidates. Assign folders to specific plans or cohorts to control access."
          breadcrumbs={BREADCRUMBS}
          eyebrow="CMS"
        />
        <HubTabs tabs={tabs} param="tab" />
      </AdminPageShell>
      {modals}
    </>
  );
}

// ── FolderTreeNode ────────────────────────────────────────────────────────────

function FolderTreeNode({
  folder,
  depth,
  selected,
  busyId,
  visibility,
  onSelect,
  onEdit,
  onDelete,
  onAudience,
  onCreateChild,
  onPublish,
  onUnpublish,
  children,
}: {
  folder: MaterialFolderDto;
  depth: number;
  selected: boolean;
  busyId: string | null;
  visibility: { ok: boolean; label: string; reason: string };
  onSelect: () => void;
  onEdit: () => void;
  onDelete: () => void;
  onAudience: () => void;
  onCreateChild: () => void;
  onPublish: () => void;
  onUnpublish: () => void;
  children?: React.ReactNode;
}) {
  const [expanded, setExpanded] = useState(depth === 0);
  const hasChildren = (folder.folders?.length ?? 0) > 0;
  const isPublished = folder.status === 'Published';
  const isBusy = busyId === folder.id;

  return (
    <div className={depth > 0 ? 'ml-4 border-l border-border/40 pl-2' : ''}>
      <div
        className={[
          'group flex items-center gap-1 rounded-lg px-2 py-1.5 text-sm transition-colors',
          selected ? 'bg-primary/10 text-primary-dark font-semibold' : 'hover:bg-[var(--admin-state-hover)] text-admin-fg-default',
        ].join(' ')}
      >
        <button
          type="button"
          onClick={() => setExpanded((v) => !v)}
          className="inline-flex h-6 w-6 shrink-0 items-center justify-center rounded text-admin-fg-muted"
          disabled={!hasChildren}
          aria-label={expanded ? `Collapse ${folder.name}` : `Expand ${folder.name}`}
        >
          {hasChildren
            ? (expanded ? <ChevronDown className="w-3.5 h-3.5" aria-hidden="true" /> : <ChevronRight className="w-3.5 h-3.5" aria-hidden="true" />)
            : <span className="w-3.5 inline-block" />}
        </button>

        <button type="button" onClick={onSelect} className="flex-1 truncate text-left">
          <FolderOpen className="inline w-3.5 h-3.5 mr-1.5 shrink-0" aria-hidden="true" />
          {folder.name}
        </button>

        {/* Visibility: Live, or the reason candidates cannot see this folder. */}
        {visibility.ok ? (
          <Badge variant="success" size="sm" className="shrink-0" title="Live: visible to matching candidates">Live</Badge>
        ) : (
          <Badge variant="warning" size="sm" className="shrink-0" title={`Hidden: ${visibility.reason}`}>{visibility.label}</Badge>
        )}

        <Badge variant="outline" size="sm" className="shrink-0">
          {folder.audienceMode === 'Everyone' ? 'All learners' : folder.audienceMode === 'Restricted' ? 'Restricted' : 'Inherited'}
        </Badge>

        {/* Actions: always shown on small screens, on hover or focus from md up. */}
        <div className="flex md:hidden md:group-hover:flex md:group-focus-within:flex items-center gap-0.5 shrink-0">
          {/* Publish / Unpublish toggle — most important action */}
          {isPublished ? (
            <button
              type="button"
              title="Unpublish (hide from candidates)"
              aria-label={`Unpublish ${folder.name} (hide from candidates)`}
              onClick={onUnpublish}
              disabled={isBusy}
              className="inline-flex h-6 w-6 items-center justify-center rounded hover:bg-[var(--admin-warning-tint)] text-success-strong hover:text-warning-strong disabled:opacity-50"
            >
              <EyeOff className="w-3.5 h-3.5" aria-hidden="true" />
            </button>
          ) : (
            <button
              type="button"
              title="Publish (make visible to candidates)"
              aria-label={`Publish ${folder.name} (make visible to candidates)`}
              onClick={onPublish}
              disabled={isBusy}
              className="inline-flex h-6 w-6 items-center justify-center rounded hover:bg-[var(--admin-success-tint)] text-admin-fg-muted hover:text-success-strong disabled:opacity-50"
            >
              <Eye className="w-3.5 h-3.5" aria-hidden="true" />
            </button>
          )}
          <button type="button" title="Set audience" aria-label={`Set audience for ${folder.name}`} onClick={onAudience} className="inline-flex h-6 w-6 items-center justify-center rounded hover:bg-primary/10 text-admin-fg-muted hover:text-primary">
            <Users className="w-3.5 h-3.5" aria-hidden="true" />
          </button>
          <button type="button" title="Add subfolder" aria-label={`Add subfolder to ${folder.name}`} onClick={onCreateChild} className="inline-flex h-6 w-6 items-center justify-center rounded hover:bg-primary/10 text-admin-fg-muted hover:text-primary">
            <FolderPlus className="w-3.5 h-3.5" aria-hidden="true" />
          </button>
          <button type="button" title="Edit" aria-label={`Edit folder ${folder.name}`} onClick={onEdit} className="inline-flex h-6 w-6 items-center justify-center rounded hover:bg-primary/10 text-admin-fg-muted hover:text-primary">
            <Pencil className="w-3.5 h-3.5" aria-hidden="true" />
          </button>
          <button
            type="button"
            title="Delete"
            aria-label={`Delete folder ${folder.name}`}
            onClick={onDelete}
            disabled={isBusy}
            className="inline-flex h-6 w-6 items-center justify-center rounded hover:bg-[var(--admin-danger-tint)] text-admin-fg-muted hover:text-danger-strong disabled:opacity-50"
          >
            <Trash2 className="w-3.5 h-3.5" aria-hidden="true" />
          </button>
        </div>
      </div>

      {expanded && hasChildren && (
        <div className="mt-0.5">{children}</div>
      )}
    </div>
  );
}

/** Icon for a material file kind (pdf | audio | video | image | document). */
function MaterialKindIcon({ kind }: { kind: MaterialFileDto['kind'] }) {
  switch (kind) {
    case 'audio':
      return <Music className="w-5 h-5 text-admin-fg-muted" aria-hidden="true" />;
    case 'video':
      return <Video className="w-5 h-5 text-admin-fg-muted" aria-hidden="true" />;
    case 'image':
      return <ImageIcon className="w-5 h-5 text-admin-fg-muted" aria-hidden="true" />;
    case 'document':
      return <FileIcon className="w-5 h-5 text-admin-fg-muted" aria-hidden="true" />;
    case 'pdf':
    default:
      return <FileText className="w-5 h-5 text-admin-fg-muted" aria-hidden="true" />;
  }
}

function formatBytes(bytes?: number | null): string {
  if (bytes == null || bytes === 0) return '';
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(0)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}
