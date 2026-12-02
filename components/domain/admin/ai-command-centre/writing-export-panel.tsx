'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccWritingApi, type WrAnalysis, type WrExportFormat, type WrFidelityReport, type WrWebsiteExport } from '@/lib/api/aicc-writing';
import { Notice, errorText, fieldClass, statusLabel } from './shared';
import { saveBlob } from './writing-ui';

interface Props {
  analysis: WrAnalysis;
  isSuper: boolean;
}

const FORMATS: Array<{ format: WrExportFormat; label: string; ext: string }> = [
  { format: 'pdf', label: 'PDF', ext: 'pdf' },
  { format: 'docx', label: 'Editable document (DOCX)', ext: 'docx' },
  { format: 'json', label: 'Structured JSON', ext: 'json' },
  { format: 'markdown', label: 'Markdown', ext: 'md' },
];

const APPROVED = new Set(['approved', 'staged', 'published']);

/** Exports of an approved version (AT-W7, F04) and the website import data. The renderers and the fidelity check belong to the shared export layer; this
 *  panel only calls them. Publication to the live website is NOT automated: approved assets publish inside the Command Centre library, and the website
 *  JSON below feeds the website's existing admin import, where a person decides. */
export default function WritingExportPanel({ analysis }: Props) {
  const approved = APPROVED.has(analysis.status);
  const [busy, setBusy] = useState<string | null>(null);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [fidelity, setFidelity] = useState<WrFidelityReport | null>(null);
  const [website, setWebsite] = useState<WrWebsiteExport | null>(null);

  const slug = analysis.assetTitle.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '').slice(0, 40) || 'writing-task';

  async function download(f: (typeof FORMATS)[number]) {
    setBusy(f.format);
    setMessage(null);
    try {
      // A draft is exported as a review copy marked DRAFT - NOT APPROVED (owner brief 1 Dec 2026, section 05); only an approved version gives the clean file.
      const blob = await aiccWritingApi.exportFile(analysis.versionId, f.format, !approved);
      saveBlob(blob, `${slug}-v${analysis.versionNumber}${approved ? '' : '-DRAFT'}.${f.ext}`);
      setMessage({ tone: 'ok', text: approved ? `${f.label} downloaded.` : `${f.label} review copy downloaded (marked DRAFT - NOT APPROVED).` });
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(null);
    }
  }

  async function checkFidelity() {
    setBusy('fidelity');
    setMessage(null);
    try {
      setFidelity(await aiccWritingApi.exportFidelity(analysis.versionId));
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(null);
    }
  }

  async function loadWebsite() {
    setBusy('website');
    setMessage(null);
    try {
      setWebsite(await aiccWritingApi.websiteJson(analysis.versionId));
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(null);
    }
  }

  async function copy(text: string, what: string) {
    try {
      await navigator.clipboard.writeText(text);
      setMessage({ tone: 'ok', text: `${what} copied.` });
    } catch {
      setMessage({ tone: 'error', text: 'The browser did not allow copying. Select the text and copy it by hand.' });
    }
  }

  const importText = website ? JSON.stringify(website.importJson, null, 2) : '';

  return (
    <Card>
      <CardHeader>
        <CardTitle>Export and website data</CardTitle>
        <CardDescription>
          {approved
            ? 'Every export is rendered from this exact approved version, and the fidelity check compares the visible text of each format with it.'
            : `This version's status is "${statusLabel(analysis.status)}": every format downloads as a review copy marked DRAFT - NOT APPROVED, for checking only. The fidelity check and the website data need an approved version.`}{' '}
          Publication to the live website is not automated here: approved assets publish inside the Command Centre library, and the website JSON feeds the website&apos;s
          existing admin import.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        <div className="flex flex-wrap gap-2">
          {FORMATS.map((f) => (
            <Button key={f.format} size="sm" variant="outline" disabled={busy !== null} loading={busy === f.format} onClick={() => void download(f)}>
              {approved ? f.label : `${f.label} (review copy)`}
            </Button>
          ))}
          <Button size="sm" variant="outline" disabled={!approved || busy !== null} loading={busy === 'fidelity'} onClick={() => void checkFidelity()}>
            Check export fidelity
          </Button>
          <Button size="sm" disabled={!approved || busy !== null} loading={busy === 'website'} onClick={() => void loadWebsite()}>
            Website import data
          </Button>
        </div>
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

        {fidelity ? (
          <div className="space-y-1">
            <Badge variant={fidelity.allMatch ? 'success' : 'danger'}>{fidelity.allMatch ? 'every export matches the approved text' : 'an export DIFFERS from the approved text'}</Badge>
            <ul className="space-y-1">
              {fidelity.checks.map((c) => (
                <li key={c.format} className="flex flex-wrap items-center gap-2">
                  <Badge variant={c.match ? 'success' : 'danger'} size="sm">
                    {c.format}
                  </Badge>
                  <span className="text-xs text-admin-fg-muted">{c.detail}</span>
                </li>
              ))}
            </ul>
          </div>
        ) : null}

        {website ? (
          <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
            {website.notes.map((n) => (
              <p key={n} className="text-xs text-admin-fg-muted">
                {n}
              </p>
            ))}
            <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Task import JSON (the website&apos;s own import shape)</p>
            <textarea readOnly className={`${fieldClass} h-48 font-mono text-xs`} value={importText} aria-label="Website task import JSON" />
            <div className="flex flex-wrap gap-2">
              <Button size="sm" variant="outline" onClick={() => void copy(importText, 'The task JSON')}>
                Copy the JSON
              </Button>
              <Button size="sm" variant="outline" onClick={() => saveBlob(new Blob([importText], { type: 'application/json' }), `${slug}-v${analysis.versionNumber}.website.json`)}>
                Download the JSON
              </Button>
            </div>
            <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">
              Case-note lines ({website.companion.caseNoteLines.length}) for the website&apos;s case-note editor
            </p>
            <textarea readOnly className={`${fieldClass} h-28 text-xs`} value={website.companion.caseNoteLines.join('\n')} aria-label="Case-note lines" />
            {website.companion.modelAnswerLetterText ? (
              <>
                <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">
                  Model answer letter text ({website.companion.bodyWords ?? 0} body words) for the website&apos;s model-answer import
                </p>
                <textarea readOnly className={`${fieldClass} h-40 text-xs`} value={website.companion.modelAnswerLetterText} aria-label="Model answer letter text" />
                <Button size="sm" variant="outline" onClick={() => void copy(website.companion.modelAnswerLetterText ?? '', 'The letter text')}>
                  Copy the letter text
                </Button>
              </>
            ) : null}
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}
