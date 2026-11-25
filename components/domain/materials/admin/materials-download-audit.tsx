'use client';

import { useState } from 'react';
import { Loader2, ShieldCheck } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { adminRunMaterialDownloadAudit, type MaterialDownloadAuditReport } from '@/lib/materials-api';
import { formatTransferBytes } from '@/lib/materials-download';

const CODE_LABEL: Record<string, string> = {
  media_record_missing: 'Media record missing',
  media_not_ready: 'Media not ready',
  storage_path_missing: 'No storage path',
  size_unrecorded: 'Size not recorded',
  content_type_missing: 'Content type missing',
  storage_object_missing: 'Stored file missing',
  size_mismatch: 'Size does not match',
  hash_mismatch: 'Damaged (hash differs)',
  storage_unreadable: 'Cannot be read',
};

function expectedLabel(row: MaterialDownloadAuditReport['expectedCounts'][number]): string {
  const drafts = row.drafts > 0 ? ` ${row.drafts} more ${row.drafts === 1 ? 'is' : 'are'} Draft (not visible to learners).` : '';
  switch (row.status) {
    case 'ok': return `Complete.${drafts}`;
    case 'short': return `Missing ${row.expected - row.published}.${drafts}`;
    case 'over': return `${row.published - row.expected} more than expected: check for duplicates.${drafts}`;
    case 'folder_not_found': return 'No folder with this path (renamed or deleted). Fix the entry.';
    default: return 'Entry not understood. Use: Folder / Path=number.';
  }
}

/**
 * Download QA gate (owner brief 23 Nov 2026): one click lists every published Course Materials file with its result, the
 * totals by skill and format, and the folders big enough to need ZIP64. It only reads; nothing is repaired or changed.
 */
export function MaterialsDownloadAudit() {
  const [report, setReport] = useState<MaterialDownloadAuditReport | null>(null);
  const [running, setRunning] = useState<'quick' | 'deep' | null>(null);
  const [error, setError] = useState<string | null>(null);

  const run = async (deep: boolean) => {
    setRunning(deep ? 'deep' : 'quick');
    setError(null);
    try {
      setReport(await adminRunMaterialDownloadAudit(deep));
    } catch (e) {
      setError(e instanceof Error ? e.message : 'The audit could not run.');
    } finally {
      setRunning(null);
    }
  };

  return (
    <div className="space-y-4">
      <Card>
        <CardContent className="space-y-3 p-4">
          <div className="flex flex-wrap items-start justify-between gap-3">
            <div className="max-w-2xl space-y-1">
              <h2 className="flex items-center gap-2 text-sm font-semibold text-admin-fg-strong">
                <ShieldCheck className="h-4 w-4" aria-hidden="true" />
                Download audit
              </h2>
              <p className="text-xs text-admin-fg-muted">
                Checks that every published file resolves to a real stored file of the recorded size, so a learner can always download it. The quick check takes
                seconds. The deep check also re-reads every file and compares its SHA-256, which can take a few minutes. Nothing is changed.
              </p>
            </div>
            <div className="flex gap-2">
              <Button size="sm" onClick={() => void run(false)} disabled={running !== null}>
                {running === 'quick' ? <Loader2 className="mr-1 h-3.5 w-3.5 animate-spin" /> : null}
                Run quick audit
              </Button>
              <Button size="sm" variant="outline" onClick={() => void run(true)} disabled={running !== null}>
                {running === 'deep' ? <Loader2 className="mr-1 h-3.5 w-3.5 animate-spin" /> : null}
                Run deep audit
              </Button>
            </div>
          </div>
          {error ? <p className="text-xs font-semibold text-danger-strong">{error}</p> : null}
        </CardContent>
      </Card>

      {report ? (
        <>
          <Card>
            <CardContent className="space-y-3 p-4">
              <div className="flex flex-wrap items-center gap-2">
                <Badge variant={report.failed === 0 ? 'success' : 'danger'}>
                  {report.failed === 0 ? 'All published files pass' : `${report.failed} file${report.failed === 1 ? '' : 's'} failed`}
                </Badge>
                <span className="text-xs text-admin-fg-muted">
                  {report.deepHashCheck ? 'Deep check' : 'Quick check'} · {new Date(report.ranAt).toLocaleString()}
                </span>
              </div>
              <dl className="grid grid-cols-2 gap-3 text-sm sm:grid-cols-4">
                <div>
                  <dt className="text-xs text-admin-fg-muted">Files in library</dt>
                  <dd className="font-semibold tabular-nums text-admin-fg-strong">{report.totalFiles}</dd>
                </div>
                <div>
                  <dt className="text-xs text-admin-fg-muted">Published (audited)</dt>
                  <dd className="font-semibold tabular-nums text-admin-fg-strong">{report.publishedFiles}</dd>
                </div>
                <div>
                  <dt className="text-xs text-admin-fg-muted">Passed / failed</dt>
                  <dd className="font-semibold tabular-nums text-admin-fg-strong">
                    {report.passed} / {report.failed}
                  </dd>
                </div>
                <div>
                  <dt className="text-xs text-admin-fg-muted">Published size</dt>
                  <dd className="font-semibold tabular-nums text-admin-fg-strong">{formatTransferBytes(report.publishedBytes)}</dd>
                </div>
              </dl>
              <p className="text-xs text-admin-fg-muted">
                Current rules: download links last {report.linkMinutes} min; web files up to {report.inPageLimitMb} MB download in the page, bigger ones go to the browser&rsquo;s own
                download manager; folder ZIPs up to {report.archiveLimitGb} GB (ZIP64 is used automatically above 4 GB). Change these in Settings &gt; All backend tunables.
              </p>
            </CardContent>
          </Card>

          {report.expectedCounts.length > 0 ? (
            <Card>
              <CardContent className="space-y-2 p-4">
                <div className="flex flex-wrap items-center gap-2">
                  <h3 className="text-sm font-semibold text-admin-fg-strong">Expected file counts</h3>
                  <Badge variant={report.expectedCounts.every((row) => row.status === 'ok') ? 'success' : 'danger'}>
                    {report.expectedCounts.every((row) => row.status === 'ok')
                      ? 'Every listed folder is complete'
                      : `${report.expectedCounts.filter((row) => row.status !== 'ok').length} folder(s) need attention`}
                  </Badge>
                </div>
                <table className="w-full text-left text-xs">
                  <thead className="text-admin-fg-muted">
                    <tr>
                      <th className="py-1 font-semibold">Folder</th>
                      <th className="py-1 text-right font-semibold">Expected</th>
                      <th className="py-1 text-right font-semibold">Published</th>
                      <th className="py-1 pl-3 font-semibold">Result</th>
                    </tr>
                  </thead>
                  <tbody>
                    {report.expectedCounts.map((row) => (
                      <tr key={row.path} className="border-t border-admin-border">
                        <td className="py-1.5 font-semibold text-admin-fg-strong">{row.path}</td>
                        <td className="py-1.5 text-right tabular-nums">{row.expected}</td>
                        <td className="py-1.5 text-right tabular-nums">{row.published}</td>
                        <td className="py-1.5 pl-3 text-admin-fg-muted">
                          {expectedLabel(row)}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
                <p className="text-xs text-admin-fg-muted">Add or change entries in Settings &gt; All backend tunables &gt; Materials &gt; Expected file count per folder.</p>
              </CardContent>
            </Card>
          ) : null}

          {report.issues.length > 0 ? (
            <Card>
              <CardContent className="space-y-2 p-4">
                <h3 className="text-sm font-semibold text-admin-fg-strong">Exceptions</h3>
                <div className="overflow-x-auto">
                  <table className="w-full text-left text-xs">
                    <thead className="text-admin-fg-muted">
                      <tr>
                        <th className="py-1 pr-3 font-semibold">File</th>
                        <th className="py-1 pr-3 font-semibold">Folder</th>
                        <th className="py-1 pr-3 font-semibold">Problem</th>
                        <th className="py-1 font-semibold">Detail</th>
                      </tr>
                    </thead>
                    <tbody>
                      {report.issues.map((issue) => (
                        <tr key={`${issue.fileId}-${issue.code}`} className="border-t border-admin-border align-top">
                          <td className="py-1.5 pr-3 font-semibold text-admin-fg-strong">{issue.title}</td>
                          <td className="py-1.5 pr-3 text-admin-fg-muted">{issue.folder}</td>
                          <td className="py-1.5 pr-3">{CODE_LABEL[issue.code] ?? issue.code}</td>
                          <td className="py-1.5 text-admin-fg-muted">{issue.detail}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
                {report.issuesNotListed > 0 ? (
                  <p className="text-xs text-admin-fg-muted">{report.issuesNotListed} more exceptions are not listed here.</p>
                ) : null}
              </CardContent>
            </Card>
          ) : null}

          <div className="grid gap-4 lg:grid-cols-2">
            <Card>
              <CardContent className="space-y-2 p-4">
                <h3 className="text-sm font-semibold text-admin-fg-strong">By skill</h3>
                <table className="w-full text-left text-xs">
                  <thead className="text-admin-fg-muted">
                    <tr>
                      <th className="py-1 font-semibold">Skill</th>
                      <th className="py-1 text-right font-semibold">Files</th>
                      <th className="py-1 text-right font-semibold">Passed</th>
                      <th className="py-1 text-right font-semibold">Failed</th>
                      <th className="py-1 text-right font-semibold">Size</th>
                    </tr>
                  </thead>
                  <tbody>
                    {report.categories.map((row) => (
                      <tr key={row.subtest} className="border-t border-admin-border">
                        <td className="py-1.5 font-semibold capitalize text-admin-fg-strong">{row.subtest}</td>
                        <td className="py-1.5 text-right tabular-nums">{row.files}</td>
                        <td className="py-1.5 text-right tabular-nums">{row.passed}</td>
                        <td className="py-1.5 text-right tabular-nums">{row.failed}</td>
                        <td className="py-1.5 text-right tabular-nums">{formatTransferBytes(row.bytes)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </CardContent>
            </Card>

            <Card>
              <CardContent className="space-y-2 p-4">
                <h3 className="text-sm font-semibold text-admin-fg-strong">By file type</h3>
                <table className="w-full text-left text-xs">
                  <thead className="text-admin-fg-muted">
                    <tr>
                      <th className="py-1 font-semibold">Type</th>
                      <th className="py-1 text-right font-semibold">Files</th>
                      <th className="py-1 text-right font-semibold">Size</th>
                    </tr>
                  </thead>
                  <tbody>
                    {report.formats.map((row) => (
                      <tr key={row.format} className="border-t border-admin-border">
                        <td className="py-1.5 font-semibold uppercase text-admin-fg-strong">{row.format}</td>
                        <td className="py-1.5 text-right tabular-nums">{row.files}</td>
                        <td className="py-1.5 text-right tabular-nums">{formatTransferBytes(row.bytes)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </CardContent>
            </Card>
          </div>

          <Card>
            <CardContent className="space-y-2 p-4">
              <h3 className="text-sm font-semibold text-admin-fg-strong">Biggest folders (what a folder ZIP has to carry)</h3>
              <table className="w-full text-left text-xs">
                <thead className="text-admin-fg-muted">
                  <tr>
                    <th className="py-1 font-semibold">Folder</th>
                    <th className="py-1 text-right font-semibold">Files</th>
                    <th className="py-1 text-right font-semibold">Size</th>
                    <th className="py-1 pl-3 font-semibold">Note</th>
                  </tr>
                </thead>
                <tbody>
                  {report.largestFolders.map((row) => (
                    <tr key={row.folderId} className="border-t border-admin-border">
                      <td className="py-1.5 font-semibold text-admin-fg-strong">{row.path}</td>
                      <td className="py-1.5 text-right tabular-nums">{row.files}</td>
                      <td className="py-1.5 text-right tabular-nums">{formatTransferBytes(row.bytes)}</td>
                      <td className="py-1.5 pl-3 text-admin-fg-muted">
                        {row.overArchiveLimit ? 'Over the ZIP limit: learners download file by file' : row.needsZip64 ? 'Needs ZIP64 (over 4 GB)' : ''}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </CardContent>
          </Card>

          <Card>
            <CardContent className="space-y-2 p-4">
              <h3 className="text-sm font-semibold text-admin-fg-strong">Biggest files</h3>
              <table className="w-full text-left text-xs">
                <thead className="text-admin-fg-muted">
                  <tr>
                    <th className="py-1 font-semibold">File</th>
                    <th className="py-1 font-semibold">Folder</th>
                    <th className="py-1 font-semibold">Type</th>
                    <th className="py-1 text-right font-semibold">Size</th>
                  </tr>
                </thead>
                <tbody>
                  {report.largestFiles.map((row) => (
                    <tr key={row.fileId} className="border-t border-admin-border">
                      <td className="py-1.5 font-semibold text-admin-fg-strong">{row.title}</td>
                      <td className="py-1.5 text-admin-fg-muted">{row.folder}</td>
                      <td className="py-1.5 uppercase">{row.format}</td>
                      <td className="py-1.5 text-right tabular-nums">{formatTransferBytes(row.bytes)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </CardContent>
          </Card>
        </>
      ) : null}
    </div>
  );
}
