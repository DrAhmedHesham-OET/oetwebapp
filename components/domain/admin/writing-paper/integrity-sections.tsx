'use client';

import { Badge } from '@/components/admin/ui/badge';
import type { WritingPaperAdminAttemptDetail } from '@/lib/writing/paper-types';
import { DASH, fmtDateTime } from './format';

/**
 * The booklet-text incident controls on one paper letter (owner brief 10 Nov 2026,
 * docs/WRITING-PAPER-BOOKLET-INCIDENT-2026-11-10.md): the stage-by-stage trace, what was left out as not the candidate's
 * writing, what the second read saw on each page, every photo check, the candidate's checks and corrections, and where
 * each published correction came from on the pages.
 */
export function PaperIntegritySections({ detail }: { detail: WritingPaperAdminAttemptDetail }) {
  const trace = detail.trace ?? [];
  const excluded = detail.excluded ?? [];
  const provenance = detail.provenance ?? [];
  const checks = detail.sourceChecks ?? [];
  const rounds = detail.candidateRounds ?? [];
  const findingMap = detail.findingMap ?? [];

  return (
    <>
      {trace.length > 0 ? (
        <section aria-label="Assessment trace" className="overflow-x-auto rounded-admin-lg border border-admin-border p-3">
          <h4 className="text-sm font-semibold text-admin-fg-strong">Assessment trace (every stage, what it saw, what it decided)</h4>
          <table className="mt-2 w-full text-left text-xs">
            <thead className="text-admin-fg-muted">
              <tr>
                <th className="pr-3 font-medium">#</th>
                <th className="pr-3 font-medium">Stage</th>
                <th className="pr-3 font-medium">Ran</th>
                <th className="pr-3 font-medium">Provider</th>
                <th className="pr-3 font-medium">What it saw</th>
                <th className="pr-3 font-medium">Decision</th>
                <th className="pr-3 font-medium">Detail</th>
                <th className="font-medium">Time</th>
              </tr>
            </thead>
            <tbody>
              {trace.map((row) => (
                <tr key={row.order} className="border-t border-admin-border align-top">
                  <td className="py-1 pr-3">{row.order}</td>
                  <td className="py-1 pr-3 font-medium text-admin-fg-strong">{row.stage}</td>
                  <td className="py-1 pr-3">{row.invoked}</td>
                  <td className="py-1 pr-3">{row.provider ?? DASH}</td>
                  <td className="py-1 pr-3">{row.input}</td>
                  <td className="py-1 pr-3">{row.decision}</td>
                  <td className="py-1 pr-3">{row.detail || DASH}</td>
                  <td className="py-1">{row.at ? fmtDateTime(row.at) : DASH}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {detail.pageOrderNote ? <p className="mt-2 text-xs text-admin-fg-muted">{detail.pageOrderNote}</p> : null}
        </section>
      ) : null}

      {excluded.length > 0 ? (
        <section aria-label="Left out as not the candidate's writing" className="rounded-admin-lg border border-admin-border p-3">
          <h4 className="text-sm font-semibold text-admin-fg-strong">Left out as not the candidate&rsquo;s writing</h4>
          <ul className="mt-2 space-y-1 text-sm">
            {excluded.map((e, i) => (
              <li key={`x${i}`}>
                <Badge variant="muted" size="sm">{e.kind.replace(/_/g, ' ')}</Badge>{' '}
                <span className="text-admin-fg-muted">page {e.page}:</span>{' '}
                {e.text ? <span className="font-medium text-admin-fg-strong">&ldquo;{e.text}&rdquo;</span> : null}{' '}
                <span className="text-admin-fg-muted">{e.reason}</span>
              </li>
            ))}
          </ul>
        </section>
      ) : null}

      {provenance.length > 0 ? (
        <section aria-label="What the second read saw" className="rounded-admin-lg border border-admin-border p-3">
          <h4 className="text-sm font-semibold text-admin-fg-strong">What the second read saw on each page</h4>
          <div className="mt-2 space-y-3">
            {provenance.map((p) => (
              <div key={p.pageId}>
                <p className="text-xs text-admin-fg-muted">
                  Page {p.pageNo} · kind {p.kind ?? 'answer'} · {p.readable === false ? 'NOT readable' : 'readable'}
                  {p.issues.length > 0 ? ` · issues: ${p.issues.join(', ')}` : ''}
                  {p.printedPageNumber ? ` · printed page number ${p.printedPageNumber}` : ''}
                </p>
                <ul className="mt-1 space-y-0.5 text-sm">
                  {p.lines.map((l, i) => (
                    <li key={`${p.pageId}-${i}`} className={l.newParagraph ? 'mt-2' : undefined}>
                      <Badge variant={l.origin === 'printed' ? 'danger' : l.origin === 'uncertain' ? 'warning' : 'success'} size="sm">{l.origin}</Badge>{' '}
                      <span className={l.origin === 'printed' ? 'text-admin-fg-muted line-through' : 'text-admin-fg-strong'} dir="ltr">{l.text}</span>
                      {l.box ? <span className="ml-1 text-xs text-admin-fg-muted">[{l.box.join(', ')}]</span> : null}
                    </li>
                  ))}
                </ul>
              </div>
            ))}
          </div>
        </section>
      ) : null}

      {checks.length > 0 ? (
        <section aria-label="Photo checks" className="rounded-admin-lg border border-admin-border p-3">
          <h4 className="text-sm font-semibold text-admin-fg-strong">Photo checks (transcript against the photographs)</h4>
          <ul className="mt-2 space-y-3 text-sm">
            {checks.map((c, i) => (
              <li key={`s${i}`}>
                <p>
                  <Badge variant={c.outcome === 'verified' || c.outcome === 'confirmed' ? 'success' : c.outcome === 'unavailable' ? 'danger' : 'warning'} size="sm">
                    {c.mode}: {c.outcome}
                  </Badge>{' '}
                  <span className="text-admin-fg-muted">verdict {c.verdict} · {fmtDateTime(c.at)}{c.model ? ` · ${c.model}` : ''}</span>
                </p>
                {c.notes ? <p className="text-xs text-admin-fg-muted">{c.notes}</p> : null}
                <CheckList title="Asked" items={c.asked} />
                <CheckList title="Results" items={c.itemResults} />
                <CheckList title="Not the candidate's handwriting" items={c.notHandwritten} />
                <CheckList title="Handwriting missing from the transcript" items={c.missing} />
                <CheckList title="Lines removed as printed (shown to the check)" items={c.removedAsPrinted} />
              </li>
            ))}
          </ul>
        </section>
      ) : null}

      {rounds.length > 0 ? (
        <section aria-label="Candidate checks and corrections" className="rounded-admin-lg border border-admin-border p-3">
          <h4 className="text-sm font-semibold text-admin-fg-strong">Candidate checks and corrections</h4>
          <ul className="mt-2 space-y-1 text-sm">
            {rounds.map((r, i) => (
              <li key={`r${i}`}>
                <Badge variant={r.outcome === 'applied' || r.outcome === 'accepted' ? 'success' : r.outcome === 'not_confirmed' ? 'warning' : 'muted'} size="sm">
                  {r.kind}: {r.outcome.replace(/_/g, ' ')}
                </Badge>{' '}
                <span className="text-admin-fg-muted">{fmtDateTime(r.at)} · {r.changedWords} word(s) changed ({r.changedPercent}%)</span>
                {r.message ? <span className="block text-xs text-admin-fg-muted">{r.message}</span> : null}
              </li>
            ))}
          </ul>
        </section>
      ) : null}

      {findingMap.length > 0 ? (
        <section aria-label="Corrections mapped to the pages" className="overflow-x-auto rounded-admin-lg border border-admin-border p-3">
          <h4 className="text-sm font-semibold text-admin-fg-strong">Published corrections mapped to the pages</h4>
          <table className="mt-2 w-full text-left text-xs">
            <thead className="text-admin-fg-muted">
              <tr>
                <th className="pr-3 font-medium">Criterion</th>
                <th className="pr-3 font-medium">Severity</th>
                <th className="pr-3 font-medium">Quoted wording</th>
                <th className="pr-3 font-medium">Page</th>
                <th className="pr-3 font-medium">Origin</th>
                <th className="font-medium">Candidate&rsquo;s own text</th>
              </tr>
            </thead>
            <tbody>
              {findingMap.map((f, i) => (
                <tr key={`m${i}`} className="border-t border-admin-border align-top">
                  <td className="py-1 pr-3">{f.criterion}</td>
                  <td className="py-1 pr-3">{f.severity}</td>
                  <td className="py-1 pr-3" dir="ltr">&ldquo;{f.wording}&rdquo;</td>
                  <td className="py-1 pr-3">{f.page ?? DASH}</td>
                  <td className="py-1 pr-3">{f.origin.replace(/_/g, ' ')}</td>
                  <td className="py-1">
                    <Badge variant={f.supported ? 'success' : 'danger'} size="sm">{f.supported ? 'yes' : 'NO'}</Badge>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
      ) : null}
    </>
  );
}

function CheckList({ title, items }: { title: string; items: string[] }) {
  if (items.length === 0) return null;
  return (
    <div className="mt-1">
      <p className="text-xs font-medium text-admin-fg-muted">{title}</p>
      <ul className="ml-4 list-disc text-xs">
        {items.map((item, i) => (
          <li key={`${title}-${i}`} dir="ltr">{item}</li>
        ))}
      </ul>
    </div>
  );
}
