'use client';

import { useEffect, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi, type AccAssetDetail } from '@/lib/api/ai-command-centre';
import { aiccWritingApi } from '@/lib/api/aicc-writing';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData } from './shared';
import WritingAssetDetail from './writing-asset-detail';

export interface OpenRequest {
  versionId: string;
  nonce: number;
}

interface Props {
  canEdit: boolean;
  isSuper: boolean;
  openRequest: OpenRequest | null;
  onModelAnswer: (target: { versionId: string; title: string }) => void;
}

/** The Writing assets of the Command Centre library: search, open a version and see its full analysis. Approval, staging and publication are in the
 *  shared Library and publishing tab (they need a Super Admin and the where-used list); this view is for reading, editing and exporting a draft. */
export default function WritingLibraryPanel({ canEdit, isSuper, openRequest, onModelAnswer }: Props) {
  const [status, setStatus] = useState('');
  const [search, setSearch] = useState('');
  const [committedSearch, setCommittedSearch] = useState('');
  useEffect(() => {
    const t = setTimeout(() => setCommittedSearch(search), 300);
    return () => clearTimeout(t);
  }, [search]);
  const list = useAccData(() => aiccWritingApi.assets({ status, search: committedSearch }), `${status}|${committedSearch}`);

  const [assetId, setAssetId] = useState<string | null>(null);
  const [versionId, setVersionId] = useState<string | null>(null);
  const [openError, setOpenError] = useState<string | null>(null);
  const detail = useAccData<AccAssetDetail | null>(() => (assetId ? aiCommandCentreApi.asset(assetId) : Promise.resolve(null)), assetId ?? 'none');
  const versions = detail.data && detail.data.asset.id === assetId ? detail.data.versions : [];

  // Another tab asked to open a version (a finished job, a new import): resolve its asset, then show it.
  useEffect(() => {
    if (!openRequest) return;
    let off = false;
    aiCommandCentreApi
      .version(openRequest.versionId)
      .then((r) => {
        if (off) return;
        setOpenError(null);
        setAssetId(r.version.assetId);
        setVersionId(openRequest.versionId);
      })
      .catch((e: unknown) => {
        if (!off) setOpenError(errorText(e));
      });
    return () => {
      off = true;
    };
  }, [openRequest]);

  const reloadAsset = detail.reload;
  function selectVersion(id: string) {
    setVersionId(id);
    // A version that was just created (an edit, a model answer) is not in the loaded list yet.
    if (!versions.some((v) => v.id === id)) reloadAsset();
  }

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
                    <td className={tdClass}>{a.profession ?? '-'}</td>
                    <td className={tdClass}>
                      v{a.currentVersionNumber ?? '-'} <StatusBadge status={a.currentStatus} />
                    </td>
                    <td className={tdClass}>{a.publishedVersionId ? <Badge variant="success">published</Badge> : <span className="text-admin-fg-muted">-</span>}</td>
                    <td className={tdClass}>{formatTime(a.updatedAt)}</td>
                    <td className={tdClass}>
                      <Button
                        size="sm"
                        variant="outline"
                        onClick={() => {
                          setAssetId(a.id);
                          setVersionId(a.currentVersionId);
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

      {detail.error ? <Notice tone="error">{detail.error}</Notice> : null}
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
  );
}
