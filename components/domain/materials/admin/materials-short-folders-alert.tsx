'use client';

import { useEffect, useState } from 'react';
import Link from 'next/link';
import { ArrowRight, FolderX } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { adminGetMaterialExpectedCounts, type MaterialDownloadAuditReport } from '@/lib/materials-api';

type Row = MaterialDownloadAuditReport['expectedCounts'][number];

const AUDIT_HREF = '/admin/content/materials?tab=downloads';

function describe(row: Row): string {
  switch (row.status) {
    case 'short': {
      const waiting = row.drafts > 0 ? ` (${row.drafts} uploaded but not published)` : '';
      return `${row.published} of ${row.expected} published, ${row.expected - row.published} missing${waiting}`;
    }
    case 'over':
      return `${row.published} published, ${row.published - row.expected} more than the ${row.expected} expected`;
    case 'folder_not_found':
      return 'Folder not found (renamed or deleted?)';
    default:
      return 'Entry cannot be read';
  }
}

/**
 * Admin Home: Course Materials folders that hold fewer (or more) files than the admin said they should
 * (Settings > All backend tunables > Materials > "Expected file count per folder"). It reads its own small
 * endpoint, so it never depends on the dashboard payload, and it renders nothing while every folder is as
 * expected or on any error (a 403 included).
 */
export function MaterialsShortFoldersAlert() {
  const [rows, setRows] = useState<Row[]>([]);

  useEffect(() => {
    let cancelled = false;
    adminGetMaterialExpectedCounts()
      .then((next) => {
        if (!cancelled) setRows(next.filter((row) => row.status !== 'ok'));
      })
      .catch(() => {
        if (!cancelled) setRows([]);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  if (rows.length === 0) return null;

  return (
    <section aria-label="Course Materials folders need attention">
      <Card surface="tinted-warning">
        <CardHeader>
          <CardTitle className="flex flex-wrap items-center gap-2">
            <FolderX className="h-5 w-5 shrink-0" aria-hidden="true" />
            <span>Course Materials folder{rows.length === 1 ? '' : 's'} not as expected</span>
            <Badge variant="warning" size="sm">{rows.length}</Badge>
          </CardTitle>
        </CardHeader>
        <CardContent>
          <div className="space-y-3">
            <ul className="space-y-1.5 text-sm">
              {rows.map((row) => (
                <li key={row.path}>
                  <span className="font-medium text-admin-fg-strong">{row.path}</span>
                  <span className="text-admin-fg-muted"> — {describe(row)}</span>
                </li>
              ))}
            </ul>
            <Button asChild variant="primary" size="sm" endIcon={<ArrowRight className="h-3.5 w-3.5" />}>
              <Link href={AUDIT_HREF}>Open Download audit</Link>
            </Button>
          </div>
        </CardContent>
      </Card>
    </section>
  );
}
