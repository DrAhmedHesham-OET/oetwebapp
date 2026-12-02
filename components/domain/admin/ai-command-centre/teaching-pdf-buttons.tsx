'use client';

import { useState } from 'react';
import { Button } from '@/components/admin/ui/button';
import { aiccLibraryApi } from '@/lib/api/aicc-library';
import { Notice, errorText } from './shared';

const APPROVED = new Set(['approved', 'staged', 'published']);

/** The separate PDFs the owner asked for (brief of 17 Nov 2026): case notes and model answer for Writing; candidate card and interlocutor card for Speaking. */
const PDFS = {
  writing: [
    { kind: 'case-notes', label: 'Case Notes PDF' },
    { kind: 'model-answer', label: 'Model Answer PDF' },
    { kind: 'pack', label: 'Practice pack PDF' },
    // For reviewers only: the exact saved version with line numbers, relevance labels, findings, the relevance comparison and approvals.
    { kind: 'review-pack', label: 'Internal review pack (confidential)' },
  ],
  speaking: [
    // Three separate outputs of one scenario (owner brief, Speaking Factory): the two one-page cards, and the confidential persona as its own file.
    { kind: 'candidate', label: '1. Candidate card PDF' },
    { kind: 'interlocutor', label: '2. Role-player card PDF' },
    { kind: 'persona', label: '3. Internal persona PDF (confidential)' },
    { kind: 'pack', label: 'Cards 1 + 2 together PDF' },
  ],
} as const;

interface Props {
  skill: 'writing' | 'speaking';
  versionId: string;
  /** The version's status. An approved, staged or published version downloads the clean file; any other status downloads a watermarked review copy. */
  status: string;
}

/** The exam-style PDFs of one Writing task or Speaking scenario. Approved: the clean, print-ready file with its provenance. Not yet approved: a review copy
 *  marked DRAFT - NOT APPROVED on every page, so the owner can check it on paper before signing it off. Every download is audited by the server. */
export default function TeachingPdfButtons({ skill, versionId, status }: Props) {
  const approved = APPROVED.has(status);
  const [busy, setBusy] = useState<string | null>(null);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);

  async function download(kind: string) {
    setBusy(kind);
    setMessage(null);
    try {
      const r = await aiccLibraryApi.downloadTeachingPdf(skill, versionId, kind, !approved);
      setMessage({ tone: 'ok', text: `Downloaded ${r.fileName}.` });
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(null);
    }
  }

  return (
    <div className="space-y-2">
      <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">{approved ? 'Print-ready PDFs' : 'PDFs for checking on paper (review copy)'}</p>
      <div className="flex flex-wrap gap-2">
        {PDFS[skill].map((f) => (
          <Button key={f.kind} size="sm" variant="outline" disabled={busy !== null} loading={busy === f.kind} onClick={() => void download(f.kind)}>
            {approved ? f.label : `${f.label} (review copy)`}
          </Button>
        ))}
      </div>
      <p className="text-xs text-admin-fg-muted">
        {approved
          ? 'Original practice layouts built from this approved version. Internal files print the approval in the footer; candidate sheets print only the version number.'
          : `This version is ${status.replace(/_/g, ' ')}, not approved. The file is marked DRAFT - NOT APPROVED on every page and is for your checking only; approve the version to print the clean file.`}
        {skill === 'speaking'
          ? ' Cards 1 and 2 are the only hand-outs (the scenario checks warn when a card is too long for one page). The internal persona holds the hidden information and disclosure rules: it is confidential, is never given to a candidate and is never part of a card.'
          : ' The Case Notes PDF is the candidate sheet: it prints no line numbers, relevance labels, content hash or approver, only the version number. The internal review pack is confidential and is never given to a candidate.'}
      </p>
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
    </div>
  );
}
