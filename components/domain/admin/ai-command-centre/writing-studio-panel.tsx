'use client';

import { useState } from 'react';
import Link from 'next/link';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccWritingApi } from '@/lib/api/aicc-writing';
import { Notice, StatusBadge, usd, useAccData, useCanEdit, useIsSuperAdmin } from './shared';
import WritingAssessPanel from './writing-assess-panel';
import WritingExamplesPanel from './writing-examples-panel';
import WritingGeneratePanel, { type ModelAnswerTarget } from './writing-generate-panel';
import WritingImportPanel from './writing-import-panel';
import WritingLibraryPanel, { type OpenRequest } from './writing-library-panel';
import WritingRevalidationPanel from './writing-revalidation-panel';

type Section = 'generate' | 'assess' | 'library' | 'import' | 'examples' | 'existing';

const SECTIONS: Array<{ id: Section; label: string }> = [
  { id: 'generate', label: 'Generate' },
  { id: 'assess', label: 'Assess a candidate letter' },
  { id: 'library', label: 'Library and analysis' },
  { id: 'import', label: 'Import case notes' },
  { id: 'examples', label: 'Correction examples' },
  { id: 'existing', label: 'Existing answers report' },
];

/** The Writing studio (owner specification v2.1, section 06): generate original case notes and model answers, import existing notes, see the evidence behind
 *  every sentence, edit with a previewed scope, export, and report on the existing Model Answers. The live Writing Assessment stays observe-only: nothing here
 *  changes candidate marking. Paid calls are refused unless every switch on the banner is on. */
export default function WritingStudioPanel() {
  const canEdit = useCanEdit();
  const isSuper = useIsSuperAdmin();
  const readiness = useAccData(() => aiccWritingApi.readiness());
  const r = readiness.data;
  const [section, setSection] = useState<Section>('generate');
  const [openRequest, setOpenRequest] = useState<OpenRequest | null>(null);
  const [answerFor, setAnswerFor] = useState<ModelAnswerTarget | null>(null);

  function openVersion(versionId: string) {
    setOpenRequest({ versionId, nonce: Date.now() });
    setSection('library');
  }

  function modelAnswer(target: ModelAnswerTarget) {
    setAnswerFor(target);
    setSection('generate');
  }

  return (
    <div className="space-y-4">
      {readiness.error ? <Notice tone="error">{readiness.error}</Notice> : null}
      {r ? (
        <Card>
          <CardHeader>
            <CardTitle>Writing Factory readiness</CardTitle>
            <CardDescription>
              Paid calls are refused unless every switch below is on. Validators, imports, human editing and approval always work without them. Change the switches on the{' '}
              <Link className="underline" href={r.tunablesPage}>
                Tunables page
              </Link>
              .
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-3 text-sm">
            <div className="flex flex-wrap items-center gap-2">
              <Badge variant={r.generationEnabled ? 'success' : 'warning'}>generation {r.generationEnabled ? 'ON' : 'OFF'}</Badge>
              <Badge variant={r.writingPaidCallsAllowed ? 'info' : 'muted'}>Writing paid calls {r.writingPaidCallsAllowed ? 'allowed' : 'off ($0 rule)'}</Badge>
              <Badge variant={r.reviewEnabled ? 'success' : 'muted'}>model reviews {r.reviewEnabled ? 'ON' : 'OFF'}</Badge>
              <Badge variant={r.allowedProviders.length > 0 ? 'info' : 'warning'}>providers: {r.allowedProviders.length > 0 ? r.allowedProviders.join(', ') : 'none allowed yet'}</Badge>
              <Badge variant="muted">
                spent today {usd(r.spentTodayUsd)} of {r.dailyCapUsd > 0 ? usd(r.dailyCapUsd) : 'no limit'}
              </Badge>
              <span className="inline-flex items-center gap-1">
                agent <StatusBadge status={r.agentActivation} />
              </span>
              <Badge variant={r.provider ? 'info' : 'warning'}>
                {r.provider ? `bundle ${r.bundleNumber ?? '-'} (${r.bundleEnvironment ?? 'draft'}): ${r.provider} / ${r.model}${r.reasoningEffort ? ` / ${r.reasoningEffort}` : ''}` : 'no usable bundle'}
              </Badge>
              <Badge variant={r.blindRelevanceEnabled ? 'muted' : 'warning'}>blind relevance {r.blindRelevanceEnabled ? 'on' : 'off'}</Badge>
              <Badge variant={r.importerAvailable ? 'muted' : 'warning'}>PDF and Word import {r.importerAvailable ? 'available' : 'not available yet'}</Badge>
              <Button size="sm" variant="ghost" onClick={() => readiness.reload()}>
                Refresh
              </Button>
            </div>
            {r.blockers.length > 0 ? (
              <div className="rounded-admin-lg border border-admin-border p-3">
                <p className="mb-1 text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Before a job can spend anything</p>
                <ul className="list-disc space-y-1 pl-5">
                  {r.blockers.map((b) => (
                    <li key={b}>{b}</li>
                  ))}
                </ul>
                {r.missingDependencies.length > 0 ? (
                  <p className="mt-2 text-xs text-admin-fg-muted">Still open on the agent: {r.missingDependencies.join('; ')}</p>
                ) : null}
              </div>
            ) : (
              <Notice tone="ok">Every switch is on: jobs can run. Each paid call is written to the usage ledger with its cost.</Notice>
            )}
          </CardContent>
        </Card>
      ) : null}

      <nav aria-label="Writing studio sections" className="flex flex-wrap gap-2">
        {SECTIONS.map((s) => (
          <Button key={s.id} size="sm" variant={section === s.id ? 'primary' : 'outline'} aria-pressed={section === s.id} onClick={() => setSection(s.id)}>
            {s.label}
          </Button>
        ))}
      </nav>

      {section === 'generate' ? (
        <WritingGeneratePanel
          readiness={r ?? null}
          canEdit={canEdit}
          answerFor={answerFor}
          onClearAnswerFor={() => setAnswerFor(null)}
          onOpenVersion={openVersion}
        />
      ) : null}
      {section === 'assess' ? <WritingAssessPanel readiness={r ?? null} canEdit={canEdit} /> : null}
      {section === 'library' ? <WritingLibraryPanel canEdit={canEdit} isSuper={isSuper} openRequest={openRequest} onModelAnswer={modelAnswer} /> : null}
      {section === 'import' ? <WritingImportPanel readiness={r ?? null} canEdit={canEdit} onOpenVersion={openVersion} onModelAnswer={modelAnswer} /> : null}
      {section === 'examples' ? <WritingExamplesPanel readiness={r ?? null} canEdit={canEdit} isSuper={isSuper} /> : null}
      {section === 'existing' ? <WritingRevalidationPanel readiness={r ?? null} /> : null}

      <Card>
        <CardHeader>
          <CardTitle>What this studio does not do</CardTitle>
        </CardHeader>
        <CardContent className="space-y-1 text-sm text-admin-fg-muted">
          <p>
            Approval, staging and publication happen in the Library and publishing tab, and need a Super Admin. Approved assets publish inside the Command Centre library; the website
            import data is for the website&apos;s own admin import, and nothing is published to the live site automatically.
          </p>
          <p>
            The consistency run of an approved answer through the staging Writing Assessment (acceptance test AT-W8) is not built: it needs a staging-safe entry into candidate marking,
            which is frozen (pending owner decision D-02). The live Writing Assessment, paper OCR and candidate marking are untouched.
          </p>
        </CardContent>
      </Card>
    </div>
  );
}
