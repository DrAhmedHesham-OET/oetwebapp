'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { Trash2, Upload, Wand2 } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { Input } from '@/components/admin/ui/input';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { isApiError } from '@/lib/api';
import {
  deleteLiveRunAsset,
  fetchLiveRunAssets,
  generateSyntheticLiveRunAssets,
  uploadLiveRunAsset,
  type LiveRunAsset,
} from '@/lib/ai-assistant/sami-live-run-api';

function errorText(err: unknown, fallback: string): string {
  if (isApiError(err)) return err.userMessage || err.message || fallback;
  return err instanceof Error && err.message ? err.message : fallback;
}

function toBase64(buffer: ArrayBuffer): string {
  const bytes = new Uint8Array(buffer);
  let binary = '';
  const chunk = 0x8000;
  for (let i = 0; i < bytes.length; i += chunk) {
    binary += String.fromCharCode.apply(null, Array.from(bytes.subarray(i, i + chunk)));
  }
  return btoa(binary);
}

/**
 * The files the SCN_ATTACH pack puts on a turn. Synthetic ones are generated on the server (documents and
 * images drawn with known contents, voice notes from the platform's text-to-speech). Real ones (handwriting,
 * a noisy phone recording, a real scan, an Egyptian Arabic voice note) are uploaded here with a role, so the
 * SAME file is asked of every model under test.
 */
export function SamiLiveRunAssets() {
  const [items, setItems] = useState<LiveRunAsset[]>([]);
  const [roles, setRoles] = useState<string[]>([]);
  const [role, setRole] = useState('');
  const [facts, setFacts] = useState('');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const fileRef = useRef<HTMLInputElement | null>(null);

  const refresh = useCallback(async () => {
    try {
      const body = await fetchLiveRunAssets();
      setItems(body.items);
      setRoles(body.roles);
      setRole((current) => current || body.roles[0] || '');
    } catch (err) {
      setMessage(errorText(err, 'Could not load the assets.'));
    }
  }, []);

  useEffect(() => {
    void refresh();
  }, [refresh]);

  const generate = async () => {
    setBusy(true);
    setMessage(null);
    try {
      const result = await generateSyntheticLiveRunAssets();
      setMessage(
        `Generated ${result.added.length} synthetic asset(s); ${result.total} in the store.` +
          (result.notes.length > 0 ? ` Not generated: ${result.notes.join(' | ')}` : ''),
      );
      await refresh();
    } catch (err) {
      setMessage(errorText(err, 'Could not generate the synthetic assets.'));
    } finally {
      setBusy(false);
    }
  };

  const upload = async () => {
    const file = fileRef.current?.files?.[0];
    if (!file || !role) {
      setMessage('Choose a file and a role first.');
      return;
    }

    setBusy(true);
    setMessage(null);
    try {
      const buffer = await file.arrayBuffer();
      // Facts separated by ";" and alternatives by "|", for example: 350|three hundred and fifty ; 15 January 2027
      const expectedFacts = facts
        .split(';')
        .map((line) =>
          line
            .split('|')
            .map((part) => part.trim())
            .filter(Boolean),
        )
        .filter((alternatives) => alternatives.length > 0);
      await uploadLiveRunAsset({
        name: file.name,
        mimeType: file.type || 'application/octet-stream',
        dataBase64: toBase64(buffer),
        role,
        expectedFacts,
      });
      if (fileRef.current) fileRef.current.value = '';
      setFacts('');
      setMessage(`Uploaded ${file.name} as ${role}.`);
      await refresh();
    } catch (err) {
      setMessage(errorText(err, 'The upload failed.'));
    } finally {
      setBusy(false);
    }
  };

  const remove = async (id: string) => {
    setBusy(true);
    try {
      await deleteLiveRunAsset(id);
      await refresh();
    } catch (err) {
      setMessage(errorText(err, 'Could not remove the asset.'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Card>
      <CardHeader className="flex-col items-start gap-1">
        <CardTitle>Assets for the attachment pack</CardTitle>
        <CardDescription>
          Type <code>SCN_ATTACH</code> in the intent box to attach these to the 19 PDF, scan, screenshot and voice
          questions. The same files are used for every model. Held in memory on this server (a restart empties them).
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4 p-4 pt-0 sm:p-5 sm:pt-0">
        <div className="flex flex-wrap items-center gap-3">
          <Button type="button" variant="secondary" onClick={generate} disabled={busy}>
            <Wand2 className="h-4 w-4" aria-hidden="true" />
            Generate synthetic set
          </Button>
          <span className="text-xs text-admin-fg-muted">
            Documents and images are drawn on the server; voice notes use the platform text-to-speech.
          </span>
        </div>

        <div className="grid grid-cols-1 gap-3 md:grid-cols-2">
          <label className="space-y-1 text-xs font-medium text-admin-fg-strong">
            File (PDF, image or audio, up to 20 MB)
            <input ref={fileRef} type="file" className="block w-full text-xs" disabled={busy} />
          </label>
          <NativeSelect
            label="Role"
            hint="Which questions this file answers."
            value={role}
            onChange={(e) => setRole(e.target.value)}
            options={roles.map((r) => ({ value: r, label: r }))}
            disabled={busy}
          />
          <div className="md:col-span-2">
            <Input
              label="Facts the file contains (optional)"
              hint="Used to score the extraction layer apart from the model. Separate facts with ; and alternatives with |. Example: 320|three hundred and twenty ; 15 January 2027"
              value={facts}
              onChange={(e) => setFacts(e.target.value)}
              disabled={busy}
              autoComplete="off"
            />
          </div>
        </div>
        <div>
          <Button type="button" onClick={upload} disabled={busy}>
            <Upload className="h-4 w-4" aria-hidden="true" />
            Upload
          </Button>
        </div>

        {message ? <p className="text-xs text-admin-fg-default">{message}</p> : null}

        {items.length === 0 ? (
          <p className="text-xs text-admin-fg-muted">No assets yet.</p>
        ) : (
          <ul className="divide-y divide-admin-border rounded-admin border border-admin-border">
            {items.map((a) => (
              <li key={a.id} className="flex flex-wrap items-center gap-2 p-2 text-xs">
                <Badge variant={a.source === 'uploaded' ? 'primary' : 'secondary'} intensity="tinted" size="sm">
                  {a.source}
                </Badge>
                <span className="font-medium text-admin-fg-strong">{a.name}</span>
                <span className="text-admin-fg-muted">
                  {a.role} · {a.kind} · {(a.bytes / 1024).toFixed(0)} KB · {a.expectedFactCount} facts
                </span>
                <Button
                  type="button"
                  variant="ghost"
                  size="sm"
                  className="ml-auto"
                  onClick={() => remove(a.id)}
                  disabled={busy}
                  aria-label={`Remove ${a.name}`}
                >
                  <Trash2 className="h-4 w-4" aria-hidden="true" />
                </Button>
              </li>
            ))}
          </ul>
        )}
      </CardContent>
    </Card>
  );
}
