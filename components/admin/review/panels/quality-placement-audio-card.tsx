'use client';

import { useCallback, useEffect, useState } from 'react';
import { Download, RefreshCw } from 'lucide-react';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/form-controls';
import { InlineAlert } from '@/components/ui/alert';
import { fetchAuthorizedObjectUrl } from '@/lib/api/binary';
import { readErrorMessage } from '@/lib/read-error-message';
import {
  bulkPlacementAudioStep,
  fetchPlacementAudio,
  fetchPlacementAudioManifest,
  fetchPlacementVoices,
  generatePlacementAudioVariant,
  resolvePlacementAudioVariantUrl,
  setPlacementAudioVariantStatus,
  type PlacementAudioAsset,
  type PlacementAudioOverview,
  type PlacementAudioVariant,
  type PlacementVoice,
} from '@/lib/api/admin-placement';

/**
 * Admin > Placement > Listening audio and accents (closure specification, sections 5 and 12). The shipped
 * recordings are machine-voiced in one voice. Here an admin makes another recording of the SAME script in a
 * different, legitimate accent, listens to it and approves it. Only approved clips are ever played to a
 * candidate; a recording with no approved clip keeps its shipped audio. Grading is unchanged: it scores
 * intelligibility and communication, never an accent.
 */

const ACCENT_SUGGESTIONS = [
  'British',
  'American',
  'Australian',
  'Indian',
  'Irish',
  'South African',
  'Canadian',
  'New Zealand',
  'Nigerian',
  'Singaporean',
] as const;

const STATUS_VARIANT: Record<string, 'success' | 'warning' | 'danger'> = {
  approved: 'success',
  pending: 'warning',
  rejected: 'danger',
};

const KIND_LABEL: Record<string, string> = {
  listening: 'Listening',
  speaking_prompt: 'Speaking prompt',
};

function titleCase(text: string): string {
  return text
    .split(/\s+/)
    .filter(Boolean)
    .map((word) => word.charAt(0).toUpperCase() + word.slice(1).toLowerCase())
    .join(' ');
}

function voiceLabel(voice: PlacementVoice): string {
  const details = [voice.accent, voice.gender].filter(Boolean).join(', ');
  return details ? `${voice.name} (${details})` : voice.name;
}

/** The clip, fetched with the admin's bearer token. */
function VariantPlayer({ variantId }: { variantId: string }) {
  const [url, setUrl] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    let cancelled = false;
    let created: string | null = null;
    fetchAuthorizedObjectUrl(resolvePlacementAudioVariantUrl(variantId))
      .then((objectUrl) => {
        if (cancelled) {
          URL.revokeObjectURL(objectUrl);
          return;
        }
        created = objectUrl;
        setUrl(objectUrl);
      })
      .catch(() => {
        if (!cancelled) setFailed(true);
      });
    return () => {
      cancelled = true;
      if (created) URL.revokeObjectURL(created);
    };
  }, [variantId]);

  if (failed) return <p className="text-xs text-danger-strong">The clip could not be loaded.</p>;
  if (!url) return <p className="text-xs text-muted">Loading the clip…</p>;
  // eslint-disable-next-line jsx-a11y/media-has-caption -- reviewer playback of a synthetic clip
  return <audio controls preload="metadata" src={url} className="w-full" />;
}

const seconds = (ms: number) => (ms / 1000).toFixed(1);

/**
 * The automatic checks measured on a clip when it was made (pace against the script, pauses, start and end silence, level,
 * clipping, volume between lines), and how the clip was made. They are warnings the reviewer must read; they never approve
 * or reject a clip. A person still listens to the whole clip.
 */
function QualityPanel({ variant }: { variant: PlacementAudioVariant }) {
  const quality = variant.quality;
  const madeWith = variant.modelId
    ? `Made with ${variant.modelId}${variant.sampleRateHz ? ` at ${(variant.sampleRateHz / 1000).toFixed(variant.sampleRateHz % 1000 === 0 ? 0 : 1)} kHz` : ''}`
    : null;
  if (!quality) {
    return (
      <div className="space-y-1 rounded-md border border-border p-2 text-xs text-muted">
        <p>Automatic checks were not run on this clip (it was made before they existed). Listen to all of it with care.</p>
        {madeWith ? <p>{madeWith}.</p> : null}
      </div>
    );
  }
  const warned = quality.flags.length > 0;
  return (
    <div className={`space-y-1 rounded-md border p-2 text-xs ${warned ? 'border-warning/40 bg-warning/5' : 'border-border'}`}>
      {warned ? (
        <>
          <p className="font-semibold text-navy">Automatic warnings: read these before you approve</p>
          <ul className="list-disc space-y-0.5 ps-4">
            {quality.flags.map((flag) => (
              <li key={flag.code} className={flag.severity === 'fail' ? 'text-danger-strong' : 'text-warning-strong'}>
                {flag.message}
              </li>
            ))}
          </ul>
        </>
      ) : (
        <p className="text-success-strong">Automatic checks found nothing unusual. You still need to listen to the whole clip.</p>
      )}
      <p className="text-muted">
        {quality.wordsPerMinute !== null && quality.words > 0 ? `About ${Math.round(quality.wordsPerMinute)} words a minute` : 'Pace not measured'}
        {` · longest pause ${seconds(quality.longestPauseMs)} s`}
        {` · ${seconds(quality.leadingSilenceMs)} s of silence before, ${seconds(quality.trailingSilenceMs)} s after`}
        {quality.speechLevelDbfs !== null ? ` · speech level ${quality.speechLevelDbfs.toFixed(1)} dBFS` : ''}
        {quality.peakDbfs !== null ? ` · peak ${quality.peakDbfs.toFixed(1)} dBFS` : ''}
        {quality.levelSpreadDb !== null ? ` · ${quality.levelSpreadDb.toFixed(1)} dB between the loudest and quietest line` : ''}
      </p>
      {madeWith ? <p className="text-muted">{madeWith}.</p> : null}
    </div>
  );
}

function VariantRow({ variant, onChanged }: { variant: PlacementAudioVariant; onChanged: () => void }) {
  const [listened, setListened] = useState(false);
  const [readWarnings, setReadWarnings] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // The reviewer must also confirm they read the automatic warnings (when there are any) before approving.
  const hasWarnings = (variant.quality?.flags.length ?? 0) > 0;
  // Only a clip a person listened to and approved serves candidates. An older approval recorded without
  // listening (the retired bulk-approve run) stays visible here and must be reviewed again.
  const trusted = variant.status === 'approved' && variant.listened;
  const approvedWithoutListening = variant.status === 'approved' && !variant.listened;

  const change = async (status: 'pending' | 'approved' | 'rejected') => {
    setBusy(true);
    setError(null);
    try {
      await setPlacementAudioVariantStatus(variant.variantId, status, listened);
      onChanged();
    } catch (err) {
      setError(readErrorMessage(err, 'Could not change this clip.'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <li className="space-y-2 rounded-lg border border-border p-3">
      <div className="flex flex-wrap items-center gap-2">
        <p className="text-sm font-medium text-navy">{variant.accent}</p>
        <Badge variant={approvedWithoutListening ? 'warning' : STATUS_VARIANT[variant.status] ?? 'warning'}>
          {approvedWithoutListening ? 'Approved without listening - not served' : titleCase(variant.status)}
        </Badge>
        <span className="text-xs text-muted">
          {variant.durationSec.toFixed(1)} s{variant.label ? ` · ${variant.label}` : ''}
          {variant.reviewedBy ? ` · reviewed by ${variant.reviewedBy}` : ''}
        </span>
      </div>
      <VariantPlayer variantId={variant.variantId} />
      <QualityPanel variant={variant} />
      {!trusted ? (
        <label className="flex items-start gap-2 text-xs text-navy">
          <input
            type="checkbox"
            className="mt-0.5 h-4 w-4 accent-primary"
            checked={listened}
            onChange={(event) => setListened(event.target.checked)}
          />
          <span>I listened to the whole clip: the words match the script and the accent is clear and easy to follow.</span>
        </label>
      ) : null}
      {!trusted && hasWarnings ? (
        <label className="flex items-start gap-2 text-xs text-navy">
          <input
            type="checkbox"
            className="mt-0.5 h-4 w-4 accent-primary"
            checked={readWarnings}
            onChange={(event) => setReadWarnings(event.target.checked)}
          />
          <span>I read the automatic warnings above and, having listened, the clip is still acceptable.</span>
        </label>
      ) : null}
      <div className="flex flex-wrap gap-2">
        {!trusted ? (
          <Button size="xs" disabled={busy || !listened || (hasWarnings && !readWarnings)} onClick={() => void change('approved')}>
            Approve for candidates
          </Button>
        ) : (
          <Button size="xs" variant="outline" disabled={busy} onClick={() => void change('pending')}>
            Withdraw approval
          </Button>
        )}
        {variant.status !== 'rejected' ? (
          <Button size="xs" variant="outline" disabled={busy} onClick={() => void change('rejected')}>
            Reject
          </Button>
        ) : null}
      </div>
      {error ? (
        <p role="alert" className="text-xs text-danger-strong">
          {error}
        </p>
      ) : null}
    </li>
  );
}

function GenerateForm({
  asset,
  voices,
  voicesError,
  onNeedVoices,
  onCreated,
}: {
  asset: PlacementAudioAsset;
  voices: PlacementVoice[] | null;
  voicesError: string | null;
  onNeedVoices: () => void;
  onCreated: () => void;
}) {
  const [accent, setAccent] = useState('');
  const [label, setLabel] = useState('');
  // One voice per speaker (a conversation has two or three), in speaker order A, B, C.
  const speakerCount = Math.min(4, Math.max(1, asset.speakers));
  const [voiceIds, setVoiceIds] = useState<string[]>(() => Array.from({ length: speakerCount }, () => ''));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [made, setMade] = useState(false);

  useEffect(() => {
    onNeedVoices();
  }, [onNeedVoices]);

  const ready = accent.trim().length >= 2 && voiceIds.every((voiceId) => voiceId !== '');

  const pickVoice = (index: number, voiceId: string) => {
    setVoiceIds((current) => current.map((existing, position) => (position === index ? voiceId : existing)));
    const picked = voices?.find((voice) => voice.voiceId === voiceId);
    if (picked?.accent && accent.trim() === '') setAccent(titleCase(picked.accent));
  };

  const generate = async () => {
    setBusy(true);
    setError(null);
    setMade(false);
    try {
      await generatePlacementAudioVariant(asset.assetId, {
        accent: accent.trim(),
        voiceIds,
        label: label.trim() || undefined,
      });
      setMade(true);
      onCreated();
    } catch (err) {
      setError(readErrorMessage(err, 'Could not make the clip.'));
    } finally {
      setBusy(false);
    }
  };

  const voiceOptions = (
    <>
      <option value="">Choose a voice…</option>
      {(voices ?? []).map((voice) => (
        <option key={voice.voiceId} value={voice.voiceId}>
          {voiceLabel(voice)}
        </option>
      ))}
    </>
  );
  const accentListId = `accents-${asset.assetId}`;

  return (
    <div className="space-y-2 rounded-lg border border-dashed border-border p-3">
      <p className="text-xs font-medium text-navy">Make a new clip of this script</p>
      {voicesError ? <p className="text-xs text-danger-strong">{voicesError}</p> : null}
      <div className="grid gap-2 sm:grid-cols-2">
        <div className="space-y-1">
          <label className="text-xs text-muted" htmlFor={`accent-${asset.assetId}`}>
            Accent
          </label>
          <Input
            id={`accent-${asset.assetId}`}
            list={accentListId}
            value={accent}
            maxLength={40}
            onChange={(event) => setAccent(event.target.value)}
            placeholder="For example British"
          />
        </div>
        <div className="space-y-1">
          <label className="text-xs text-muted" htmlFor={`label-${asset.assetId}`}>
            Note (optional)
          </label>
          <Input
            id={`label-${asset.assetId}`}
            value={label}
            maxLength={80}
            onChange={(event) => setLabel(event.target.value)}
            placeholder="For example slower pace"
          />
        </div>
        {voiceIds.map((voiceId, index) => (
          <div key={`voice-${index}`} className="space-y-1">
            <label className="text-xs text-muted" htmlFor={`voice-${index}-${asset.assetId}`}>
              {speakerCount > 1 ? `Voice for speaker ${String.fromCharCode(65 + index)}` : 'Voice'}
            </label>
            <select
              id={`voice-${index}-${asset.assetId}`}
              className="min-h-9 w-full rounded-lg border border-border bg-surface px-2 text-sm text-navy"
              value={voiceId}
              onChange={(event) => pickVoice(index, event.target.value)}
            >
              {voiceOptions}
            </select>
          </div>
        ))}
      </div>
      <datalist id={accentListId}>
        {ACCENT_SUGGESTIONS.map((name) => (
          <option key={name} value={name} />
        ))}
      </datalist>
      <div className="flex flex-wrap items-center gap-3">
        <Button size="xs" disabled={busy || !ready} onClick={() => void generate()}>
          {busy ? 'Making the clip… (up to a minute)' : 'Make the clip'}
        </Button>
        {made ? <span className="text-xs text-success-strong">Made. Listen to it below before approving.</span> : null}
      </div>
      {error ? (
        <p role="alert" className="text-xs text-danger-strong">
          {error}
        </p>
      ) : null}
    </div>
  );
}

function AssetRow({
  asset,
  voices,
  voicesError,
  onNeedVoices,
  onChanged,
}: {
  asset: PlacementAudioAsset;
  voices: PlacementVoice[] | null;
  voicesError: string | null;
  onNeedVoices: () => void;
  onChanged: () => void;
}) {
  const [open, setOpen] = useState(false);
  const approved = asset.variants.filter((variant) => variant.status === 'approved' && variant.listened).length;
  const notListened = asset.variants.filter((variant) => variant.status === 'approved' && !variant.listened).length;
  const pending = asset.variants.filter((variant) => variant.status === 'pending').length;

  return (
    <li className="rounded-lg border border-border">
      <button
        type="button"
        aria-expanded={open}
        onClick={() => setOpen((current) => !current)}
        className="flex w-full flex-wrap items-center gap-2 px-3 py-2 text-left"
      >
        <span className="font-mono text-xs text-navy">{asset.assetId}</span>
        <span className="text-xs text-muted">
          {KIND_LABEL[asset.kind] ?? asset.kind} · {asset.band} · {asset.speakers} {asset.speakers === 1 ? 'speaker' : 'speakers'}
        </span>
        {approved > 0 ? (
          <Badge variant="success">{approved} approved</Badge>
        ) : asset.shippedAudio ? (
          <Badge variant="slate">Shipped voice only</Badge>
        ) : null}
        {notListened > 0 ? <Badge variant="warning">{notListened} approved without listening</Badge> : null}
        {pending > 0 ? <Badge variant="warning">{pending} to review</Badge> : null}
        {!asset.playable ? (
          <Badge variant="warning">
            {asset.packId ? 'Waiting for a listened, approved clip: not served' : 'Shipped audio unavailable'}
          </Badge>
        ) : null}
        {asset.packId ? <span className="text-xs text-muted">pack {asset.packId}</span> : null}
      </button>
      {open ? (
        <div className="space-y-3 border-t border-border p-3">
          <p className="whitespace-pre-line break-words text-xs leading-relaxed text-muted">{asset.script}</p>
          {asset.variants.length > 0 ? (
            <ul className="space-y-2">
              {asset.variants.map((variant) => (
                <VariantRow key={variant.variantId} variant={variant} onChanged={onChanged} />
              ))}
            </ul>
          ) : null}
          <GenerateForm
            asset={asset}
            voices={voices}
            voicesError={voicesError}
            onNeedVoices={onNeedVoices}
            onCreated={onChanged}
          />
        </div>
      ) : null}
    </li>
  );
}

type BulkSet = { accent: string; voiceA: string; voiceB: string };

const emptyBulkSet = (): BulkSet => ({ accent: '', voiceA: '', voiceB: '' });

const bulkSetComplete = (set: BulkSet) => set.accent.trim().length >= 2 && set.voiceA !== '' && set.voiceB !== '';

function BulkSetFields({
  title,
  value,
  onChange,
  voices,
  listId,
}: {
  title: string;
  value: BulkSet;
  onChange: (next: BulkSet) => void;
  voices: PlacementVoice[] | null;
  listId: string;
}) {
  const options = (
    <>
      <option value="">Choose a voice…</option>
      {(voices ?? []).map((voice) => (
        <option key={voice.voiceId} value={voice.voiceId}>
          {voiceLabel(voice)}
        </option>
      ))}
    </>
  );
  const pick = (key: 'voiceA' | 'voiceB', voiceId: string) => {
    const picked = voices?.find((voice) => voice.voiceId === voiceId);
    onChange({
      ...value,
      [key]: voiceId,
      accent: value.accent.trim() === '' && picked?.accent ? titleCase(picked.accent) : value.accent,
    });
  };
  return (
    <div className="space-y-2 rounded-lg border border-border p-3">
      <p className="text-xs font-medium text-navy">{title}</p>
      <div className="grid gap-2 sm:grid-cols-3">
        <div className="space-y-1">
          <label className="text-xs text-muted" htmlFor={`${listId}-accent`}>
            Accent
          </label>
          <Input
            id={`${listId}-accent`}
            list={`${listId}-list`}
            value={value.accent}
            maxLength={40}
            onChange={(event) => onChange({ ...value, accent: event.target.value })}
            placeholder="For example British"
          />
          <datalist id={`${listId}-list`}>
            {ACCENT_SUGGESTIONS.map((name) => (
              <option key={name} value={name} />
            ))}
          </datalist>
        </div>
        <div className="space-y-1">
          <label className="text-xs text-muted" htmlFor={`${listId}-a`}>
            Voice for speaker A (and single voices)
          </label>
          <select
            id={`${listId}-a`}
            className="min-h-9 w-full rounded-lg border border-border bg-surface px-2 text-sm text-navy"
            value={value.voiceA}
            onChange={(event) => pick('voiceA', event.target.value)}
          >
            {options}
          </select>
        </div>
        <div className="space-y-1">
          <label className="text-xs text-muted" htmlFor={`${listId}-b`}>
            Voice for speaker B
          </label>
          <select
            id={`${listId}-b`}
            className="min-h-9 w-full rounded-lg border border-border bg-surface px-2 text-sm text-navy"
            value={value.voiceB}
            onChange={(event) => pick('voiceB', event.target.value)}
          >
            {options}
          </select>
        </div>
      </div>
    </div>
  );
}

/**
 * The one-click path: make a clip for every recording that has no playable audio (the pack Listening recordings and
 * Speaking prompts). Several voice sets are used in turn, so one run also gives accent variety. The page repeats a
 * short request until nothing is left, so a run can be stopped and resumed. Every clip it makes waits for a person
 * to listen to it and approve it; the run never approves (owner directive 2026-10-24).
 */
function BulkPanel({
  waiting,
  replacesShipped,
  configured,
  voices,
  voicesError,
  onNeedVoices,
  onDone,
}: {
  waiting: number;
  /** True when the admin switched on "bulk run replaces shipped recordings too". */
  replacesShipped: boolean;
  configured: boolean;
  voices: PlacementVoice[] | null;
  voicesError: string | null;
  onNeedVoices: () => void;
  onDone: () => void;
}) {
  const [first, setFirst] = useState<BulkSet>(emptyBulkSet);
  const [second, setSecond] = useState<BulkSet>(emptyBulkSet);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [progress, setProgress] = useState<{ remaining: number; total: number } | null>(null);
  const [finished, setFinished] = useState(false);

  useEffect(() => {
    onNeedVoices();
  }, [onNeedVoices]);

  const ready = configured && bulkSetComplete(first);

  const run = async () => {
    setBusy(true);
    setError(null);
    setFinished(false);
    const sets = [first, ...(bulkSetComplete(second) ? [second] : [])].map((set) => ({
      accent: set.accent.trim(),
      voiceIds: [set.voiceA, set.voiceB],
    }));
    try {
      for (let step = 0; step < 80; step += 1) {
        const result = await bulkPlacementAudioStep({ sets });
        setProgress({ remaining: result.remaining, total: result.total });
        if (result.remaining <= 0 || result.processed.length === 0) break;
      }
      setFinished(true);
    } catch (err) {
      setError(readErrorMessage(err, 'The run stopped. Run it again to continue where it stopped.'));
    } finally {
      setBusy(false);
      onDone();
    }
  };

  return (
    <div className="space-y-3 rounded-lg border border-primary/30 bg-primary/5 p-3">
      <div className="flex flex-wrap items-center gap-2">
        <p className="text-sm font-medium text-navy">Make every missing clip in one run</p>
        <Badge variant="warning">{waiting} recording{waiting === 1 ? '' : 's'} without a listened, approved clip</Badge>
      </div>
      <p className="text-xs text-muted">
        Recordings that ship no audio (the alternate Listening recordings and Speaking prompts) stay out of candidates&apos; tests
        until they have a clip a person listened to and approved. This makes a clip for each in the voices below (a
        second voice set is used in turn for accent variety). It never approves: listen to each clip and approve it below.
        {replacesShipped
          ? ' The setting "Audio studio: bulk run replaces shipped recordings too" is on, so this also makes a clip for recordings that already ship a recording; the shipped recording keeps serving until you approve the new clip.'
          : ' To replace the shipped recordings as well, switch on "Audio studio: bulk run replaces shipped recordings too" under Admin > Settings > All backend tunables.'}
      </p>
      {!configured ? (
        <InlineAlert variant="warning">Add the ElevenLabs API key under Admin &gt; Voice design first.</InlineAlert>
      ) : null}
      {voicesError ? <p className="text-xs text-danger-strong">{voicesError}</p> : null}
      <BulkSetFields title="Voice set 1 (required)" value={first} onChange={setFirst} voices={voices} listId="bulk-set-1" />
      <BulkSetFields title="Voice set 2 (optional, for a second accent)" value={second} onChange={setSecond} voices={voices} listId="bulk-set-2" />
      <div className="flex flex-wrap items-center gap-3">
        <Button size="sm" disabled={busy || !ready} onClick={() => void run()}>
          {busy ? 'Working… keep this page open' : 'Make every clip'}
        </Button>
        {progress ? (
          <span className="text-xs text-muted">
            {Math.max(0, progress.total - progress.remaining)} of {progress.total} made
          </span>
        ) : null}
        {finished && progress ? (
          progress.remaining > 0 ? (
            <span className="text-xs text-warning-strong">
              {progress.remaining} recording{progress.remaining === 1 ? '' : 's'} still without a clip. Run it again to continue.
            </span>
          ) : (
            <span className="text-xs text-success-strong">
              Finished. Every recording has a clip; each one waits below for you to listen to it and approve it.
            </span>
          )
        ) : null}
      </div>
      {error ? (
        <p role="alert" className="text-xs text-danger-strong">
          {error}
        </p>
      ) : null}
    </div>
  );
}

export function PlacementAudioCard() {
  const [overview, setOverview] = useState<PlacementAudioOverview | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [voices, setVoices] = useState<PlacementVoice[] | null>(null);
  const [voicesError, setVoicesError] = useState<string | null>(null);
  const [voicesRequested, setVoicesRequested] = useState(false);
  const [manifestBusy, setManifestBusy] = useState(false);
  const [manifestNote, setManifestNote] = useState<string | null>(null);

  // The audio manifest (specification of 1 Dec 2026, L-01 evidence): every heard recording with its stable asset id,
  // version in use, review state, generation record and automatic checks, saved as a JSON file.
  const downloadManifest = async () => {
    setManifestBusy(true);
    setManifestNote(null);
    try {
      const manifest = await fetchPlacementAudioManifest();
      const url = URL.createObjectURL(new Blob([manifest.json], { type: 'application/json' }));
      const link = document.createElement('a');
      link.href = url;
      link.download = `placement-audio-manifest-${new Date().toISOString().slice(0, 10)}.json`;
      document.body.appendChild(link);
      link.click();
      link.remove();
      window.setTimeout(() => URL.revokeObjectURL(url), 10_000);
      setManifestNote(
        `Manifest saved: ${manifest.units} recordings (${manifest.unitsServed} served to candidates), ${manifest.clips} generated clips.`,
      );
    } catch (err) {
      setManifestNote(readErrorMessage(err, 'The manifest could not be made.'));
    } finally {
      setManifestBusy(false);
    }
  };

  const load = useCallback(() => {
    fetchPlacementAudio()
      .then((result) => {
        setOverview(result);
        setError(null);
      })
      .catch((err) => setError(readErrorMessage(err, 'The audio list is not available yet.')));
  }, []);

  useEffect(() => {
    load();
  }, [load]);

  // The voice list is fetched once, the first time an asset's form opens.
  const needVoices = useCallback(() => setVoicesRequested(true), []);
  useEffect(() => {
    if (!voicesRequested || voices !== null || voicesError !== null) return;
    fetchPlacementVoices()
      .then((result) => setVoices(result))
      .catch((err) => setVoicesError(readErrorMessage(err, 'The voice list is not available.')));
  }, [voices, voicesError, voicesRequested]);

  const assets = overview?.assets ?? [];
  const waitingForAudio = assets.filter((asset) => !asset.playable).length;
  const withApproved = assets.filter((asset) =>
    asset.variants.some((variant) => variant.status === 'approved' && variant.listened),
  ).length;
  // A clip approved without listening is still waiting for a person, exactly like a pending one.
  const toReview = assets.reduce(
    (sum, asset) =>
      sum +
      asset.variants.filter((variant) => variant.status === 'pending' || (variant.status === 'approved' && !variant.listened)).length,
    0,
  );
  const rejected = assets.reduce((sum, asset) => sum + asset.variants.filter((variant) => variant.status === 'rejected').length, 0);
  const waitingAssets = assets.filter((asset) => !asset.playable);
  const waitingListening = assets.filter((asset) => asset.playable && asset.variants.some((v) => v.status === 'approved' && !v.listened));

  return (
    <Card>
      <CardHeader className="flex flex-row flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-2">
          <CardTitle>Listening audio and accents</CardTitle>
          <InfoTip label="About audio and accents" className="h-7 w-7">
            The shipped recordings are machine-voiced in one voice. Make another clip of the same script in a different,
            legitimate accent, listen to all of it, then approve it. Only approved clips are played to candidates; each
            attempt hears one approved clip of a recording (the same one every time it reloads). A recording with no
            approved clip keeps its shipped audio. The test grades intelligibility, never an accent. Each new clip also
            carries automatic checks (pace, pauses, level, clipping): they are warnings to read, never an approval. The
            manifest button saves the inventory of every recording, its version and review state as a JSON file.
          </InfoTip>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <Button variant="outline" size="sm" disabled={manifestBusy} onClick={() => void downloadManifest()}>
            <Download className="mr-2 h-4 w-4" aria-hidden /> {manifestBusy ? 'Preparing the manifest…' : 'Download manifest (JSON)'}
          </Button>
          <Button variant="outline" size="sm" onClick={load}>
            <RefreshCw className="mr-2 h-4 w-4" aria-hidden /> Refresh
          </Button>
        </div>
      </CardHeader>
      <CardContent className="space-y-3">
        {manifestNote ? (
          <p role="status" className="text-xs text-muted">
            {manifestNote}
          </p>
        ) : null}
        {error ? <InlineAlert variant="warning">{error}</InlineAlert> : null}
        {!overview && !error ? <p className="text-sm text-muted">Loading…</p> : null}
        {overview ? (
          <>
            {!overview.configured ? (
              <InlineAlert variant="warning">
                The voice provider (ElevenLabs) has no API key yet, so new clips cannot be made. Add the key under Admin &gt;
                Voice design. Clips that already exist can still be reviewed.
              </InlineAlert>
            ) : null}
            {waitingForAudio > 0 || overview.bulkTargets > 0 ? (
              <BulkPanel
                waiting={Math.max(waitingForAudio, overview.bulkTargets)}
                replacesShipped={overview.bulkIncludesShipped}
                configured={overview.configured}
                voices={voices}
                voicesError={voicesError}
                onNeedVoices={needVoices}
                onDone={load}
              />
            ) : null}
            <div className="flex flex-wrap items-center gap-2 text-xs text-muted">
              <span>
                {withApproved} of {assets.length} recordings have a listened, approved clip · {toReview} clip
                {toReview === 1 ? '' : 's'} waiting for a person
                {rejected > 0 ? ` · ${rejected} rejected` : ''}
              </span>
              {overview.accents.map((entry) => (
                <Badge key={entry.accent} variant="success">
                  {entry.accent} · {entry.variants}
                </Badge>
              ))}
              {overview.accents.length === 0 ? <Badge variant="warning">No accents approved yet</Badge> : null}
            </div>
            {waitingAssets.length > 0 ? (
              <div className="space-y-1 rounded-lg border border-warning/40 bg-warning/5 p-3">
                <p className="text-xs font-semibold text-navy">
                  {waitingAssets.length} recording{waitingAssets.length === 1 ? '' : 's'} cannot be served yet: no clip a
                  person listened to and approved. These stay out of candidates&apos; tests.
                </p>
                <ul className="flex flex-wrap gap-1.5">
                  {waitingAssets.map((asset) => (
                    <li key={asset.assetId}>
                      <span className="rounded border border-border bg-surface px-1.5 py-0.5 font-mono text-[11px] text-navy">
                        {asset.assetId}
                      </span>
                      {asset.packId ? <span className="ms-1 text-[11px] text-muted">({asset.packId})</span> : null}
                    </li>
                  ))}
                </ul>
              </div>
            ) : null}
            {waitingListening.length > 0 ? (
              <p className="text-xs text-warning-strong">
                {waitingListening.length} recording{waitingListening.length === 1 ? '' : 's'} keeps the shipped voice because
                its only clip was approved without listening. It is served from the shipped recording; listen to the clip and
                approve it properly to offer the accent.
              </p>
            ) : null}
            <p className="text-xs text-muted">
              A recording is served when it has a healthy shipped recording, or a clip a person listened to and approved.
              The shipped recordings are always served; an approved accent clip is an optional alternate accent.
              &quot;Waiting&quot; is the only state that is not served.
            </p>
            <ul className="space-y-2">
              {assets.map((asset) => (
                <AssetRow
                  key={asset.assetId}
                  asset={asset}
                  voices={voices}
                  voicesError={voicesError}
                  onNeedVoices={needVoices}
                  onChanged={load}
                />
              ))}
            </ul>
          </>
        ) : null}
      </CardContent>
    </Card>
  );
}
