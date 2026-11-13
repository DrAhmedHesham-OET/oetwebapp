'use client';

import { useRef, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import {
  SP_LICENCE_CLASSES,
  playBase64Audio,
  voiceApi,
  type SpDoc,
  type SpLibraryVoice,
  type SpPresetBody,
  type SpVoiceMapping,
  type SpVoiceValidation,
} from '@/lib/api/aicc-speaking';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useCanEdit, useIsSuperAdmin } from './shared';

type Message = { tone: 'error' | 'ok'; text: string } | null;

function daysUntil(date: string | null | undefined): number | null {
  if (!date) return null;
  const end = new Date(`${date}T23:59:59Z`).getTime();
  return Number.isNaN(end) ? null : Math.ceil((end - Date.now()) / 86_400_000);
}

function ExpiryBadge({ expiresOn, warnDays }: { expiresOn: string | null | undefined; warnDays: number }) {
  const left = daysUntil(expiresOn);
  if (left === null) return <span className="text-xs text-admin-fg-muted">no expiry</span>;
  if (left < 0) return <Badge variant="danger">expired {expiresOn}</Badge>;
  if (left <= warnDays) return <Badge variant="warning">expires in {left} day(s)</Badge>;
  return <span className="text-xs text-admin-fg-muted">until {expiresOn}</span>;
}

const emptyPreset = { name: '', gender: 'female', ageFrom: '30', ageTo: '40', characteristics: '', speed: '1', notes: '', elevenLabsVoiceId: '' };

/** Voice Studio (spec section 07). A per-card voice is a PRESET on the live runtime's existing OpenAI and Gemini voices (gender, approximate age range,
 *  characteristics). ElevenLabs is used only for voice previews, library management and licence and consent records. Nothing here changes the live runtime:
 *  the live patient voice is chosen by the live runtime from the patient's gender and age on the card. */
export default function VoiceStudioPanel() {
  const canEdit = useCanEdit();
  const isSuper = useIsSuperAdmin();

  const live = useAccData(() => voiceApi.liveVoices());
  const presets = useAccData(() => voiceApi.presets());
  const licences = useAccData(() => voiceApi.licences());
  const consents = useAccData(() => voiceApi.consents());
  const [library, setLibrary] = useState<{ configured: boolean; voices: SpLibraryVoice[]; message: string | null } | null>(null);
  const [search, setSearch] = useState('');
  const [previewText, setPreviewText] = useState('Good morning, doctor. I have had this pain in my chest for about two days now, and it is worse when I climb the stairs.');
  const [message, setMessage] = useState<Message>(null);
  const [busy, setBusy] = useState(false);
  const audio = useRef<HTMLAudioElement | null>(null);

  // Mapping tool
  const [mapForm, setMapForm] = useState({ gender: 'female', ageFrom: '34', ageTo: '40' });
  const [mapping, setMapping] = useState<SpVoiceMapping | null>(null);

  // Preset form
  const [editId, setEditId] = useState<string | null>(null);
  const [preset, setPreset] = useState(emptyPreset);

  // Voice id validation
  const [checkId, setCheckId] = useState('');
  const [validation, setValidation] = useState<SpVoiceValidation | null>(null);

  // Licence and consent forms
  const [licence, setLicence] = useState({ voiceId: '', source: '', licenceClass: 'library_stock', licenceReference: '', consentRecordId: '', expiresOn: '', notes: '' });
  const [consent, setConsent] = useState({ subjectName: '', voiceId: '', consentReference: '', scope: '', obtainedOn: '', expiresOn: '', notes: '' });
  const [reasons, setReasons] = useState<Record<string, string>>({});

  async function act(fn: () => Promise<string | void>) {
    setBusy(true);
    setMessage(null);
    try {
      const text = await fn();
      if (typeof text === 'string') setMessage({ tone: 'ok', text });
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  const loadLibrary = () =>
    act(async () => {
      const lib = await voiceApi.library();
      setLibrary(lib);
      return lib.configured ? `${lib.voices.length} voice(s) in the ElevenLabs account.` : (lib.message ?? 'ElevenLabs is not configured.');
    });

  const preview = (voiceId: string) =>
    act(async () => {
      audio.current?.pause();
      audio.current = playBase64Audio(await voiceApi.preview(voiceId, previewText));
    });

  const mapVoice = () =>
    act(async () => {
      setMapping(await voiceApi.map(mapForm.gender, Number(mapForm.ageFrom), Number(mapForm.ageTo)));
    });

  const validateVoice = () =>
    act(async () => {
      const result = await voiceApi.validate(checkId.trim());
      setValidation(result);
    });

  const savePreset = () =>
    act(async () => {
      const input = {
        name: preset.name.trim(),
        gender: preset.gender,
        ageFrom: Number(preset.ageFrom),
        ageTo: Number(preset.ageTo),
        characteristics: preset.characteristics
          .split(',')
          .map((c) => c.trim())
          .filter(Boolean),
        speed: Number(preset.speed),
        notes: preset.notes.trim() || undefined,
        elevenLabsVoiceId: preset.elevenLabsVoiceId.trim() || undefined,
      };
      if (editId) await voiceApi.updatePreset(editId, input);
      else await voiceApi.createPreset(input);
      presets.reload();
      setEditId(null);
      setPreset(emptyPreset);
      return editId ? 'Preset updated.' : 'Preset created.';
    });

  const editPreset = (d: SpDoc<SpPresetBody>) => {
    setEditId(d.id);
    setPreset({
      name: d.body.name,
      gender: d.body.gender,
      ageFrom: String(d.body.ageFrom),
      ageTo: String(d.body.ageTo),
      characteristics: d.body.characteristics.join(', '),
      speed: String(d.body.speed),
      notes: d.body.notes,
      elevenLabsVoiceId: d.body.elevenLabsVoiceId ?? '',
    });
  };

  const retire = (id: string) =>
    act(async () => {
      await voiceApi.retirePreset(id, reasons[id]?.trim() || 'Retired from Voice Studio');
      presets.reload();
      return 'Preset retired. Scenarios that use it need another preset before they can be published.';
    });

  const addLicence = () =>
    act(async () => {
      await voiceApi.addLicence({
        voiceId: licence.voiceId.trim(),
        source: licence.source.trim(),
        licenceClass: licence.licenceClass,
        licenceReference: licence.licenceReference.trim(),
        consentRecordId: licence.consentRecordId || undefined,
        expiresOn: licence.expiresOn || undefined,
        notes: licence.notes.trim() || undefined,
      });
      licences.reload();
      setLicence({ ...licence, voiceId: '', source: '', licenceReference: '', consentRecordId: '', expiresOn: '', notes: '' });
      return 'The licence record was added as pending. It is not usable until a Super Admin approves it.';
    });

  const setLicenceStatus = (id: string, status: 'approved' | 'revoked') =>
    act(async () => {
      await voiceApi.setLicenceStatus(id, status, reasons[id]?.trim() || `${status} in Voice Studio`);
      licences.reload();
      presets.reload();
      return `The licence record is now ${status}.`;
    });

  const addConsent = () =>
    act(async () => {
      await voiceApi.addConsent({
        subjectName: consent.subjectName.trim(),
        voiceId: consent.voiceId.trim() || undefined,
        consentReference: consent.consentReference.trim(),
        scope: consent.scope.trim(),
        obtainedOn: consent.obtainedOn,
        expiresOn: consent.expiresOn || undefined,
        notes: consent.notes.trim() || undefined,
      });
      consents.reload();
      setConsent({ subjectName: '', voiceId: '', consentReference: '', scope: '', obtainedOn: '', expiresOn: '', notes: '' });
      return 'The consent record was added as pending. It is not usable until a Super Admin approves it.';
    });

  const setConsentStatus = (id: string, status: 'approved' | 'revoked') =>
    act(async () => {
      await voiceApi.setConsentStatus(id, status, reasons[id]?.trim() || `${status} in Voice Studio`);
      consents.reload();
      licences.reload();
      return `The consent record is now ${status}.`;
    });

  const warnDays = licences.data?.warnDays ?? presets.data?.warnDays ?? 30;
  const voices = (library?.voices ?? []).filter((v) => `${v.name} ${v.category ?? ''} ${Object.values(v.labels ?? {}).join(' ')}`.toLowerCase().includes(search.trim().toLowerCase()));

  return (
    <div className="space-y-4">
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

      <Card>
        <CardHeader>
          <CardTitle>The live patient voices</CardTitle>
          <CardDescription>
            The live Virtual Patient chooses its voice by itself, from the patient&apos;s gender and age on the card, among the OpenAI and Gemini voices below (read from the same settings it uses).
            A preset is a reusable description of who the patient sounds like. <strong>Nothing in Voice Studio changes the live runtime.</strong>
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {live.error ? <Notice tone="error">{live.error}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Patient</th>
                  <th className={thClass}>OpenAI voice</th>
                  <th className={thClass}>Gemini voice</th>
                </tr>
              </thead>
              <tbody>
                {(live.data?.voices ?? []).map((v) => (
                  <tr key={v.cell}>
                    <td className={tdClass}>
                      {v.gender}, {v.ageBand === 'older' ? `${live.data?.olderFromAge ?? 45} and over` : `under ${live.data?.olderFromAge ?? 45}`}
                    </td>
                    <td className={tdClass}>{v.openAi}</td>
                    <td className={tdClass}>{v.gemini}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="flex flex-wrap items-end gap-2">
            <label className="text-xs font-medium text-admin-fg-muted">
              Gender
              <select className={`${fieldClass} mt-1 w-auto`} value={mapForm.gender} onChange={(e) => setMapForm({ ...mapForm, gender: e.target.value })}>
                <option value="female">female</option>
                <option value="male">male</option>
              </select>
            </label>
            <label className="text-xs font-medium text-admin-fg-muted">
              Age from
              <input className={`${fieldClass} mt-1 w-20`} type="number" min={0} max={120} value={mapForm.ageFrom} onChange={(e) => setMapForm({ ...mapForm, ageFrom: e.target.value })} />
            </label>
            <label className="text-xs font-medium text-admin-fg-muted">
              Age to
              <input className={`${fieldClass} mt-1 w-20`} type="number" min={0} max={120} value={mapForm.ageTo} onChange={(e) => setMapForm({ ...mapForm, ageTo: e.target.value })} />
            </label>
            <Button size="sm" variant="outline" disabled={busy} onClick={() => void mapVoice()}>
              Which live voices fit?
            </Button>
          </div>
          {mapping ? (
            <p className="text-xs text-admin-fg-muted">
              {mapping.gender}, {mapping.ageFrom} to {mapping.ageTo} reads as the <strong>{mapping.ageBand}</strong> voice: OpenAI {mapping.openAi}, Gemini {mapping.gemini}. {mapping.explanation}
            </p>
          ) : null}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Voice presets</CardTitle>
          <CardDescription>
            A preset names a gender, an approximate age range and delivery characteristics, and may point at an ElevenLabs library voice for previews. A scenario that points at an ElevenLabs voice
            needs an approved, current licence record (and documented consent for a cloned or recorded voice) before it can be published; presets on the live voices need none.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {presets.error ? <Notice tone="error">{presets.error}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Preset</th>
                  <th className={thClass}>Who</th>
                  <th className={thClass}>Live voices</th>
                  <th className={thClass}>ElevenLabs voice</th>
                  <th className={thClass}>Status</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {(presets.data?.items ?? []).map((d) => (
                  <tr key={d.id}>
                    <td className={tdClass}>
                      {d.body.name}
                      <span className="block text-xs text-admin-fg-muted">
                        {d.body.characteristics.join(', ') || 'no characteristics'} / speed {d.body.speed}
                      </span>
                    </td>
                    <td className={tdClass}>
                      {d.body.gender}, {d.body.ageFrom} to {d.body.ageTo} ({d.body.ageBand})
                    </td>
                    <td className={tdClass}>
                      <span className="text-xs text-admin-fg-muted">resolved by the live runtime</span>
                    </td>
                    <td className={tdClass}>{d.body.elevenLabsVoiceId ? `${d.body.elevenLabsVoiceName ?? ''} ${d.body.elevenLabsVoiceId.slice(0, 8)}...` : '-'}</td>
                    <td className={tdClass}>
                      <StatusBadge status={d.status} />
                    </td>
                    <td className={tdClass}>
                      {canEdit && d.status === 'active' ? (
                        <div className="flex flex-wrap items-center gap-1">
                          <Button variant="outline" size="sm" onClick={() => editPreset(d)}>
                            Edit
                          </Button>
                          <input
                            aria-label={`Reason to retire ${d.body.name}`}
                            className={`${fieldClass} w-40`}
                            placeholder="Reason to retire"
                            value={reasons[d.id] ?? ''}
                            onChange={(e) => setReasons({ ...reasons, [d.id]: e.target.value })}
                          />
                          <Button variant="outline" size="sm" disabled={busy} onClick={() => void retire(d.id)}>
                            Retire
                          </Button>
                        </div>
                      ) : null}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!presets.loading && (presets.data?.items.length ?? 0) === 0 ? <p className="py-3 text-admin-fg-muted">No preset yet.</p> : null}
          </div>

          {canEdit ? (
            <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
              <p className="font-medium text-admin-fg-default">{editId ? 'Edit the preset' : 'New preset'}</p>
              <div className="grid gap-2 md:grid-cols-4">
                <label className="text-xs font-medium text-admin-fg-muted">
                  Name
                  <input className={`${fieldClass} mt-1`} value={preset.name} maxLength={80} onChange={(e) => setPreset({ ...preset, name: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Gender
                  <select className={`${fieldClass} mt-1`} value={preset.gender} onChange={(e) => setPreset({ ...preset, gender: e.target.value })}>
                    <option value="female">female</option>
                    <option value="male">male</option>
                  </select>
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Age from
                  <input className={`${fieldClass} mt-1`} type="number" min={0} max={120} value={preset.ageFrom} onChange={(e) => setPreset({ ...preset, ageFrom: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Age to
                  <input className={`${fieldClass} mt-1`} type="number" min={0} max={120} value={preset.ageTo} onChange={(e) => setPreset({ ...preset, ageTo: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted md:col-span-2">
                  Characteristics (comma separated)
                  <input className={`${fieldClass} mt-1`} value={preset.characteristics} placeholder="warm, slightly hoarse, slow" onChange={(e) => setPreset({ ...preset, characteristics: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Speed (0.7 to 1.2)
                  <input className={`${fieldClass} mt-1`} type="number" step="0.05" min={0.7} max={1.2} value={preset.speed} onChange={(e) => setPreset({ ...preset, speed: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  ElevenLabs voice id (optional, for previews)
                  <input className={`${fieldClass} mt-1`} value={preset.elevenLabsVoiceId} onChange={(e) => setPreset({ ...preset, elevenLabsVoiceId: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted md:col-span-4">
                  Notes
                  <input className={`${fieldClass} mt-1`} value={preset.notes} maxLength={500} onChange={(e) => setPreset({ ...preset, notes: e.target.value })} />
                </label>
              </div>
              <div className="flex gap-2">
                <Button size="sm" disabled={busy || preset.name.trim().length === 0} onClick={() => void savePreset()}>
                  {editId ? 'Save changes' : 'Create the preset'}
                </Button>
                {editId ? (
                  <Button size="sm" variant="outline" onClick={() => { setEditId(null); setPreset(emptyPreset); }}>
                    Cancel
                  </Button>
                ) : null}
              </div>
            </div>
          ) : null}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>ElevenLabs voice library</CardTitle>
          <CardDescription>
            Browse the voices your ElevenLabs account may use, hear a line in any of them and check an imported voice id. ElevenLabs is used here for previews and records only; each preview is
            billed by the provider by character, needs the paid-generation switch and stays inside the daily dollar limit, and is recorded in the usage ledger.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          <div className="flex flex-wrap items-end gap-2">
            <Button size="sm" variant="outline" disabled={busy} onClick={() => void loadLibrary()}>
              {library ? 'Reload the library' : 'Load the library'}
            </Button>
            <input aria-label="Filter voices" className={`${fieldClass} w-56`} placeholder="Filter by name, accent or label" value={search} onChange={(e) => setSearch(e.target.value)} />
          </div>
          <label className="block text-xs font-medium text-admin-fg-muted">
            Line to preview (spoken in the voice you choose)
            <textarea className={`${fieldClass} mt-1`} rows={2} maxLength={1000} value={previewText} onChange={(e) => setPreviewText(e.target.value)} />
          </label>
          {library && !library.configured ? <Notice tone="info">{library.message}</Notice> : null}
          {library?.configured ? (
            <div className="max-h-96 overflow-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Voice</th>
                    <th className={thClass}>Labels</th>
                    <th className={thClass} />
                  </tr>
                </thead>
                <tbody>
                  {voices.map((v) => (
                    <tr key={v.voiceId}>
                      <td className={tdClass}>
                        {v.name}
                        <span className="block text-xs text-admin-fg-muted">
                          {v.category ?? 'voice'} / <code>{v.voiceId}</code>
                        </span>
                      </td>
                      <td className={tdClass}>
                        <span className="text-xs text-admin-fg-muted">{Object.entries(v.labels ?? {}).map(([k, val]) => `${k}: ${val}`).join(', ') || '-'}</span>
                      </td>
                      <td className={tdClass}>
                        <div className="flex flex-wrap gap-1">
                          <Button size="sm" variant="outline" disabled={busy || !canEdit} onClick={() => void preview(v.voiceId)}>
                            Hear it
                          </Button>
                          <Button size="sm" variant="outline" disabled={!canEdit} onClick={() => setPreset({ ...preset, elevenLabsVoiceId: v.voiceId })}>
                            Use in the preset form
                          </Button>
                          {isSuper ? (
                            <Button size="sm" variant="outline" onClick={() => setLicence({ ...licence, voiceId: v.voiceId })}>
                              Record a licence
                            </Button>
                          ) : null}
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : null}

          <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
            <p className="font-medium text-admin-fg-default">Check an imported voice id</p>
            <div className="flex flex-wrap items-end gap-2">
              <input aria-label="Voice id" className={`${fieldClass} w-72`} placeholder="An ElevenLabs voice id" value={checkId} onChange={(e) => setCheckId(e.target.value)} />
              <Button size="sm" variant="outline" disabled={busy || checkId.trim().length === 0} onClick={() => void validateVoice()}>
                Check the id
              </Button>
              {validation?.valid ? (
                <Button size="sm" variant="outline" disabled={busy || !canEdit} onClick={() => void preview(validation.voiceId)}>
                  Hear it
                </Button>
              ) : null}
            </div>
            {validation ? (
              validation.valid ? (
                <p className="text-xs text-green-800 dark:text-green-300">
                  Valid: {validation.name} ({validation.category ?? 'voice'}). It can be used in a preset; it still needs an approved licence record before a scenario that uses it is published.
                </p>
              ) : (
                <p role="alert" className="text-xs text-red-700 dark:text-red-300">
                  Rejected: {validation.reason}
                </p>
              )
            ) : null}
          </div>
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Voice licence records</CardTitle>
          <CardDescription>
            Provenance and licence of every ElevenLabs voice used on a published scenario. Only a Super Admin adds, approves or revokes a record. A record that is pending, revoked or past its expiry
            date is never accepted for publication.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {licences.error ? <Notice tone="error">{licences.error}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Voice</th>
                  <th className={thClass}>Class and source</th>
                  <th className={thClass}>Reference</th>
                  <th className={thClass}>Expiry</th>
                  <th className={thClass}>Status</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {(licences.data?.items ?? []).map((d) => (
                  <tr key={d.id}>
                    <td className={tdClass}>
                      {d.body.voiceName ?? '-'}
                      <span className="block text-xs text-admin-fg-muted">
                        <code>{d.body.voiceId}</code> / added {formatTime(d.createdAt)}
                      </span>
                    </td>
                    <td className={tdClass}>
                      {d.body.licenceClass.replace(/_/g, ' ')}
                      <span className="block text-xs text-admin-fg-muted">{d.body.source}</span>
                    </td>
                    <td className={tdClass}>
                      {d.body.licenceReference}
                      {d.body.consentRecordId ? <span className="block text-xs text-admin-fg-muted">consent {d.body.consentRecordId.slice(0, 8)}</span> : null}
                    </td>
                    <td className={tdClass}>
                      <ExpiryBadge expiresOn={d.body.expiresOn} warnDays={warnDays} />
                    </td>
                    <td className={tdClass}>
                      <StatusBadge status={d.status} />
                    </td>
                    <td className={tdClass}>
                      {isSuper && d.status !== 'revoked' ? (
                        <div className="flex flex-wrap items-center gap-1">
                          <input aria-label="Reason" className={`${fieldClass} w-36`} placeholder="Reason" value={reasons[d.id] ?? ''} onChange={(e) => setReasons({ ...reasons, [d.id]: e.target.value })} />
                          {d.status === 'pending' ? (
                            <Button size="sm" disabled={busy} onClick={() => void setLicenceStatus(d.id, 'approved')}>
                              Approve
                            </Button>
                          ) : null}
                          <Button size="sm" variant="outline" disabled={busy} onClick={() => void setLicenceStatus(d.id, 'revoked')}>
                            Revoke
                          </Button>
                        </div>
                      ) : null}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!licences.loading && (licences.data?.items.length ?? 0) === 0 ? <p className="py-3 text-admin-fg-muted">No licence record yet.</p> : null}
          </div>

          {isSuper ? (
            <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
              <p className="font-medium text-admin-fg-default">Add a licence record</p>
              <div className="grid gap-2 md:grid-cols-3">
                <label className="text-xs font-medium text-admin-fg-muted">
                  ElevenLabs voice id (checked against the account)
                  <input className={`${fieldClass} mt-1`} value={licence.voiceId} onChange={(e) => setLicence({ ...licence, voiceId: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Licence class
                  <select className={`${fieldClass} mt-1`} value={licence.licenceClass} onChange={(e) => setLicence({ ...licence, licenceClass: e.target.value })}>
                    {SP_LICENCE_CLASSES.map((c) => (
                      <option key={c} value={c}>
                        {c.replace(/_/g, ' ')}
                      </option>
                    ))}
                  </select>
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Source of the voice
                  <input className={`${fieldClass} mt-1`} value={licence.source} maxLength={200} onChange={(e) => setLicence({ ...licence, source: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted md:col-span-2">
                  Licence reference or terms
                  <input className={`${fieldClass} mt-1`} value={licence.licenceReference} maxLength={500} onChange={(e) => setLicence({ ...licence, licenceReference: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Expiry date (optional)
                  <input className={`${fieldClass} mt-1`} type="date" value={licence.expiresOn} onChange={(e) => setLicence({ ...licence, expiresOn: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted md:col-span-2">
                  Consent record (required for a cloned or own-recording voice)
                  <select className={`${fieldClass} mt-1`} value={licence.consentRecordId} onChange={(e) => setLicence({ ...licence, consentRecordId: e.target.value })}>
                    <option value="">none</option>
                    {(consents.data?.items ?? [])
                      .filter((c) => c.status !== 'revoked')
                      .map((c) => (
                        <option key={c.id} value={c.id}>
                          {c.body.subjectName} ({c.status})
                        </option>
                      ))}
                  </select>
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Notes
                  <input className={`${fieldClass} mt-1`} value={licence.notes} maxLength={1000} onChange={(e) => setLicence({ ...licence, notes: e.target.value })} />
                </label>
              </div>
              <Button size="sm" disabled={busy || licence.voiceId.trim().length === 0 || licence.source.trim().length === 0 || licence.licenceReference.trim().length === 0} onClick={() => void addLicence()}>
                Add the licence record
              </Button>
            </div>
          ) : (
            <p className="text-xs text-admin-fg-muted">Adding or approving a licence record needs a Super Admin.</p>
          )}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Consent records</CardTitle>
          <CardDescription>
            Documented consent of the person whose voice was cloned or recorded: who agreed, to what, when, and until when. A cloned or own-recording voice is accepted for publication only while its
            consent record is approved and current. Audio of candidates is never stored by Voice Studio.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {consents.error ? <Notice tone="error">{consents.error}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Person</th>
                  <th className={thClass}>Agreed to</th>
                  <th className={thClass}>Obtained</th>
                  <th className={thClass}>Expiry</th>
                  <th className={thClass}>Status</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {(consents.data?.items ?? []).map((d) => (
                  <tr key={d.id}>
                    <td className={tdClass}>
                      {d.body.subjectName}
                      <span className="block text-xs text-admin-fg-muted">{d.body.consentReference}</span>
                    </td>
                    <td className={tdClass}>{d.body.scope}</td>
                    <td className={tdClass}>{d.body.obtainedOn}</td>
                    <td className={tdClass}>
                      <ExpiryBadge expiresOn={d.body.expiresOn} warnDays={warnDays} />
                    </td>
                    <td className={tdClass}>
                      <StatusBadge status={d.status} />
                    </td>
                    <td className={tdClass}>
                      {isSuper && d.status !== 'revoked' ? (
                        <div className="flex flex-wrap items-center gap-1">
                          <input aria-label="Reason" className={`${fieldClass} w-36`} placeholder="Reason" value={reasons[d.id] ?? ''} onChange={(e) => setReasons({ ...reasons, [d.id]: e.target.value })} />
                          {d.status === 'pending' ? (
                            <Button size="sm" disabled={busy} onClick={() => void setConsentStatus(d.id, 'approved')}>
                              Approve
                            </Button>
                          ) : null}
                          <Button size="sm" variant="outline" disabled={busy} onClick={() => void setConsentStatus(d.id, 'revoked')}>
                            Revoke
                          </Button>
                        </div>
                      ) : null}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!consents.loading && (consents.data?.items.length ?? 0) === 0 ? <p className="py-3 text-admin-fg-muted">No consent record yet.</p> : null}
          </div>

          {isSuper ? (
            <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
              <p className="font-medium text-admin-fg-default">Add a consent record</p>
              <div className="grid gap-2 md:grid-cols-3">
                <label className="text-xs font-medium text-admin-fg-muted">
                  Person who consented
                  <input className={`${fieldClass} mt-1`} value={consent.subjectName} maxLength={200} onChange={(e) => setConsent({ ...consent, subjectName: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Voice id (optional)
                  <input className={`${fieldClass} mt-1`} value={consent.voiceId} onChange={(e) => setConsent({ ...consent, voiceId: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Reference of the signed consent
                  <input className={`${fieldClass} mt-1`} value={consent.consentReference} maxLength={500} onChange={(e) => setConsent({ ...consent, consentReference: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted md:col-span-3">
                  What they agreed to
                  <input className={`${fieldClass} mt-1`} value={consent.scope} maxLength={500} onChange={(e) => setConsent({ ...consent, scope: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Date obtained
                  <input className={`${fieldClass} mt-1`} type="date" value={consent.obtainedOn} onChange={(e) => setConsent({ ...consent, obtainedOn: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Expiry date (optional)
                  <input className={`${fieldClass} mt-1`} type="date" value={consent.expiresOn} onChange={(e) => setConsent({ ...consent, expiresOn: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Notes
                  <input className={`${fieldClass} mt-1`} value={consent.notes} maxLength={1000} onChange={(e) => setConsent({ ...consent, notes: e.target.value })} />
                </label>
              </div>
              <Button
                size="sm"
                disabled={busy || consent.subjectName.trim().length === 0 || consent.consentReference.trim().length === 0 || consent.scope.trim().length === 0 || consent.obtainedOn.length === 0}
                onClick={() => void addConsent()}
              >
                Add the consent record
              </Button>
            </div>
          ) : (
            <p className="text-xs text-admin-fg-muted">Adding or approving a consent record needs a Super Admin.</p>
          )}
        </CardContent>
      </Card>
    </div>
  );
}
