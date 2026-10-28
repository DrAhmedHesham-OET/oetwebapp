'use client';

import { useCallback, useEffect, useState } from 'react';
import { RefreshCw, ShieldCheck, Wrench } from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import {
  fetchPaidAccessAudit,
  reconcilePaidAccess,
  type PaidAccessAuditDto,
  type PaidAccessReconcileDto,
} from '@/lib/api';

const EVIDENCE_LABEL: Record<string, string> = { gateway: 'Card / gateway payment', proof: 'Approved payment proof' };

function formatWhen(value: string) {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? value : date.toLocaleString();
}

/**
 * Orders > Access check. Read-only on open: lists paid, active packages whose content a learner cannot reach because
 * of a leftover per-user switch (or a broken plan link), so the owner can see who is affected and what was repaired.
 * "Repair" removes only the switches that were written BEFORE the package became usable; anything written after is
 * left for a person. No candidate screenshot needed: e-mail addresses are masked by the server.
 */
export default function AccessAuditPanel() {
  const { user } = useAuth();
  const canRepair = hasPermission(user?.adminPermissions, AdminPermission.BillingWrite, AdminPermission.BillingSubscriptionWrite);

  const [audit, setAudit] = useState<PaidAccessAuditDto | null>(null);
  const [result, setResult] = useState<PaidAccessReconcileDto | null>(null);
  const [loading, setLoading] = useState(true);
  const [repairing, setRepairing] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setAudit(await fetchPaidAccessAudit());
    } catch (err: unknown) {
      setError((err as { userMessage?: string; message?: string })?.userMessage
        ?? (err as { message?: string })?.message
        ?? 'Could not run the access check.');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  async function handleRepair() {
    setRepairing(true);
    try {
      const done = await reconcilePaidAccess();
      setResult(done);
      toast.success(
        done.switchesCleared > 0
          ? `Repaired ${done.learnersRepaired} learner(s): ${done.switchesCleared} leftover switch(es) removed.`
          : 'Nothing to repair.',
      );
      await load();
    } catch (err: unknown) {
      toast.error((err as { userMessage?: string; message?: string })?.userMessage
        ?? (err as { message?: string })?.message
        ?? 'Repair failed.');
    } finally {
      setRepairing(false);
    }
  }

  return (
    <div className="space-y-4">
      <Card>
        <CardContent className="flex flex-col gap-3 p-4 sm:flex-row sm:items-center sm:justify-between">
          <div className="flex items-start gap-3">
            <ShieldCheck className="mt-0.5 h-5 w-5 shrink-0 text-[var(--admin-primary)]" aria-hidden="true" />
            <div>
              <p className="text-sm font-semibold text-admin-fg-strong">Paid access check</p>
              <p className="text-sm text-admin-fg-muted">
                Active packages with verified payment (card payment or approved proof) should open every module they
                include with no manual switch. This lists the ones that do not, and why.
              </p>
            </div>
          </div>
          <div className="flex shrink-0 gap-2">
            <Button
              variant="outline"
              size="sm"
              startIcon={<RefreshCw className="h-4 w-4" />}
              onClick={() => void load()}
              disabled={loading || repairing}
            >
              Run check
            </Button>
            {canRepair ? (
              <Button
                variant="primary"
                size="sm"
                startIcon={<Wrench className="h-4 w-4" />}
                onClick={() => void handleRepair()}
                disabled={loading || repairing || !audit || audit.repairable === 0}
              >
                {repairing ? 'Repairing…' : 'Repair leftover switches'}
              </Button>
            ) : null}
          </div>
        </CardContent>
      </Card>

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

      {result ? (
        <InlineAlert variant="success" title="Last repair">
          {result.learnersRepaired} learner(s) repaired, {result.switchesCleared} switch(es) removed,{' '}
          {result.leftForReview} item(s) left for review. Each repair is in the audit log.
        </InlineAlert>
      ) : null}

      {audit ? (
        <>
          <p className="text-sm text-admin-fg-muted">
            Checked {audit.verifiedPaidActive.toLocaleString()} active paid package(s) at {formatWhen(audit.generatedAt)}.{' '}
            {audit.adminGrantedActive.toLocaleString()} admin-granted package(s) were not checked (an admin may restrict
            those on purpose).{' '}
            <strong className="text-admin-fg-strong">
              {audit.affected === 0 ? 'No paid learner is missing included content.' : `${audit.affected} learner package(s) affected, ${audit.repairable} repairable now.`}
            </strong>
          </p>

          {audit.items.length > 0 ? (
            <div className="overflow-x-auto rounded-xl border border-admin-border">
              <table className="w-full min-w-[640px] text-left text-sm">
                <thead className="bg-admin-bg-subtle text-xs uppercase tracking-wide text-admin-fg-muted">
                  <tr>
                    <th className="px-3 py-2">Learner</th>
                    <th className="px-3 py-2">Package</th>
                    <th className="px-3 py-2">Paid by</th>
                    <th className="px-3 py-2">Active since</th>
                    <th className="px-3 py-2">What hides the content</th>
                  </tr>
                </thead>
                <tbody>
                  {audit.items.map((item) => (
                    <tr key={item.subscriptionId} className="border-t border-admin-border align-top">
                      <td className="px-3 py-2">
                        <div className="font-medium text-admin-fg-strong">{item.learnerEmail || item.userId}</div>
                        <div className="text-xs text-admin-fg-muted">{item.userId}</div>
                      </td>
                      <td className="px-3 py-2">{item.planCode}</td>
                      <td className="px-3 py-2">{EVIDENCE_LABEL[item.paymentEvidence] ?? item.paymentEvidence}</td>
                      <td className="px-3 py-2">{formatWhen(item.activatedAt)}</td>
                      <td className="space-y-1 px-3 py-2">
                        {item.issues.map((issue, index) => (
                          <div key={`${issue.code}-${index}`} className="flex items-start gap-2">
                            <Badge variant={issue.repairable ? 'warning' : 'danger'}>
                              {issue.repairable ? 'Repairable' : 'Review'}
                            </Badge>
                            <span>{issue.detail}</span>
                          </div>
                        ))}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : null}
        </>
      ) : loading ? (
        <p className="text-sm text-muted">Running the check…</p>
      ) : null}
    </div>
  );
}
