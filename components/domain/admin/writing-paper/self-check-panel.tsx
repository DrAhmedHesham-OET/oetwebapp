'use client';

import { useState } from 'react';
import { ShieldCheck } from 'lucide-react';
import { SettingsSection } from '@/components/admin/layout/admin-settings-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { runWritingPaperSelfCheck } from '@/lib/writing/paper-api';
import type { WritingPaperSelfCheck } from '@/lib/writing/paper-types';
import { errorText } from './format';

export function PaperSelfCheckPanel() {
  const [result, setResult] = useState<WritingPaperSelfCheck | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const run = async () => {
    setBusy(true);
    setError(null);
    try {
      setResult(await runWritingPaperSelfCheck());
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  };

  return (
    <SettingsSection
      id="self-check"
      title="Paper-Based self-check"
      description="Runs the confidence gate on golden clinical cases (doses, frequency abbreviations, dates, negations, crossed-out text) and the booklet-text incident cases T01-T17 (printed instructions in both booklet versions, a candidate who writes instruction-like words, faulty extraction, the photo-check decision, the feedback check, the Suggested fix label, the correction limit) on the server. It runs only when you click, calls no AI provider and never runs automatically."
      actions={
        <Button variant="primary" size="sm" startIcon={<ShieldCheck className="h-4 w-4" />} onClick={() => void run()} loading={busy}>
          Run self-check
        </Button>
      }
    >
      <div className="space-y-3">
        {error ? <p role="alert" className="text-sm text-danger-strong">{error}</p> : null}
        {result ? (
          <>
            <p role="status" aria-live="polite" className="flex flex-wrap items-center gap-2 text-sm text-admin-fg-strong">
              <Badge variant="success">{result.passed} passed</Badge>
              <Badge variant={result.failed > 0 ? 'danger' : 'muted'}>{result.failed} failed</Badge>
            </p>
            <div className="overflow-x-auto">
              <table className="w-full text-sm">
                <caption className="sr-only">Self-check cases</caption>
                <thead>
                  <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
                    <th scope="col" className="px-3 py-2 text-start">Case</th>
                    <th scope="col" className="px-3 py-2 text-start">Result</th>
                    <th scope="col" className="px-3 py-2 text-start">Expected</th>
                    <th scope="col" className="px-3 py-2 text-start">Actual</th>
                  </tr>
                </thead>
                <tbody>
                  {result.cases.map((c) => (
                    <tr key={c.name} className="border-t border-admin-border align-top">
                      <th scope="row" className="px-3 py-2 text-start font-medium text-admin-fg-strong">{c.name}</th>
                      <td className="px-3 py-2">
                        {c.passed ? <Badge variant="success" size="sm">Pass</Badge> : <Badge variant="danger" size="sm">Fail</Badge>}
                      </td>
                      <td className="px-3 py-2 text-admin-fg-default">{c.expected}</td>
                      <td className="px-3 py-2 text-admin-fg-default">{c.actual}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </>
        ) : !error ? (
          <p className="text-sm text-admin-fg-muted">Not run in this session.</p>
        ) : null}
      </div>
    </SettingsSection>
  );
}
