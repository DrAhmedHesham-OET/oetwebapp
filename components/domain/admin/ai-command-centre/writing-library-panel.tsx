'use client';

import { useEffect, useRef, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi, type AccAssetDetail } from '@/lib/api/ai-command-centre';
import { aiccWritingApi } from '@/lib/api/aicc-writing';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData } from './shared';
import { useAccUrlState } from './url-state';
import WritingAssetDetail from './writing-asset-detail';

export interface OpenRequest {
  versionId: string;
  nonce: number;
}

interface Props {
  canEdit: boolean;
  isSuper: boolean;
  openRequest: OpenRequest | null;
  /** Called once the requested version is open, so the request is not acted on again when this view is shown the next time. */
  onOpened?: () => void;
  onModelAnswer: (target: { versionId: string; title: string }) => void;
}

/** The Writing assets of the Command Centre library: search, open a version and work on it on one screen (its analysis, editing and exports, and the
 *  version workflow: review, findings, approval, staging and publication, each decided by the server). The open task and version are kept in the address
 *  (`?asset=&version=`), so a refresh or a link opens the same one. */
export default function WritingLibraryPanel({ canEdit, isSuper, openRequest, onOpened, onModelAnswer }: Props) {
  const [status, setStatus] = useState('');
  const [search, setSearch] = useState('');
  const [committedSearch, setCommittedSearch] = useState('');
  useEffect(() => {
    const t = setTimeout(() => setCommittedSearch(search), 300);
    return () => clearTimeout(t);
  }, [search]);
  const list = useAccData(() => aiccWritingApi.assets({ status, search: committedSearch }), `${status}|${committedSearch}`);

  const url = useAccUrlState();
  const setUrl = url.set;
  const assetId = url.get('asset');
  const urlVersion = url.get('version');
  const [openError, setOpenError] = useState<string | null>(null);
  // A version this screen was just told exists (an edit, a model answer, a finished job) before the loaded list has it.
  const [known, setKnown] = useState<string | null>(null);
  const detail = useAccData<AccAssetDetail | null>(() => (assetId ? aiCommandCentreApi.asset(assetId) : Promise.resolve(null)), assetId ?? 'none');
  const shown = detail.data && detail.data.asset.id === assetId ? detail.data : null;
  const versions = shown?.versions ?? [];

  // A version with no task beside it (another section asked to open one, or a pasted link): find its task, then show it.
  const wanted = openRequest?.versionId ?? (assetId ? null : urlVersion);
  const wantedNonce = openRequest?.nonce ?? 0;
  useEffect(() => {
    if (!wanted) return;
    let off = false;
    aiCommandCentreApi
      .version(wanted)
      .then((r) => {
        if (off) return;
        setOpenError(null);
        setKnown(wanted);
        setUrl({ asset: r.version.assetId, version: wanted });
        onOpened?.();
      })
      .catch((e: unknown) => {
        if (!off) setOpenError(errorText(e));
      });
    return () => {
      off = true;
    };
    // `setUrl` and `onOpened` are rebuilt on every render; the wanted version (and the request's nonce) is the real trigger.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [wanted, wantedNonce]);

  // A version that was just saved, while the task's version list is read again: it is shown as loading, never as "not found", until the new list arrives.
  const [awaiting, setAwaiting] = useState<string | null>(null);
  useEffect(() => {
    if (!detail.loading) setAwaiting(null);
  }, [detail.loading, detail.data]);

  // Open always shows something or says exactly why not: the version in the address, else the task's current version, else its newest one.
  const listed = urlVersion ? versions.some((v) => v.id === urlVersion) : false;
  const awaitingList = Boolean(shown && urlVersion && !listed && urlVersion === awaiting);
  const versionMissing = Boolean(shown && urlVersion && !listed && urlVersion !== known && !detail.loading);
  const fallbackVersion = shown ? (shown.asset.currentVersionId ?? versions[0]?.id ?? null) : null;
  const isWriting = !shown || shown.asset.skill === 'writing';
  const failed = Boolean(detail.error) && !shown && !detail.loading;
  const versionId = !assetId || !isWriting || failed || awaitingList ? null : urlVersion && !versionMissing ? urlVersion : fallbackVersion;

  const reloadAsset = detail.reload;
  function selectVersion(id: string) {
    setKnown(id);
    setUrl({ version: id });
    // A version that was just created is not in the loaded list yet; re-selecting the open one means its status moved. Both need the list read again.
    if (id === versionId || !versions.some((v) => v.id === id)) {
      if (!versions.some((v) => v.id === id)) setAwaiting(id);
      reloadAsset();
    }
  }

  const detailRef = useRef<HTMLDivElement | null>(null);
  useEffect(() => {
    if (assetId) detailRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }, [assetId, versionId]);

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Writing library</CardTitle>
          <CardDescription>
            Every Writing task the studio holds. Versions never change after they are created; an edit or a new model answer is always a new version.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          <div className="flex flex-wrap gap-2">
            <input aria-label="Status" placeholder="Status, e.g. in_review" className={`${fieldClass} w-48`} value={status} onChange={(e) => setStatus(e.target.value.trim())} />
            <input aria-label="Search" placeholder="Search title or topic" className={`${fieldClass} w-64`} value={search} onChange={(e) => setSearch(e.target.value)} />
            <Button size="sm" variant="ghost" onClick={() => list.reload()}>
              Refresh
            </Button>
          </div>
          {list.error ? <Notice tone="error">{list.error}</Notice> : null}
          {openError ? <Notice tone="error">{openError}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Title</th>
                  <th className={thClass}>Profession</th>
                  <th className={thClass}>Current</th>
                  <th className={thClass}>Live</th>
                  <th className={thClass}>Updated</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {(list.data?.items ?? []).map((a) => (
                  <tr key={a.id}>
                    <td className={tdClass}>
                      {a.title}
                      {a.requiresSecondApproval ? (
                        <Badge variant="info" className="ml-2">
                          two approvals
                        </Badge>
                      ) : null}
                    </td>
                    <td className={tdClass}>{a.profession ?? 'Not set'}</td>
                    <td className={tdClass}>
                      {a.currentVersionNumber != null ? `v${a.currentVersionNumber}` : 'No version'} <StatusBadge status={a.currentStatus} kind="version" />
                    </td>
                    <td className={tdClass}>{a.publishedVersionId ? <Badge variant="success">published</Badge> : <span className="text-admin-fg-muted">Not published</span>}</td>
                    <td className={tdClass}>{formatTime(a.updatedAt)}</td>
                    <td className={tdClass}>
                      <Button
                        size="sm"
                        variant="outline"
                        onClick={() => {
                          setOpenError(null);
                          // No current version recorded: the address carries the task only and the newest version is shown.
                          setUrl({ asset: a.id, version: a.currentVersionId });
                          if (a.id === assetId) detailRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' });
                        }}
                      >
                        Open
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!list.loading && (list.data?.items.length ?? 0) === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No Writing assets yet. Generate or import one.</p> : null}
          </div>
        </CardContent>
      </Card>

      <div ref={detailRef} className="space-y-4">
        {detail.error && !detail.loading ? <Notice tone="error">This task could not be opened: {detail.error}</Notice> : null}
        {(assetId && !shown && detail.loading && !versionId) || awaitingList ? <p className="text-sm text-admin-fg-muted">Opening...</p> : null}
        {shown && !isWriting ? (
          <Notice tone="info">
            This is not a Writing task (it is a {shown.asset.skill} {shown.asset.assetType.replace(/_/g, ' ')}), so it cannot be shown here. Open it on the Library and publishing tab.
          </Notice>
        ) : null}
        {shown && isWriting && versions.length === 0 ? (
          <Notice tone="info">This task has no saved version yet, so there is nothing to open. Generate or import its case notes first.</Notice>
        ) : null}
        {versionMissing ? (
          <Notice tone="info">
            The version in the address was not found on this task.{fallbackVersion ? ' Its current version is shown instead.' : ''}
          </Notice>
        ) : null}
        {versionId ? (
          <WritingAssetDetail
            key={versionId}
            versionId={versionId}
            versions={versions}
            canEdit={canEdit}
            isSuper={isSuper}
            onSelectVersion={selectVersion}
            onModelAnswer={onModelAnswer}
          />
        ) : null}
      </div>
    </div>
  );
}
