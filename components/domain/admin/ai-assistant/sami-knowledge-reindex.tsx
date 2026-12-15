'use client';

import { useState } from 'react';
import { RefreshCw } from 'lucide-react';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { reindexCompanionKnowledge, type CompanionReindexResult } from '@/lib/api/companion-knowledge-reindex';

/**
 * Rebuilds the Sami knowledge corpus so edited support-knowledge and platform-map chunks (for example the Writing
 * assessment wording) are what retrieval serves. Admin-only, on demand, audited by the server.
 */
export function SamiKnowledgeReindex() {
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<CompanionReindexResult | null>(null);
  const [error, setError] = useState<string | null>(null);

  async function run() {
    setBusy(true);
    setError(null);
    try {
      setResult(await reindexCompanionKnowledge());
    } catch (e) {
      const message = (e as Error).message;
      setError(
        /timed out/i.test(message)
          ? 'The request timed out, but the rebuild keeps running on the server. Check again in a few minutes: unchanged chunks are skipped, so running it again only finishes the rest.'
          : message,
      );
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card className="mt-4">
      <CardHeader>
        <CardTitle>Rebuild Sami knowledge</CardTitle>
        <CardDescription>
          Re-indexes the approved Sami knowledge corpus (support articles, platform map, official facts) so the latest
          wording is served. May call the embedding provider. Safe to run again: unchanged chunks are skipped.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        <Button variant="outline" size="sm" disabled={busy} onClick={() => void run()}>
          <RefreshCw className="h-4 w-4" aria-hidden="true" />
          {busy ? 'Rebuilding...' : 'Rebuild knowledge'}
        </Button>
        {error ? <p role="alert" className="text-danger-strong">Rebuild failed: {error}</p> : null}
        {result ? (
          <div className="space-y-1 text-admin-fg-muted">
            <p>
              Sources written: <strong>{result.sourcesWritten}</strong>; chunks written:{' '}
              <strong>{result.chunksWritten}</strong>; unchanged: {result.chunksUnchanged}; embedded:{' '}
              {result.chunksEmbedded}.
            </p>
            {result.warnings.length > 0 ? (
              <ul className="list-disc pl-5">
                {result.warnings.map((w) => (
                  <li key={w}>{w}</li>
                ))}
              </ul>
            ) : null}
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}
