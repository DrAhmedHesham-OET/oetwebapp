'use client';

import { useEffect, useRef, useState } from 'react';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccWritingApi } from '@/lib/api/aicc-writing';
import { Notice, useAccData, useCanEdit, useIsSuperAdmin } from './shared';
import SetupChecklist from './setup-checklist';
import { useAccUrlState } from './url-state';
import WritingAssessPanel from './writing-assess-panel';
import WritingExamplesPanel from './writing-examples-panel';
import WritingGeneratePanel, { type ModelAnswerTarget } from './writing-generate-panel';
import WritingImportPanel from './writing-import-panel';
import WritingLibraryPanel, { type OpenRequest } from './writing-library-panel';
import WritingReleasePanel from './writing-release-panel';
import WritingRevalidationPanel from './writing-revalidation-panel';

type Section = 'generate' | 'release' | 'assess' | 'library' | 'import' | 'examples' | 'existing';

// Where the Writing Factory was left (its section, and the open task and version) during this visit to the page. The hub's tab bar keeps only `?view=` when
// another tab is chosen, so without this, going to another tab and back would lose the open task. Memory only: a reload or a link starts from the address.
let lastPlace: { section: Section; asset: string | null; version: string | null } | null = null;

const SECTIONS: Array<{ id: Section; label: string }> = [
  { id: 'generate', label: 'Generate' },
  { id: 'release', label: 'Release to Practice' },
  { id: 'assess', label: 'Assess a candidate letter' },
  { id: 'library', label: 'Library and analysis' },
  { id: 'import', label: 'Import case notes' },
  { id: 'examples', label: 'Correction examples' },
  { id: 'existing', label: 'Existing answers report' },
];

/** The Writing studio (owner specification v2.1, section 06): generate original case notes and model answers, import existing notes, see the evidence behind
 *  every sentence, edit with a previewed scope, export, and report on the existing Model Answers. The live Writing Assessment stays observe-only: nothing here
 *  changes candidate marking. Paid calls are refused unless every item on the readiness checklist is fixed. */
export default function WritingStudioPanel() {
  const canEdit = useCanEdit();
  const isSuper = useIsSuperAdmin();
  const readiness = useAccData(() => aiccWritingApi.readiness());
  const r = readiness.data;
  // An address that names a task or a version (a refresh, a link from another tab) opens the library section, where that item is shown.
  const url = useAccUrlState();
  const urlAsset = url.get('asset');
  const urlVersion = url.get('version');
  const [section, setSection] = useState<Section>(() => (urlAsset || urlVersion ? 'library' : (lastPlace?.section ?? 'generate')));
  // Coming back from another hub tab: the task that was open is put back in the address (an address that names one wins).
  const restoring = useRef(!urlAsset && !urlVersion && lastPlace?.asset ? lastPlace : null);
  const setUrl = url.set;
  useEffect(() => {
    const r = restoring.current;
    if (r) setUrl({ asset: r.asset, version: r.version });
    // Once, on arrival.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  useEffect(() => {
    if (restoring.current && !urlAsset && !urlVersion) return; // the address is still being put back
    restoring.current = null;
    lastPlace = { section, asset: urlAsset, version: urlVersion };
  }, [section, urlAsset, urlVersion]);
  // A section is mounted the first time it is opened and then kept (hidden when another is shown), so switching tabs never loses typed text, uploaded pages or
  // a running generation. A section nobody opened is not mounted, so the page does not load every tab at once.
  const [visited, setVisited] = useState<ReadonlySet<Section>>(() => new Set<Section>([section]));
  const [openRequest, setOpenRequest] = useState<OpenRequest | null>(null);
  const [answerFor, setAnswerFor] = useState<ModelAnswerTarget | null>(null);
  // Bumped when a generation is refused, so the checklist at the top reads the fresh state.
  const [checklistKey, setChecklistKey] = useState(0);
  // Generate, Assess and Import keep what you typed while hidden. The three data views (library, examples, existing answers) are remounted each time you
  // come back to them from another section, so they never show a stale list or a version list that lacks the version you just created.
  const [entry, setEntry] = useState({ library: 0, examples: 0, existing: 0 });

  function go(next: Section) {
    setVisited((cur) => (cur.has(next) ? cur : new Set<Section>([...cur, next])));
    if (next !== section && (next === 'library' || next === 'examples' || next === 'existing')) {
      setEntry((cur) => ({ ...cur, [next]: cur[next] + 1 }));
    }

    setSection(next);
  }

  function openVersion(versionId: string) {
    setOpenRequest({ versionId, nonce: Date.now() });
    go('library');
  }

  function modelAnswer(target: ModelAnswerTarget) {
    setAnswerFor(target);
    go('generate');
  }

  function shown(id: Section) {
    return visited.has(id);
  }

  return (
    <div className="space-y-4">
      {readiness.error ? <Notice tone="error">{readiness.error}</Notice> : null}
      {/* The letter-assessment section renders its own checklist, so this one is not repeated above it. */}
      {section !== 'assess' ? <SetupChecklist key={checklistKey} factory="writing" onChanged={() => readiness.reload()} /> : null}

      <nav aria-label="Writing studio sections" className="flex flex-wrap gap-2">
        {SECTIONS.map((s) => (
          <Button key={s.id} size="sm" variant={section === s.id ? 'primary' : 'outline'} aria-pressed={section === s.id} onClick={() => go(s.id)}>
            {s.label}
          </Button>
        ))}
      </nav>

      {shown('generate') ? (
        <div hidden={section !== 'generate'}>
          <WritingGeneratePanel
            readiness={r ?? null}
            canEdit={canEdit}
            answerFor={answerFor}
            onClearAnswerFor={() => setAnswerFor(null)}
            onOpenVersion={openVersion}
            onRefused={() => setChecklistKey((k) => k + 1)}
            onImport={() => go('import')}
          />
        </div>
      ) : null}
      {shown('release') ? (
        <div hidden={section !== 'release'}>
          <WritingReleasePanel />
        </div>
      ) : null}
      {shown('assess') ? (
        <div hidden={section !== 'assess'}>
          <WritingAssessPanel readiness={r ?? null} canEdit={canEdit} />
        </div>
      ) : null}
      {shown('library') ? (
        <div hidden={section !== 'library'}>
          <WritingLibraryPanel key={entry.library} canEdit={canEdit} isSuper={isSuper} openRequest={openRequest} onOpened={() => setOpenRequest(null)} onModelAnswer={modelAnswer} />
        </div>
      ) : null}
      {shown('import') ? (
        <div hidden={section !== 'import'}>
          <WritingImportPanel readiness={r ?? null} canEdit={canEdit} onOpenVersion={openVersion} onModelAnswer={modelAnswer} />
        </div>
      ) : null}
      {shown('examples') ? (
        <div hidden={section !== 'examples'}>
          <WritingExamplesPanel key={entry.examples} readiness={r ?? null} canEdit={canEdit} isSuper={isSuper} />
        </div>
      ) : null}
      {shown('existing') ? (
        <div hidden={section !== 'existing'}>
          <WritingRevalidationPanel key={entry.existing} readiness={r ?? null} />
        </div>
      ) : null}

      <Card>
        <CardHeader>
          <CardTitle>What this studio does not do</CardTitle>
        </CardHeader>
        <CardContent className="space-y-1 text-sm text-admin-fg-muted">
          <p>
            Review, approval, staging and publication are on the same screen as the task: open it in Library and analysis and use the version workflow at the top. The server decides
            each step, and approval, staging and publication need a Super Admin. Approved assets publish inside the Command Centre library; the website import data is for the
            website&apos;s own admin import, and nothing is published to the live site automatically.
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
