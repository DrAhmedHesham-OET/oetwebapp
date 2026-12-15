'use client';

import { useCallback, useEffect, useState } from 'react';
import { Button } from '@/components/admin/ui/button';
import { LinesTextarea } from '@/components/admin/ui/lines-textarea';
import { Textarea } from '@/components/admin/ui/textarea';
import { apiClient } from '@/lib/api';

interface BrandSection {
  key: string;
  label: string;
  hint: string;
  en: string;
  ar: string;
}

interface BrandProfileResponse {
  revision: number;
  isDefault: boolean;
  updatedAt: string | null;
  updatedByAdminId: string | null;
  sections: BrandSection[];
  neverClaim: string[];
  builtInNeverClaim: string[];
}

/**
 * The canonical Sami brand profile (owner order D-016): the ONE place every approved fact about OET with
 * Dr Ahmed Hesham lives. Sami promotes the platform confidently but states only what is written here, and an empty
 * section means "no approved information": Sami says nothing specific about it. Saved edits are live on Sami's
 * next answer, with no prompt change, reindex or deploy.
 */
export default function SamiBrandProfilePanel() {
  const [data, setData] = useState<BrandProfileResponse | null>(null);
  const [sections, setSections] = useState<Record<string, { en: string; ar: string }>>({});
  const [neverClaim, setNeverClaim] = useState<string[]>([]);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [version, setVersion] = useState(0);

  const apply = useCallback((next: BrandProfileResponse) => {
    setData(next);
    setSections(Object.fromEntries(next.sections.map((s) => [s.key, { en: s.en, ar: s.ar }])));
    setNeverClaim(next.neverClaim);
    setVersion((v) => v + 1);
  }, []);

  const load = useCallback(async () => {
    try {
      setLoading(true);
      setError(null);
      apply(await apiClient.get<BrandProfileResponse>('/v1/admin/companion/brand-profile'));
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not read the brand profile.');
    } finally {
      setLoading(false);
    }
  }, [apply]);

  useEffect(() => {
    void load();
  }, [load]);

  const save = async () => {
    if (!data) return;
    try {
      setSaving(true);
      setError(null);
      setNotice(null);
      const next = await apiClient.put<BrandProfileResponse>('/v1/admin/companion/brand-profile', {
        expectedRevision: data.revision,
        document: { sections, neverClaim },
      });
      apply(next);
      setNotice('Saved. Sami uses this on its next answer.');
    } catch (err) {
      setError(err instanceof Error ? err.message : 'The brand profile could not be saved.');
    } finally {
      setSaving(false);
    }
  };

  if (loading && !data) return <p className="text-sm text-admin-fg-muted">Loading the brand profile…</p>;

  if (!data) {
    return (
      <div className="space-y-2">
        <p className="text-sm text-admin-fg-muted">{error ?? 'The brand profile is not available.'}</p>
        <Button size="sm" variant="outline" onClick={() => void load()}>Retry</Button>
      </div>
    );
  }

  return (
    <div className="space-y-5" data-testid="sami-brand-profile">
      <div className="space-y-1 text-xs text-admin-fg-muted">
        <p>
          Sami promotes OET with Dr Ahmed Hesham confidently, but every fact comes from this profile. Leave a section
          empty to give Sami no approved information on it: it will then say nothing specific.
        </p>
        <p>
          Enter only facts you can verify (awards, rankings, years of experience, student numbers, pass rates,
          qualifications, titles, countries, testimonials). Package names, prices and inclusions are never written
          here: Sami reads those live from the package catalogue.
        </p>
        <p>
          {data.isDefault
            ? 'Showing the built-in starting text (repo-verified facts only). Saving creates your first version.'
            : `Revision ${data.revision}${data.updatedAt ? `, saved ${new Date(data.updatedAt).toLocaleString()}` : ''}.`}
        </p>
      </div>

      {data.sections.map((s) => (
        <fieldset key={s.key} className="space-y-2 rounded-lg border border-border/60 p-3">
          <legend className="px-1 text-sm font-semibold text-admin-fg-strong">{s.label}</legend>
          <p className="text-xs text-admin-fg-muted">{s.hint}</p>
          <div className="grid gap-3 md:grid-cols-2">
            <Textarea
              label="English"
              rows={4}
              maxLength={4000}
              value={sections[s.key]?.en ?? ''}
              onChange={(e) => setSections((prev) => ({ ...prev, [s.key]: { en: e.target.value, ar: prev[s.key]?.ar ?? '' } }))}
            />
            <Textarea
              label="Arabic"
              rows={4}
              maxLength={4000}
              dir="rtl"
              value={sections[s.key]?.ar ?? ''}
              onChange={(e) => setSections((prev) => ({ ...prev, [s.key]: { en: prev[s.key]?.en ?? '', ar: e.target.value } }))}
            />
          </div>
        </fieldset>
      ))}

      <fieldset className="space-y-2 rounded-lg border border-border/60 p-3">
        <legend className="px-1 text-sm font-semibold text-admin-fg-strong">Extra &quot;never claim&quot; rules</legend>
        <p className="text-xs text-admin-fg-muted">
          One per line. These are added to the rules that are always in force:
        </p>
        <ul className="list-disc space-y-0.5 ps-5 text-xs text-admin-fg-muted">
          {data.builtInNeverClaim.map((rule) => (<li key={rule}>{rule}</li>))}
        </ul>
        <LinesTextarea
          key={version}
          label="Additional rules"
          rows={3}
          lines={neverClaim}
          onLinesChange={setNeverClaim}
        />
      </fieldset>

      {error ? <p role="alert" className="text-sm text-danger-strong">{error}</p> : null}
      {notice ? <p role="status" className="text-sm text-admin-fg-muted">{notice}</p> : null}

      <div className="flex flex-wrap gap-2">
        <Button variant="primary" onClick={() => void save()} disabled={saving}>
          {saving ? 'Saving…' : 'Save brand profile'}
        </Button>
        <Button variant="outline" onClick={() => void load()} disabled={saving}>Reload</Button>
      </div>
    </div>
  );
}
