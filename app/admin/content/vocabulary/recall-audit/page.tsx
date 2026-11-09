'use client';

import { useState } from 'react';
import Link from 'next/link';
import { ArrowLeft, Download, Play, ShieldCheck } from 'lucide-react';
import { AdminCatalogLayout } from '@/components/admin/layout/admin-catalog-layout';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Badge } from '@/components/admin/ui/badge';
import { Input } from '@/components/admin/ui/input';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import {
  Dialog,
  DialogContent,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/admin/ui/dialog';
import { Toast } from '@/components/ui/alert';
import { adminRunRecallCanonicalAudit, type RecallAuditReport } from '@/lib/api';

type ToastState = { variant: 'success' | 'error'; message: string } | null;

const REASON_LABELS: Record<string, string> = {
  american_to_british: 'American to British',
  american_to_british_text: 'American to British (text)',
  american_to_british_list: 'American to British (list)',
  canonical_form: 'One canonical form',
  frequencies_added: 'Frequencies added',
  frequency_invariant: 'Frequency re-derived',
  filled_from_merged: 'Filled from merged entry',
  audio_kept_from_merged: 'Audio kept',
};

function reasonLabel(reason: string) {
  if (reason.startsWith('merged_into:')) return 'Merged away (archived)';
  return REASON_LABELS[reason] ?? reason;
}

export default function AdminRecallAuditPage() {
  const [report, setReport] = useState<RecallAuditReport | null>(null);
  const [running, setRunning] = useState<'preview' | 'apply' | null>(null);
  const [toast, setToast] = useState<ToastState>(null);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [typed, setTyped] = useState('');

  async function run(apply: boolean) {
    setRunning(apply ? 'apply' : 'preview');
    try {
      const result = await adminRunRecallCanonicalAudit(apply);
      setReport(result);
      setToast({
        variant: 'success',
        message: apply
          ? `Cleanup applied: ${result.summary.rowsMergedAway} duplicate entr${result.summary.rowsMergedAway === 1 ? 'y' : 'ies'} merged, ${result.summary.spellingFixes} spelling fix(es).`
          : 'Audit finished. Nothing was changed.',
      });
    } catch (e) {
      setToast({ variant: 'error', message: (e as Error).message });
    } finally {
      setRunning(null);
      setConfirmOpen(false);
      setTyped('');
    }
  }

  function download() {
    if (!report) return;
    const blob = new Blob([JSON.stringify(report, null, 2)], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `recall-audit-${report.applied ? 'applied' : 'preview'}-${report.generatedAt.slice(0, 10)}.json`;
    a.click();
    URL.revokeObjectURL(url);
  }

  return (
    <>
      <AdminCatalogLayout
        eyebrow="CMS"
        title="Recall spelling audit"
        description="Checks every Recall word for British spelling, duplicate entries and frequency counts. Run the audit first: it changes nothing. Apply merges duplicates (frequencies are added together, learner progress is kept) and archives the merged-away entries."
        breadcrumbs={[
          { label: 'Admin', href: '/admin' },
          { label: 'Content', href: '/admin/content' },
          { label: 'Vocabulary', href: '/admin/content/vocabulary' },
          { label: 'Recall spelling audit' },
        ]}
        actions={(
          <>
            <Button variant="secondary" size="sm" asChild>
              <Link href="/admin/content/vocabulary"><ArrowLeft className="mr-1.5 h-4 w-4" />Back to vocab</Link>
            </Button>
            {report ? (
              <Button variant="secondary" size="sm" onClick={download}><Download className="mr-1.5 h-4 w-4" />Download change log</Button>
            ) : null}
            <Button variant="secondary" size="sm" disabled={running !== null} onClick={() => void run(false)}>
              <Play className="mr-1.5 h-4 w-4" />{running === 'preview' ? 'Running audit…' : 'Run audit (no changes)'}
            </Button>
            <Button variant="primary" size="sm" disabled={running !== null} onClick={() => setConfirmOpen(true)}>
              <ShieldCheck className="mr-1.5 h-4 w-4" />Apply cleanup
            </Button>
          </>
        )}
        hideViewModeToggle
        itemsClassName="flex flex-col gap-4"
      >
        {!report ? (
          <Card>
            <CardContent className="p-4 pt-4 text-sm text-admin-fg-muted">
              Nothing has been run yet. &quot;Run audit&quot; shows exactly what apply would do, with before and after for every
              change, and then discards it. Rules: one approved UK spelling per word; a hyphen, space, capital letter or
              American spelling never makes a second word; learners type any keyboard hyphen character, but no second English
              spelling is ever accepted.
            </CardContent>
          </Card>
        ) : (
          <ReportView report={report} />
        )}
      </AdminCatalogLayout>

      <Dialog open={confirmOpen} onOpenChange={setConfirmOpen}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Apply the Recall cleanup?</DialogTitle>
          </DialogHeader>
          <p className="text-sm text-admin-fg-muted">
            This merges duplicate Recall entries, adds their frequencies together, moves learner progress onto the kept entry,
            archives the merged-away entries and rewrites American spellings to British. It is written to the audit log and
            can be repeated safely. Run the audit first if you have not looked at the change list.
          </p>
          <Input label='Type APPLY to confirm' value={typed} onChange={(e) => setTyped(e.target.value)} />
          <DialogFooter>
            <Button variant="secondary" size="sm" onClick={() => setConfirmOpen(false)}>Cancel</Button>
            <Button variant="primary" size="sm" disabled={typed.trim() !== 'APPLY' || running !== null} onClick={() => void run(true)}>
              {running === 'apply' ? 'Applying…' : 'Apply cleanup'}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      {toast ? <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} /> : null}
    </>
  );
}

function ReportView({ report }: { report: RecallAuditReport }) {
  const s = report.summary;
  const v = report.verification;
  return (
  <>
    <div className="flex items-center gap-2 flex-wrap">
      <Badge variant={report.applied ? 'success' : 'secondary'} size="sm">
        {report.applied ? 'Applied' : 'Preview only: nothing changed'}
      </Badge>
      <span className="text-xs text-admin-fg-muted">{new Date(report.generatedAt).toLocaleString()}</span>
    </div>

    <div className="grid grid-cols-2 md:grid-cols-4 gap-3">
      <KpiTile label="Recall words scanned" value={s.recallWordsScanned} />
      <KpiTile label="Spelling fixes" value={s.spellingFixes} tone={s.spellingFixes ? 'warning' : 'default'} />
      <KpiTile label="Duplicate groups" value={s.duplicateGroups} tone={s.duplicateGroups ? 'warning' : 'default'} />
      <KpiTile label="Entries merged away" value={s.rowsMergedAway} />
      <KpiTile label="Frequency total before" value={s.frequencyTotalBefore} />
      <KpiTile label="Frequency total after" value={s.frequencyTotalAfter} hint="Adds together; only legacy count repairs can change the total" />
      <KpiTile label="Learner cards merged" value={s.learnerCardsMerged} hint={`${s.favouritesMerged} favourites, ${s.reviewMistakesMerged} Review Mistakes`} />
      <KpiTile label="Count repairs / text fixes" value={`${s.frequencyInvariantFixes} / ${s.freeTextFixes}`} />
    </div>

    <Card>
      <CardContent className="p-4 pt-4">
        <div className="flex items-center gap-2 mb-2">
          <h3 className="font-semibold text-admin-fg-strong">Verification</h3>
          <Badge variant={v.passed ? 'success' : 'danger'} size="sm">{v.passed ? 'All checks pass' : 'Needs attention'}</Badge>
        </div>
        <ul className="text-sm text-admin-fg-muted space-y-1">
          <li>Duplicate groups remaining: <strong className="text-admin-fg-strong">{v.remainingDuplicateGroups}</strong></li>
          <li>American spellings remaining in answers: <strong className="text-admin-fg-strong">{v.americanSpellingsRemaining}</strong></li>
          <li>Grading rule checked on {v.gradingRuleChecked} word(s) (own spelling accepted, any hyphen character accepted, American form rejected): <strong className="text-admin-fg-strong">{v.gradingRuleFailed} failed</strong></li>
          <li>Frequency counts that do not equal the sum of their sets: <strong className="text-admin-fg-strong">{v.frequencyInvariantBroken}</strong></li>
          <li>Learner progress still pointing at a merged-away entry: <strong className="text-admin-fg-strong">{v.progressLeftOnMergedRows}</strong></li>
          {v.approvedForms.map((f) => (
            <li key={f.form}>Approved site form <code>{f.form}</code>: live in <strong className="text-admin-fg-strong">{f.liveWords}</strong> entr{f.liveWords === 1 ? 'y' : 'ies'}</li>
          ))}
        </ul>
        {v.failures.length > 0 ? (
          <ul className="mt-2 text-sm text-admin-danger list-disc pl-5">
            {v.failures.map((f) => <li key={f}>{f}</li>)}
          </ul>
        ) : null}
      </CardContent>
    </Card>

    <Card>
      <CardContent className="p-4 pt-4">
        <h3 className="font-semibold text-admin-fg-strong mb-2">
          Duplicates merged{report.totalMerges > report.merges.length ? ` (showing ${report.merges.length} of ${report.totalMerges}, highest frequency first)` : ` (${report.totalMerges})`}
        </h3>
        {report.merges.length === 0 ? (
          <p className="text-sm text-admin-fg-muted">No duplicate entries found.</p>
        ) : (
          <div className="space-y-3">
            {report.merges.map((m) => (
              <div key={m.survivorId} className="rounded-admin-lg border border-admin-border p-3 text-sm">
                <div className="flex items-center gap-2 flex-wrap">
                  <strong className="text-admin-fg-strong">{m.canonicalTerm}</strong>
                  <Badge variant="success" size="sm">×{m.frequencyAfter}</Badge>
                  <span className="text-xs text-admin-fg-muted">after: {m.occurrencesAfter}</span>
                </div>
                <ul className="mt-1 text-xs text-admin-fg-muted space-y-0.5">
                  {m.members.map((x) => (
                    <li key={x.termId}>
                      {x.isSurvivor ? 'kept' : 'merged'}: <code>{x.term}</code> · {x.status}{x.professionId ? ` · ${x.professionId}` : ''} · ×{x.frequencyBefore} ({x.occurrencesBefore}) · {x.learnerCards} card(s), {x.favourites} favourite(s), {x.reviewMistakes} mistake(s)
                    </li>
                  ))}
                </ul>
              </div>
            ))}
          </div>
        )}
      </CardContent>
    </Card>

    {report.review.length > 0 ? (
      <Card>
        <CardContent className="p-4 pt-4">
          <h3 className="font-semibold text-admin-fg-strong mb-1">For your decision ({report.review.length})</h3>
          <p className="text-xs text-admin-fg-muted mb-2">{report.review[0].note}</p>
          <p className="text-sm text-admin-fg-muted">{report.review.map((r) => r.label).join(' · ')}</p>
        </CardContent>
      </Card>
    ) : null}

    <Card>
      <CardContent className="p-4 pt-4">
        <h3 className="font-semibold text-admin-fg-strong mb-2">
          Change log{report.totalChanges > report.changes.length ? ` (showing ${report.changes.length} of ${report.totalChanges}; an applied run keeps all of them in the audit log)` : ` (${report.totalChanges})`}
        </h3>
        <div className="overflow-x-auto">
          <table className="w-full text-xs">
            <thead>
              <tr className="text-left text-admin-fg-muted border-b border-admin-border">
                <th className="py-1 pr-3">Reason</th>
                <th className="py-1 pr-3">Field</th>
                <th className="py-1 pr-3">Before</th>
                <th className="py-1">After</th>
              </tr>
            </thead>
            <tbody>
              {report.changes.map((c, i) => (
                <tr key={`${c.termId}-${c.field}-${i}`} className="border-b border-admin-border align-top">
                  <td className="py-1 pr-3 whitespace-nowrap">{reasonLabel(c.reason)}</td>
                  <td className="py-1 pr-3">{c.field}</td>
                  <td className="py-1 pr-3 max-w-[22rem] break-words">{c.before ?? '-'}</td>
                  <td className="py-1 max-w-[22rem] break-words">{c.after ?? '-'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </CardContent>
    </Card>
  </>
  );
}
