'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import { RotateCcw, Save } from 'lucide-react';
import { SettingsSection } from '@/components/admin/layout/admin-settings-layout';
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from '@/components/admin/ui/alert-dialog';
import { Badge } from '@/components/admin/ui/badge';
import { Button, buttonVariants } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Input } from '@/components/admin/ui/input';
import { Label } from '@/components/admin/ui/label';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { Switch } from '@/components/admin/ui/switch';
import { InlineAlert } from '@/components/ui/alert';
import { getWritingPaperAdminSettings, updateWritingPaperAdminSettings } from '@/lib/writing/paper-api';
import type { WritingPaperSettings, WritingPaperSettingsUpdate } from '@/lib/writing/paper-types';
import { errorText, fmtDateTime } from './format';

type NumKey =
  | 'uploadSeconds'
  | 'lateGraceMinutes'
  | 'maxPages'
  | 'maxTotalBytes'
  | 'ocrTimeoutSeconds'
  | 'ocrMaxRetries'
  | 'driftThresholdPercent'
  | 'retentionDays'
  | 'handoffTokenMinutes';

interface FieldDef {
  key: NumKey;
  label: string;
  hint: string;
  /** Stored value = shown value x scale (shown in friendlier units than the API). */
  scale: number;
  min: number;
  max: number;
  integer: boolean;
}

const FIELDS: FieldDef[] = [
  { key: 'uploadSeconds', label: 'Upload window (minutes)', hint: '5-60. Upload-only time after writing ends; it never extends the Writing test.', scale: 60, min: 5, max: 60, integer: false },
  { key: 'lateGraceMinutes', label: 'Late-upload grace (hours)', hint: '0-168. After the window the attempt stays uploadable and is marked late; lateness never changes the grade.', scale: 60, min: 0, max: 168, integer: false },
  { key: 'maxPages', label: 'Max pages', hint: '1-10 pages per attempt.', scale: 1, min: 1, max: 10, integer: true },
  { key: 'maxTotalBytes', label: 'Max total size (MB)', hint: '1-100 MB across all pages of one attempt.', scale: 1024 * 1024, min: 1, max: 100, integer: false },
  { key: 'ocrTimeoutSeconds', label: 'OCR timeout (seconds)', hint: '10-300 seconds per read.', scale: 1, min: 10, max: 300, integer: true },
  { key: 'ocrMaxRetries', label: 'OCR retries', hint: '0-5 automatic retries per read.', scale: 1, min: 0, max: 5, integer: true },
  { key: 'driftThresholdPercent', label: 'Drift threshold (%)', hint: '1-50. Ordinary-text difference between the two reads above which the attempt is held. High-risk tokens always hold on any disagreement.', scale: 1, min: 1, max: 50, integer: true },
  { key: 'retentionDays', label: 'Original retention (days)', hint: '7-3650. After this the original pages are deleted; the audit row is kept.', scale: 1, min: 7, max: 3650, integer: true },
  { key: 'handoffTokenMinutes', label: 'Phone handoff token (minutes)', hint: '5-60. How long the QR code for the phone upload stays valid.', scale: 1, min: 5, max: 60, integer: true },
];

type Draft = Record<NumKey, string> & { fallbackEnabled: boolean; secondReadEnabled: boolean };

function toDraft(s: WritingPaperSettings): Draft {
  const numeric = {} as Record<NumKey, string>;
  for (const f of FIELDS) numeric[f.key] = String(Number((s[f.key] / f.scale).toFixed(2)));
  return { ...numeric, fallbackEnabled: s.fallbackEnabled, secondReadEnabled: s.secondReadEnabled };
}

function validate(draft: Draft): Partial<Record<NumKey, string>> {
  const errors: Partial<Record<NumKey, string>> = {};
  for (const f of FIELDS) {
    const raw = draft[f.key].trim();
    const n = Number(raw);
    if (raw === '' || !Number.isFinite(n)) errors[f.key] = 'Enter a number.';
    else if (f.integer && !Number.isInteger(n)) errors[f.key] = 'Enter a whole number.';
    else if (n < f.min || n > f.max) errors[f.key] = `Must be between ${f.min} and ${f.max}.`;
  }
  return errors;
}

/** Only the fields that differ from the loaded values. */
function buildUpdate(draft: Draft, initial: Draft): WritingPaperSettingsUpdate {
  const update: WritingPaperSettingsUpdate = {};
  for (const f of FIELDS) {
    if (draft[f.key] !== initial[f.key]) update[f.key] = Math.round(Number(draft[f.key]) * f.scale);
  }
  if (draft.fallbackEnabled !== initial.fallbackEnabled) update.fallbackEnabled = draft.fallbackEnabled;
  if (draft.secondReadEnabled !== initial.secondReadEnabled) update.secondReadEnabled = draft.secondReadEnabled;
  return update;
}

function ToggleRow({
  id,
  label,
  description,
  checked,
  onChange,
  disabled,
}: {
  id: string;
  label: string;
  description: string;
  checked: boolean;
  onChange: (next: boolean) => void;
  disabled?: boolean;
}) {
  return (
    <div className="flex items-start justify-between gap-4 py-3">
      <div className="min-w-0">
        <Label htmlFor={id}>{label}</Label>
        <p className="mt-1 text-xs text-admin-fg-muted">{description}</p>
      </div>
      <Switch id={id} checked={checked} onCheckedChange={onChange} disabled={disabled} />
    </div>
  );
}

export function PaperSettingsPanel() {
  const [settings, setSettings] = useState<WritingPaperSettings | null>(null);
  const [draft, setDraft] = useState<Draft | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [saveError, setSaveError] = useState<string | null>(null);
  const [message, setMessage] = useState('');
  const [busy, setBusy] = useState(false);
  const [confirmOff, setConfirmOff] = useState(false);

  const load = useCallback(async () => {
    setLoadError(null);
    try {
      const s = await getWritingPaperAdminSettings();
      setSettings(s);
      setDraft(toDraft(s));
    } catch (err) {
      setLoadError(errorText(err));
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const initial = useMemo(() => (settings ? toDraft(settings) : null), [settings]);
  const errors = useMemo(() => (draft ? validate(draft) : {}), [draft]);
  const update = useMemo(() => (draft && initial ? buildUpdate(draft, initial) : {}), [draft, initial]);
  const dirty = Object.keys(update).length > 0;
  const invalid = Object.keys(errors).length > 0;

  const applyGlobal = async (next: boolean) => {
    setBusy(true);
    setSaveError(null);
    setMessage('');
    try {
      const saved = await updateWritingPaperAdminSettings({ globalEnabled: next });
      setSettings(saved);
      setMessage(next ? 'Paper-Based Writing is now ON, except where an access rule disables it.' : 'Paper-Based Writing is now OFF, except where an access rule enables it.');
    } catch (err) {
      setSaveError(errorText(err));
    } finally {
      setBusy(false);
    }
  };

  const save = async () => {
    if (!dirty || invalid) return;
    setBusy(true);
    setSaveError(null);
    setMessage('');
    try {
      const saved = await updateWritingPaperAdminSettings(update);
      setSettings(saved);
      setDraft(toDraft(saved));
      setMessage('Paper-Based settings saved.');
    } catch (err) {
      setSaveError(errorText(err));
    } finally {
      setBusy(false);
    }
  };

  const secondReadNotConfigured = Boolean(draft?.secondReadEnabled && settings && !settings.secondReadConfigured);

  return (
    <SettingsSection
      id="controls"
      title="Controls"
      description="The global switch applies immediately. The other settings apply to attempts started after you save; an attempt keeps the window values it started with."
      actions={
        <div className="flex items-center gap-2">
          <Button
            variant="outline"
            size="sm"
            startIcon={<RotateCcw className="h-4 w-4" />}
            onClick={() => settings && setDraft(toDraft(settings))}
            disabled={!dirty || busy}
          >
            Reset
          </Button>
          <Button
            variant="primary"
            size="sm"
            startIcon={<Save className="h-4 w-4" />}
            onClick={() => void save()}
            disabled={!dirty || invalid}
            loading={busy}
          >
            Save changes
          </Button>
        </div>
      }
    >
      {loadError ? (
        <Card surface="tinted-danger">
          <CardContent className="p-4 text-sm text-danger-strong" role="alert">{loadError}</CardContent>
        </Card>
      ) : !settings || !draft ? (
        <Skeleton className="h-64 w-full" />
      ) : (
        <div className="space-y-5">
          <div aria-live="polite" role="status" className="text-sm text-success-strong empty:hidden">{message}</div>
          {saveError ? (
            <p role="alert" className="text-sm text-danger-strong">{saveError}</p>
          ) : null}

          <div className="divide-y divide-admin-border">
            <div className="flex items-start justify-between gap-4 py-3">
              <div className="min-w-0">
                <div className="flex items-center gap-2">
                  <Label htmlFor="paper-global-enabled">Paper-Based Writing enabled (global switch)</Label>
                  {settings.globalEnabled ? <Badge variant="success">On</Badge> : <Badge variant="danger">Off</Badge>}
                </div>
                <p className="mt-1 text-xs text-admin-fg-muted">
                  The default for every candidate with no access rule. Turning it off hides the Paper-Based format from new starts; attempts already in progress are not deleted.
                </p>
              </div>
              <Switch
                id="paper-global-enabled"
                checked={settings.globalEnabled}
                disabled={busy}
                onCheckedChange={(next) => (next ? void applyGlobal(true) : setConfirmOff(true))}
              />
            </div>
            <ToggleRow
              id="paper-fallback"
              label="Fallback read"
              description="If read 1 fails, the second read stands in for it. The attempt is then always held for admin verification."
              checked={draft.fallbackEnabled}
              onChange={(v) => setDraft((d) => (d ? { ...d, fallbackEnabled: v } : d))}
              disabled={busy}
            />
            <ToggleRow
              id="paper-second-read"
              label="Second read (independent verification)"
              description="A separate vision read compared with read 1 by the confidence gate. Without it, the attempt is judged on read 1 only and held whenever a high-risk token is present."
              checked={draft.secondReadEnabled}
              onChange={(v) => setDraft((d) => (d ? { ...d, secondReadEnabled: v } : d))}
              disabled={busy}
            />
          </div>

          {secondReadNotConfigured ? (
            <InlineAlert variant="warning" title="Second read is on but not configured" live="polite">
              The second-read provider has no usable key. Until it is configured, attempts will be held for admin verification.
            </InlineAlert>
          ) : null}

          <dl className="grid gap-3 sm:grid-cols-3">
            <div>
              <dt className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Handwriting OCR provider</dt>
              <dd className="mt-1 text-sm text-admin-fg-strong">{settings.ocrProvider || 'Not set'}</dd>
            </div>
            <div>
              <dt className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Second read provider</dt>
              <dd className="mt-1 text-sm text-admin-fg-strong">{settings.secondReadProvider || 'Not set'}</dd>
            </div>
            <div>
              <dt className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Second read configured</dt>
              <dd className="mt-1">
                {settings.secondReadConfigured ? <Badge variant="success">Configured</Badge> : <Badge variant="warning">Not configured</Badge>}
              </dd>
            </div>
          </dl>

          <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            {FIELDS.map((f) => (
              <Input
                key={f.key}
                type="number"
                inputMode="decimal"
                label={f.label}
                hint={f.hint}
                error={errors[f.key]}
                min={f.min}
                max={f.max}
                step={f.integer ? 1 : 'any'}
                value={draft[f.key]}
                disabled={busy}
                onChange={(e) => {
                  const value = e.target.value;
                  setDraft((d) => (d ? { ...d, [f.key]: value } : d));
                }}
              />
            ))}
          </div>

          <p className="text-xs text-admin-fg-muted">
            Last saved {fmtDateTime(settings.updatedAt)}
            {settings.updatedBy ? ` by ${settings.updatedBy}` : ''}.
          </p>
        </div>
      )}

      <AlertDialog open={confirmOff} onOpenChange={setConfirmOff}>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Turn Paper-Based Writing off?</AlertDialogTitle>
            <AlertDialogDescription>
              New Paper-Based attempts stop for every candidate that has no enabling access rule. Attempts already in progress keep their clock and can still be uploaded. This takes effect immediately.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel>Keep it on</AlertDialogCancel>
            <AlertDialogAction className={buttonVariants({ variant: 'destructive' })} onClick={() => void applyGlobal(false)}>
              Turn off
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </SettingsSection>
  );
}
