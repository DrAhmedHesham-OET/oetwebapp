'use client';

import { useState } from 'react';
import { ShieldCheck } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi, type AccChainVerification } from '@/lib/api/ai-command-centre';
import { Notice, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData } from './shared';

/** The append-only, hash-chained audit log (AT-G6). Super Admin only; the server refuses everyone else. */
export default function AuditPanel() {
  const [entityKind, setEntityKind] = useState('');
  const { data, error, loading } = useAccData(() => aiCommandCentreApi.audit({ entityKind: entityKind || undefined, take: 200 }), entityKind);
  const [check, setCheck] = useState<AccChainVerification | null>(null);
  const [checkError, setCheckError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function verify() {
    setBusy(true);
    setCheckError(null);
    try {
      setCheck(await aiCommandCentreApi.verifyAudit());
    } catch (e) {
      setCheckError(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Audit log</CardTitle>
        <CardDescription>
          Every edit, approval, override, promotion, rollback and publication is recorded with who, when and the before and after. Entries cannot be edited or
          deleted: each one carries the hash of the one before it, and the database refuses updates and deletes.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        <div className="flex flex-wrap items-center gap-2">
          <select aria-label="Entity" className={`${fieldClass} w-auto`} value={entityKind} onChange={(e) => setEntityKind(e.target.value)}>
            <option value="">All entities</option>
            {['agent', 'bundle', 'pointer', 'job', 'asset', 'asset_version'].map((k) => (
              <option key={k} value={k}>
                {k}
              </option>
            ))}
          </select>
          <Button variant="outline" size="sm" disabled={busy} onClick={() => void verify()}>
            <ShieldCheck className="h-4 w-4" aria-hidden="true" />
            {busy ? 'Checking...' : 'Verify the chain'}
          </Button>
        </div>
        {check ? (
          <Notice tone={check.intact ? 'ok' : 'error'}>
            {check.intact
              ? `Chain intact: ${check.entriesChecked} entries checked.`
              : `Chain broken at entry ${check.firstBrokenSeq}: ${check.problem}`}
          </Notice>
        ) : null}
        {checkError ? <Notice tone="error">{checkError}</Notice> : null}
        {error ? <Notice tone="error">{error}</Notice> : null}
        {loading && !data ? <p className="text-admin-fg-muted">Loading...</p> : null}
        <div className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>#</th>
                <th className={thClass}>When</th>
                <th className={thClass}>Who</th>
                <th className={thClass}>Action</th>
                <th className={thClass}>Entity</th>
                <th className={thClass}>Reason</th>
              </tr>
            </thead>
            <tbody>
              {(data?.items ?? []).map((a) => (
                <tr key={a.id}>
                  <td className={tdClass}>{a.seq}</td>
                  <td className={tdClass}>{formatTime(a.occurredAt)}</td>
                  <td className={tdClass}>
                    {a.actorName} <Badge variant="muted">{a.actorRole}</Badge>
                  </td>
                  <td className={tdClass}>{a.action}</td>
                  <td className={tdClass}>
                    {a.entityKind} <code className="text-xs">{a.entityId.slice(0, 8)}</code>
                  </td>
                  <td className={tdClass}>{a.reason ?? 'None'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </CardContent>
    </Card>
  );
}
