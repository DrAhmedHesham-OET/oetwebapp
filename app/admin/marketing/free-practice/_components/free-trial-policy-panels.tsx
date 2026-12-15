'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import { Layers, ListFilter, ScrollText } from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Checkbox } from '@/components/admin/ui/checkbox';
import { Input } from '@/components/admin/ui/input';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { Textarea } from '@/components/admin/ui/textarea';
import { InlineAlert } from '@/components/ui/alert';
import {
  applyFreeTrialBulk,
  applyFreeTrialOverrides,
  fetchFreeTrialOverrides,
  fetchFreeTrialPolicy,
  previewFreeTrialBulk,
  previewFreeTrialOverrides,
  previewFreeTrialPolicy,
  removeFreeTrialOverride,
  saveFreeTrialPolicy,
  type FreeTrialAudience,
  type FreeTrialBulkAction,
  type FreeTrialBulkPreview,
  type FreeTrialOverridePreview,
  type FreeTrialOverrideRow,
  type FreeTrialPolicy,
  type FreeTrialPolicyChoice,
  type FreeTrialPolicyPreview,
  type FreeTrialPolicyState,
  type FreeTrialProductOption,
} from '@/lib/api/admin-free-practice';
import { ConfirmDialog } from './campaign-dialogs';
import { errorMessage, formatBoth } from './format';

const panelClass = 'rounded-admin-lg border border-admin-border bg-admin-bg-surface p-5';

const CHOICES = [
  { value: 'allow', label: 'Allow (may receive the trial)' },
  { value: 'exclude', label: 'Exclude (does not receive it)' },
];

const REASON_TEXT: Record<string, string> = {
  paid_active: 'Holds a live paid package',
  paid_past: 'Had paid access that ended',
  weekly_used: 'Used weekly free practice credits',
  weekly_never_used: 'Enrolled in weekly free practice, never used it',
  sample_user: 'Only used an old public sample',
  registration_window: 'Registered outside the date range',
  existing_accounts_off: 'Existing accounts are switched off',
  new_accounts_off: 'New accounts are switched off',
  override_deny: 'Denied by an override',
  override_allow: 'Allowed by an override',
  shared_device: 'Same device as another account',
  same_mailbox: 'Same mailbox as another account',
  linked_account: 'Linked to another account',
};

type RegistrationValue = Pick<
  FreeTrialPolicy,
  'registrationMode' | 'registrationFrom' | 'registrationTo' | 'registrationLastDays' | 'inclusiveBoundary' | 'timeZone'
>;

/** Registration date filter shared by the policy and the bulk audience: the zone and the boundary rule are always shown. */
function RegistrationFields({ value, onChange }: { value: RegistrationValue; onChange: (patch: Partial<RegistrationValue>) => void }) {
  const needsFrom = value.registrationMode === 'from' || value.registrationMode === 'range';
  const needsTo = value.registrationMode === 'before' || value.registrationMode === 'range';
  const local = (text: string | null) => (text ? text.slice(0, 16) : '');
  return (
    <div className="grid gap-3 md:grid-cols-3">
      <NativeSelect
        label="Registration date"
        value={value.registrationMode}
        onChange={(event) => onChange({ registrationMode: event.target.value as RegistrationValue['registrationMode'] })}
        options={[
          { value: 'all', label: 'Any date' },
          { value: 'from', label: 'From a date (at or after)' },
          { value: 'before', label: 'Before a date' },
          { value: 'range', label: 'Between two dates' },
          { value: 'last_days', label: 'In the last N days' },
        ]}
      />
      {needsFrom ? (
        <Input label="From" type="datetime-local" value={local(value.registrationFrom)} onChange={(event) => onChange({ registrationFrom: event.target.value || null })} />
      ) : null}
      {needsTo ? (
        <Input label={value.registrationMode === 'before' ? 'Before' : 'Until'} type="datetime-local" value={local(value.registrationTo)} onChange={(event) => onChange({ registrationTo: event.target.value || null })} />
      ) : null}
      {value.registrationMode === 'last_days' ? (
        <Input
          label="Days"
          type="number"
          min={1}
          value={value.registrationLastDays}
          onChange={(event) => onChange({ registrationLastDays: Math.max(1, Number.parseInt(event.target.value, 10) || 1) })}
        />
      ) : null}
      {value.registrationMode !== 'all' ? (
        <>
          <Input label="Time zone (IANA name)" value={value.timeZone} onChange={(event) => onChange({ timeZone: event.target.value })} hint="For example UTC or Africa/Cairo. The dates above are read in this zone." />
          <NativeSelect
            label="A registration exactly on a boundary"
            value={value.inclusiveBoundary ? 'in' : 'out'}
            onChange={(event) => onChange({ inclusiveBoundary: event.target.value === 'in' })}
            options={[{ value: 'in', label: 'Is inside (inclusive)' }, { value: 'out', label: 'Is outside (exclusive)' }]}
          />
        </>
      ) : null}
    </div>
  );
}

/** A filterable list of product codes with names. Codes that are not in the catalogue stay visible so they can be removed. */
function ProductPicker({
  label,
  products,
  selected,
  onChange,
  quick,
}: {
  label: string;
  products: FreeTrialProductOption[];
  selected: string[];
  onChange: (codes: string[]) => void;
  quick?: { label: string; codes: string[] };
}) {
  const [filter, setFilter] = useState('');
  const chosen = useMemo(() => new Set(selected), [selected]);
  const names = useMemo(() => new Map<string, FreeTrialProductOption>(products.map((p) => [p.code.toLowerCase(), p] as const)), [products]);
  const term = filter.trim().toLowerCase();
  const shown = products.filter((p) => !term || p.code.toLowerCase().includes(term) || p.name.toLowerCase().includes(term)).slice(0, 60);
  const toggle = (code: string, on: boolean) => {
    const key = code.toLowerCase();
    onChange(on ? [...new Set([...selected, key])] : selected.filter((c) => c !== key));
  };
  return (
    <div className="rounded-admin border border-admin-border p-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p className="text-sm font-medium text-admin-fg-default">{label} ({selected.length})</p>
        {quick && quick.codes.length > 0 ? (
          <Button size="sm" variant="outline" onClick={() => onChange([...new Set([...selected, ...quick.codes])])}>{quick.label}</Button>
        ) : null}
      </div>
      {selected.length > 0 ? (
        <ul className="mt-2 flex flex-wrap gap-1.5">
          {selected.map((code) => (
            <li key={code}>
              <Badge variant={names.has(code) ? 'primary' : 'warning'}>
                {names.get(code)?.name ?? `${code} (not in the catalogue)`} · {code}
                <button type="button" className="ml-1.5 font-bold" aria-label={`Remove ${code}`} onClick={() => toggle(code, false)}>×</button>
              </Badge>
            </li>
          ))}
        </ul>
      ) : <p className="mt-1 text-xs text-admin-fg-muted">None selected.</p>}
      <Input aria-label={`Filter ${label}`} placeholder="Filter by name or code" value={filter} onChange={(event) => setFilter(event.target.value)} wrapperClassName="mt-2" />
      <ul className="mt-2 max-h-56 space-y-1 overflow-y-auto">
        {shown.map((product) => (
          <li key={`${product.kind}:${product.code}`}>
            <Checkbox
              checked={chosen.has(product.code.toLowerCase())}
              onCheckedChange={(on) => toggle(product.code, on === true)}
              label={<span>{product.name} <span className="text-xs text-admin-fg-muted">· {product.code} · {product.kind === 'plan' ? 'package' : 'add-on'}{product.category ? ` · ${product.category}` : ''}</span></span>}
            />
          </li>
        ))}
        {shown.length === 0 ? <li className="text-xs text-admin-fg-muted">No product matches.</li> : null}
      </ul>
    </div>
  );
}

function CountsGrid({ counts }: { counts: FreeTrialPolicyPreview['counts'] }) {
  return (
    <div className="mt-3 space-y-3">
      <div className="grid grid-cols-2 gap-3 md:grid-cols-4">
        <KpiTile label="Learner accounts" value={counts.totalLearners} size="sm" />
        <KpiTile label="Would receive the trial" value={counts.eligible} hint={`${counts.eligibleExisting} existing · ${counts.eligibleNew} new`} size="sm" tone="success" />
        <KpiTile label="Excluded by the policy" value={counts.excluded} size="sm" />
        <KpiTile label="Already hold a wallet" value={counts.alreadyGranted} size="sm" />
        <KpiTile label="Denied by override" value={counts.deniedByOverride} size="sm" />
        <KpiTile label="Allowed by override" value={counts.allowedByOverride} size="sm" />
        <KpiTile label="Would be refused by a protection" value={counts.deniedByProtection} hint="same mailbox, linked or same device" size="sm" />
        <KpiTile label="Eligible, email not verified" value={counts.eligibleUnverifiedEmail} hint="get credits after verifying" size="sm" />
        <KpiTile label="Live paid access" value={counts.livePaid} size="sm" />
        <KpiTile label="Past paid access only" value={counts.pastPaidOnly} size="sm" />
        <KpiTile label="Never paid" value={counts.neverPaid} size="sm" />
        <KpiTile label="Used weekly free practice" value={counts.weeklyUsed} hint={`${counts.weeklyEnrolledNeverUsed} enrolled, never used`} size="sm" />
      </div>
      {Object.keys(counts.reasonCounts).length > 0 ? (
        <p className="text-xs text-admin-fg-muted">
          Why excluded:{' '}
          {Object.entries(counts.reasonCounts).map(([code, n]) => `${REASON_TEXT[code] ?? code}: ${n}`).join(' · ')}
        </p>
      ) : null}
    </div>
  );
}

/**
 * Eligibility policy (owner handover of 8 Dec 2026, section 03). Nothing is hard-coded: paid access, previous free use, registration dates
 * and existing / new accounts are owner choices, saved as numbered versions with the counts they gave. The protections (verified email,
 * VPN, same device, one grant per account) and an explicit denial always sit around the policy and cannot be turned off here.
 */
export function FreeTrialPolicyPanel({ canWrite, onSaved }: { canWrite: boolean; onSaved: () => void }) {
  const [state, setState] = useState<FreeTrialPolicyState | null>(null);
  const [draft, setDraft] = useState<FreeTrialPolicy | null>(null);
  const [preset, setPreset] = useState('custom');
  const [preview, setPreview] = useState<FreeTrialPolicyPreview | null>(null);
  const [reason, setReason] = useState('');
  const [confirming, setConfirming] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      const next = await fetchFreeTrialPolicy();
      setState(next);
      setDraft(next.policy);
      setPreset(next.saved ? next.preset : 'custom');
      setPreview(null);
    } catch (err) {
      setError(errorMessage(err, 'The policy could not be loaded.'));
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const patch = (change: Partial<FreeTrialPolicy>) => {
    setDraft((current) => (current ? { ...current, ...change } : current));
    setPreset('custom');
    setPreview(null);
  };

  const runPreview = async (policy: FreeTrialPolicy | null = draft) => {
    if (!policy) return;
    setBusy(true);
    setError(null);
    try {
      setPreview(await previewFreeTrialPolicy(policy));
    } catch (err) {
      setError(errorMessage(err, 'The preview could not be calculated.'));
    } finally {
      setBusy(false);
    }
  };

  const save = async () => {
    if (!draft) return;
    setBusy(true);
    setError(null);
    try {
      const next = await saveFreeTrialPolicy(draft, preset, reason.trim());
      setState(next);
      setDraft(next.policy);
      setPreview(null);
      setReason('');
      setConfirming(false);
      setNotice(`Policy version ${next.version} saved. It applies to every new grant and every re-check from now on; wallets already granted are never taken away.`);
      onSaved();
    } catch (err) {
      setError(errorMessage(err, 'The policy could not be saved.'));
      setConfirming(false);
    } finally {
      setBusy(false);
    }
  };

  if (!state || !draft) {
    return (
      <section className={panelClass} aria-labelledby="free-trial-policy">
        <h2 id="free-trial-policy" className="text-lg font-semibold text-admin-fg-default">Eligibility policy</h2>
        {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : <p className="mt-2 text-sm text-admin-fg-muted">Loading...</p>}
      </section>
    );
  }

  const registration = draft;
  return (
    <section className={panelClass} aria-labelledby="free-trial-policy">
      <h2 id="free-trial-policy" className="flex items-center gap-2 text-lg font-semibold text-admin-fg-default">
        <ScrollText className="h-5 w-5 text-admin-primary" aria-hidden="true" />
        Eligibility policy
        <Badge variant={state.saved ? 'success' : 'warning'}>{state.saved ? `Saved: version ${state.version} (${state.preset})` : 'Not saved yet'}</Badge>
      </h2>
      <p className="mt-1 text-xs text-admin-fg-muted">
        Who may receive the one welcome allocation. Paid access, past or present, weekly use and registration dates are your choices below
        (nothing is hard-coded). Verified email, the VPN and same-device checks, the one-grant-per-account rule and individual denials always
        apply on top. This policy only reads paid records; it never changes paid access or sample access.
      </p>
      {state.note ? <InlineAlert variant="warning" className="mt-3">{state.note}</InlineAlert> : null}
      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}
      {notice ? <InlineAlert variant="success" className="mt-3" dismissible onDismiss={() => setNotice(null)}>{notice}</InlineAlert> : null}

      <div className="mt-3 rounded-admin border border-admin-border p-3">
        <p className="text-sm font-semibold text-admin-fg-default">Saved policy in words</p>
        <ul className="mt-1 list-disc space-y-0.5 pl-5 text-xs text-admin-fg-muted">
          {state.describe.map((line) => <li key={line}>{line}</li>)}
        </ul>
      </div>

      {canWrite ? (
        <>
          <div className="mt-4">
            <p className="text-sm font-medium text-admin-fg-default">Start from a launch preset (editable, nothing is saved until you save)</p>
            <div className="mt-2 grid gap-2 md:grid-cols-3">
              {state.presets.map((item) => (
                <button
                  key={item.key}
                  type="button"
                  onClick={() => { setDraft(item.policy); setPreset(item.key); void runPreview(item.policy); }}
                  className={`rounded-admin border p-3 text-left text-xs ${preset === item.key ? 'border-admin-primary bg-admin-bg-subtle' : 'border-admin-border'}`}
                >
                  <span className="block text-sm font-semibold text-admin-fg-default">{item.label}</span>
                  <span className="mt-1 block text-admin-fg-muted">{item.description}</span>
                </button>
              ))}
            </div>
          </div>

          <div className="mt-4 grid gap-3 md:grid-cols-3">
            <NativeSelect label="Holds a live paid package" value={draft.paidActive} onChange={(event) => patch({ paidActive: event.target.value as FreeTrialPolicyChoice })} options={CHOICES} />
            <NativeSelect label="Paid access that has ended" value={draft.paidPast} onChange={(event) => patch({ paidPast: event.target.value as FreeTrialPolicyChoice })} options={CHOICES} />
            <NativeSelect
              label="Which products count as paid access"
              value={draft.paidProducts}
              onChange={(event) => patch({ paidProducts: event.target.value as FreeTrialPolicy['paidProducts'] })}
              options={[{ value: 'all', label: 'Every paid course, package and add-on' }, { value: 'selected', label: 'Only the products I select' }]}
            />
            <NativeSelect label="Used weekly free practice credits" value={draft.weeklyUsed} onChange={(event) => patch({ weeklyUsed: event.target.value as FreeTrialPolicyChoice })} options={CHOICES} />
            <NativeSelect label="Weekly enrolled, never used a credit" value={draft.weeklyNeverUsed} onChange={(event) => patch({ weeklyNeverUsed: event.target.value as FreeTrialPolicyChoice })} options={CHOICES} />
            <NativeSelect label="Only used an old public sample" value={draft.sampleUsers} onChange={(event) => patch({ sampleUsers: event.target.value as FreeTrialPolicyChoice })} options={CHOICES} />
          </div>

          <div className="mt-3 grid gap-3 md:grid-cols-2">
            {draft.paidProducts === 'selected' ? (
              <ProductPicker label="Products that count as paid access" products={state.products} selected={draft.paidProductCodes} onChange={(codes) => patch({ paidProductCodes: codes })} />
            ) : null}
            <ProductPicker
              label="Exceptions: products that never count (for example Nursing Full)"
              products={state.products}
              selected={draft.paidExceptionCodes}
              onChange={(codes) => patch({ paidExceptionCodes: codes })}
              quick={{ label: 'Add the Nursing Full plans', codes: state.nursingFullCodes }}
            />
          </div>

          <div className="mt-3">
            <RegistrationFields value={registration} onChange={(change) => patch(change)} />
          </div>

          <div className="mt-3 grid gap-3 md:grid-cols-3">
            <div className="space-y-2">
              <Checkbox checked={draft.allowExisting} onCheckedChange={(on) => patch({ allowExisting: on === true })} label="Existing accounts may receive the trial" />
              <Checkbox checked={draft.allowNew} onCheckedChange={(on) => patch({ allowNew: on === true })} label="New accounts may receive the trial (after email verification)" />
            </div>
            <Input
              label="New accounts are those registered from (optional)"
              type="datetime-local"
              value={draft.newAccountsFrom ? draft.newAccountsFrom.slice(0, 16) : ''}
              onChange={(event) => patch({ newAccountsFrom: event.target.value || null })}
              hint={`Blank: the moment the trial was first switched on${state.activatedAt ? ` (${formatBoth(state.activatedAt)})` : ' (not yet)'}. Read in the time zone above.`}
            />
          </div>

          <div className="mt-4 flex flex-wrap items-end gap-3">
            <Button variant="outline" startIcon={<ListFilter className="h-4 w-4" aria-hidden="true" />} onClick={() => void runPreview()} loading={busy}>Preview the counts</Button>
            <Input label="Reason (required)" value={reason} onChange={(event) => setReason(event.target.value)} wrapperClassName="min-w-[18rem]" />
            <Button onClick={() => setConfirming(true)} disabled={busy || reason.trim().length < 3 || !preview}>Save as a new version</Button>
          </div>
          {!preview ? <p className="mt-1 text-xs text-admin-fg-muted">Preview the counts first: a policy is saved together with the numbers it gave.</p> : null}
        </>
      ) : null}

      {preview ? (
        <div className="mt-4 rounded-admin border border-admin-primary/40 bg-admin-bg-subtle p-3">
          <p className="text-sm font-semibold text-admin-fg-default">Preview of the draft</p>
          <ul className="mt-1 list-disc space-y-0.5 pl-5 text-xs text-admin-fg-muted">
            {preview.describe.map((line) => <li key={line}>{line}</li>)}
          </ul>
          {preview.warnings.map((line) => <InlineAlert key={line} variant="warning" className="mt-2">{line}</InlineAlert>)}
          <CountsGrid counts={preview.counts} />
        </div>
      ) : null}

      {state.history.length > 0 ? (
        <details className="mt-4">
          <summary className="cursor-pointer text-xs font-medium text-admin-fg-default">Saved versions ({state.history.length})</summary>
          <ul className="mt-2 space-y-1 text-xs text-admin-fg-muted">
            {state.history.map((item) => (
              <li key={item.version}>
                <span className="text-admin-fg-default">Version {item.version}</span> ({item.preset}) · {formatBoth(item.createdAt)}{item.createdByName ? ` · ${item.createdByName}` : ''}
                {item.counts ? ` · ${item.counts.eligible} would receive it of ${item.counts.totalLearners}` : ''}{item.reason ? ` · ${item.reason}` : ''}
              </li>
            ))}
          </ul>
        </details>
      ) : null}

      <ConfirmDialog
        open={confirming}
        title="Save this eligibility policy?"
        body="It becomes the next policy version and applies to every new grant and every re-check from now on. Wallets already granted are never taken away, paid access is never touched, and the change is audited with your reason and these counts."
        actionLabel="Save policy"
        busy={busy}
        onCancel={() => setConfirming(false)}
        onConfirm={() => void save()}
      />
    </section>
  );
}

const STATE_LABEL: Record<string, string> = {
  matched: 'Matched',
  unknown: 'No account with this address',
  conflict: 'Has the opposite override',
  already_set: 'Already set',
};

/** Individual email overrides: allow or deny, with a bulk paste and a preview of matches, conflicts and unknown addresses. Deny wins. */
export function FreeTrialOverridesPanel({ canWrite }: { canWrite: boolean }) {
  const [emails, setEmails] = useState('');
  const [action, setAction] = useState<'allow' | 'deny'>('deny');
  const [preview, setPreview] = useState<FreeTrialOverridePreview | null>(null);
  const [includeUnknown, setIncludeUnknown] = useState(false);
  const [replaceConflicts, setReplaceConflicts] = useState(false);
  const [grantNow, setGrantNow] = useState(false);
  const [note, setNote] = useState('');
  const [reason, setReason] = useState('');
  const [confirming, setConfirming] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [filter, setFilter] = useState('');
  const [listAction, setListAction] = useState('');
  const [list, setList] = useState<{ total: number; items: FreeTrialOverrideRow[] } | null>(null);
  const [skip, setSkip] = useState(0);

  const loadList = useCallback(async () => {
    try {
      const page = await fetchFreeTrialOverrides({ action: listAction || undefined, search: filter.trim() || undefined, skip, take: 25 });
      setList({ total: page.total, items: page.items });
    } catch (err) {
      setError(errorMessage(err, 'The overrides could not be loaded.'));
    }
  }, [filter, listAction, skip]);

  useEffect(() => {
    void loadList();
  }, [loadList]);

  const runPreview = async () => {
    setBusy(true);
    setError(null);
    try {
      setPreview(await previewFreeTrialOverrides(emails, action));
    } catch (err) {
      setError(errorMessage(err, 'The preview could not be calculated.'));
    } finally {
      setBusy(false);
    }
  };

  const apply = async () => {
    setBusy(true);
    setError(null);
    try {
      const result = await applyFreeTrialOverrides({ emails, action, includeUnknown, replaceConflicts, grantNow, note: note.trim() || undefined, reason: reason.trim() });
      setConfirming(false);
      setNotice(`${result.applied} override(s) saved, ${result.unchanged} already set, ${result.conflicts} left because of an opposite override, ${result.unknownSkipped} unknown address(es) skipped${result.granted > 0 ? `, ${result.granted} account(s) granted` : ''}.`);
      setPreview(null);
      setEmails('');
      setReason('');
      void loadList();
    } catch (err) {
      setError(errorMessage(err, 'The overrides could not be saved.'));
      setConfirming(false);
    } finally {
      setBusy(false);
    }
  };

  const remove = async (row: FreeTrialOverrideRow) => {
    setBusy(true);
    setError(null);
    try {
      await removeFreeTrialOverride(row.id, reason.trim());
      void loadList();
    } catch (err) {
      setError(errorMessage(err, 'The override could not be removed.'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className={panelClass} aria-labelledby="free-trial-overrides">
      <h2 id="free-trial-overrides" className="flex items-center gap-2 text-lg font-semibold text-admin-fg-default">
        <Layers className="h-5 w-5 text-admin-primary" aria-hidden="true" />
        Individual overrides (allow or deny by email)
      </h2>
      <p className="mt-1 text-xs text-admin-fg-muted">
        A deny always wins. An allow only lifts the policy: it never bypasses the verified-email, VPN, same-device or one-grant-per-account
        rules, and never gives a second allocation. Removing an override returns the account to the policy. Emails are masked.
      </p>
      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}
      {notice ? <InlineAlert variant="success" className="mt-3" dismissible onDismiss={() => setNotice(null)}>{notice}</InlineAlert> : null}

      {canWrite ? (
        <div className="mt-3 space-y-3">
          <div className="grid gap-3 md:grid-cols-[minmax(0,1fr)_16rem]">
            <Textarea label="Paste email addresses (separated by new lines, commas or spaces)" rows={4} value={emails} onChange={(event) => { setEmails(event.target.value); setPreview(null); }} />
            <div className="space-y-3">
              <NativeSelect label="Override" value={action} onChange={(event) => { setAction(event.target.value as 'allow' | 'deny'); setPreview(null); }} options={[{ value: 'deny', label: 'Deny (never receives the trial)' }, { value: 'allow', label: 'Allow (lifts the policy)' }]} />
              <Button variant="outline" onClick={() => void runPreview()} loading={busy} disabled={emails.trim().length === 0}>Preview matches</Button>
            </div>
          </div>
          {preview ? (
            <div className="rounded-admin border border-admin-primary/40 bg-admin-bg-subtle p-3 text-xs">
              <p className="text-admin-fg-default">
                {preview.total} address(es): <strong>{preview.matched}</strong> matched · {preview.alreadySet} already set · <strong>{preview.conflicts}</strong> with the opposite override · {preview.unknown} unknown
                {preview.invalid.length > 0 ? ` · ${preview.invalid.length} not an email (${preview.invalid.slice(0, 5).join(', ')})` : ''}
              </p>
              <div className="mt-2 max-h-56 overflow-auto">
                <table className="w-full text-left">
                  <tbody className="divide-y divide-admin-border">
                    {preview.rows.map((row) => (
                      <tr key={row.key}>
                        <td className="py-1 pr-3 text-admin-fg-default">{row.email}</td>
                        <td className="py-1 pr-3">{row.displayName ?? 'No name'}</td>
                        <td className="py-1 pr-3"><Badge variant={row.state === 'conflict' ? 'warning' : row.state === 'unknown' ? 'muted' : 'info'}>{STATE_LABEL[row.state] ?? row.state}</Badge></td>
                        <td className="py-1 pr-3 text-admin-fg-muted">{row.walletStatus ? `wallet ${row.walletStatus}${row.walletBalance !== null ? ` (${row.walletBalance})` : ''}` : ''}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
                {preview.rowsTruncated ? <p className="mt-1 text-admin-fg-muted">Only the first 500 rows are shown; the counts cover all of them.</p> : null}
              </div>
              <div className="mt-3 grid gap-2 md:grid-cols-2">
                <Checkbox checked={includeUnknown} onCheckedChange={(on) => setIncludeUnknown(on === true)} label="Also save addresses with no account yet (they apply when someone registers with them)" />
                {action === 'allow' ? <Checkbox checked={replaceConflicts} onCheckedChange={(on) => setReplaceConflicts(on === true)} label="Replace an existing deny with this allow" /> : null}
                {action === 'allow' ? <Checkbox checked={grantNow} onCheckedChange={(on) => setGrantNow(on === true)} label="Grant the welcome allocation now (the protections still apply)" /> : null}
              </div>
              <div className="mt-3 flex flex-wrap items-end gap-3">
                <Input label="Note (optional)" value={note} onChange={(event) => setNote(event.target.value)} wrapperClassName="min-w-[14rem]" />
                <Input label="Reason (required)" value={reason} onChange={(event) => setReason(event.target.value)} wrapperClassName="min-w-[14rem]" />
                <Button onClick={() => setConfirming(true)} disabled={busy || reason.trim().length < 3 || preview.matched + (includeUnknown ? preview.unknown : 0) + (replaceConflicts ? preview.conflicts : 0) === 0}>
                  Apply to {preview.matched + (includeUnknown ? preview.unknown : 0) + (replaceConflicts ? preview.conflicts : 0)}
                </Button>
              </div>
            </div>
          ) : null}
        </div>
      ) : null}

      <form className="mt-4 grid gap-3 md:grid-cols-4" onSubmit={(event) => { event.preventDefault(); setSkip(0); void loadList(); }}>
        <NativeSelect label="Show" value={listAction} onChange={(event) => { setListAction(event.target.value); setSkip(0); }} options={[{ value: '', label: 'All overrides' }, { value: 'deny', label: 'Denied' }, { value: 'allow', label: 'Allowed' }]} />
        <Input label="Search (email or note)" value={filter} onChange={(event) => setFilter(event.target.value)} />
        <div className="flex items-end"><Button type="submit" variant="outline">Search</Button></div>
      </form>
      {list ? (
        list.items.length === 0 ? <p className="mt-3 text-sm text-admin-fg-muted">No override.</p> : (
          <ul className="mt-3 divide-y divide-admin-border">
            {list.items.map((row) => (
              <li key={row.id} className="flex flex-wrap items-center gap-2 py-2 text-xs">
                <Badge variant={row.action === 'deny' ? 'danger' : 'success'}>{row.action === 'deny' ? 'Denied' : 'Allowed'}</Badge>
                <span className="text-admin-fg-default">{row.email}</span>
                {row.walletStatus ? <span className="text-admin-fg-muted">wallet {row.walletStatus}{row.walletBalance !== null ? ` (${row.walletBalance} credits)` : ''}</span> : <span className="text-admin-fg-muted">no wallet</span>}
                <span className="min-w-0 flex-1 text-admin-fg-muted">{row.note ? `${row.note} · ` : ''}{row.createdByName}, {formatBoth(row.createdAt)}</span>
                {canWrite ? <Button size="sm" variant="outline" disabled={busy || reason.trim().length < 3} onClick={() => void remove(row)}>Remove</Button> : null}
              </li>
            ))}
          </ul>
        )
      ) : null}
      {list && list.total > 25 ? (
        <div className="mt-2 flex items-center justify-between text-xs text-admin-fg-muted">
          <span>{skip + 1}-{Math.min(skip + list.items.length, list.total)} of {list.total}</span>
          <div className="flex gap-2">
            <Button size="sm" variant="outline" disabled={skip === 0} onClick={() => setSkip(Math.max(0, skip - 25))}>Previous</Button>
            <Button size="sm" variant="outline" disabled={skip + 25 >= list.total} onClick={() => setSkip(skip + 25)}>Next</Button>
          </div>
        </div>
      ) : null}
      {canWrite ? <p className="mt-1 text-xs text-admin-fg-muted">Removing an override uses the reason typed in the form above.</p> : null}
      <ConfirmDialog
        open={confirming}
        title={action === 'deny' ? 'Deny these accounts?' : 'Allow these accounts?'}
        body={action === 'deny'
          ? 'These addresses can no longer receive the trial: nothing new starts for them. A balance and its history are kept, and paid access is untouched. Audited with your reason.'
          : 'These addresses are lifted over the policy. The verified-email, VPN, same-device and one-grant rules still apply, and no one gets a second allocation. Audited with your reason.'}
        actionLabel="Apply"
        destructive={action === 'deny'}
        busy={busy}
        onCancel={() => setConfirming(false)}
        onConfirm={() => void apply()}
      />
    </section>
  );
}

const DEFAULT_AUDIENCE: FreeTrialAudience = {
  currentAccess: 'any',
  previousAccess: 'any',
  productCodes: [],
  registrationMode: 'all',
  registrationFrom: null,
  registrationTo: null,
  registrationLastDays: 14,
  inclusiveBoundary: true,
  timeZone: 'UTC',
  wallet: 'any',
};

const BULK_COPY: Record<FreeTrialBulkAction, { label: string; body: string; destructive: boolean }> = {
  grant: { label: 'Grant the welcome allocation to everyone eligible', body: 'Each account is judged by the saved policy and every protection at the moment of the grant; an account that already has a wallet is skipped (no second allocation, ever).', destructive: false },
  allow: { label: 'Allow, then grant', body: 'Saves an allow override for each account (a deny stays a deny) and grants the welcome allocation where the protections allow it.', destructive: false },
  deny: { label: 'Deny (disable the free trial)', body: 'Saves a deny override for each account: nothing new starts for them. Balances and history are kept; paid access is untouched.', destructive: true },
  clear: { label: 'Clear overrides (back to the policy)', body: 'Removes the individual overrides of these accounts. Wallets are not changed.', destructive: false },
  adjust: { label: 'Adjust existing wallets (add or remove credits)', body: 'Adds or removes the same number of credits (steps of 100) on every audience wallet, as one audited ledger row each. A balance never goes below zero; wallets that cannot take it are skipped.', destructive: true },
};

/** Bulk audience switch: pick an audience, preview the counts, then apply one action to all of it. The audience must still match the preview. */
export function FreeTrialBulkPanel({ canWrite, step, onChanged }: { canWrite: boolean; step: number; onChanged: () => void }) {
  const [audience, setAudience] = useState<FreeTrialAudience>(DEFAULT_AUDIENCE);
  const [action, setAction] = useState<FreeTrialBulkAction>('grant');
  const [delta, setDelta] = useState(String(step));
  const [products, setProducts] = useState<FreeTrialProductOption[]>([]);
  const [preview, setPreview] = useState<FreeTrialBulkPreview | null>(null);
  const [reason, setReason] = useState('');
  const [confirming, setConfirming] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  useEffect(() => {
    void fetchFreeTrialPolicy().then((state) => setProducts(state.products)).catch(() => setProducts([]));
  }, []);

  const deltaValue = Number.parseInt(delta, 10);
  const deltaOk = action !== 'adjust' || (Number.isFinite(deltaValue) && deltaValue !== 0 && deltaValue % step === 0 && Math.abs(deltaValue) <= 10_000);

  const patch = (change: Partial<FreeTrialAudience>) => {
    setAudience((current) => ({ ...current, ...change }));
    setPreview(null);
  };

  const runPreview = async () => {
    setBusy(true);
    setError(null);
    try {
      setPreview(await previewFreeTrialBulk(audience, action, action === 'adjust' ? deltaValue : 0));
    } catch (err) {
      setError(errorMessage(err, 'The preview could not be calculated.'));
    } finally {
      setBusy(false);
    }
  };

  const apply = async () => {
    if (!preview) return;
    setBusy(true);
    setError(null);
    try {
      const result = await applyFreeTrialBulk(audience, action, action === 'adjust' ? deltaValue : 0, reason.trim(), preview.matched);
      setConfirming(false);
      setNotice(`Bulk ${action} finished for ${result.matched} account(s): ${Object.entries(result.counts).map(([key, n]) => `${key.replace(/_/g, ' ')} ${n}`).join(', ') || 'nothing changed'}. Run ${result.run} is in the audit trail.`);
      setPreview(null);
      setReason('');
      onChanged();
    } catch (err) {
      setError(errorMessage(err, 'The bulk action could not be applied.'));
      setConfirming(false);
    } finally {
      setBusy(false);
    }
  };

  const copy = BULK_COPY[action];
  const registration: RegistrationValue = audience;
  return (
    <section className={panelClass} aria-labelledby="free-trial-bulk">
      <h2 id="free-trial-bulk" className="flex items-center gap-2 text-lg font-semibold text-admin-fg-default">
        <Layers className="h-5 w-5 text-admin-primary" aria-hidden="true" />
        Bulk audience actions
      </h2>
      <p className="mt-1 text-xs text-admin-fg-muted">
        Choose an audience, preview the counts, then apply one action to all of it. Current and previous paid access are separate filters. Nothing
        here touches paid access, a wallet is never granted twice and never goes negative, and the whole run is one audited event.
      </p>
      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}
      {notice ? <InlineAlert variant="success" className="mt-3" dismissible onDismiss={() => setNotice(null)}>{notice}</InlineAlert> : null}

      <div className="mt-3 grid gap-3 md:grid-cols-4">
        <NativeSelect label="Current paid access" value={audience.currentAccess} onChange={(event) => patch({ currentAccess: event.target.value as FreeTrialAudience['currentAccess'] })} options={[{ value: 'any', label: 'Any' }, { value: 'holds', label: 'Holds live paid access' }, { value: 'none', label: 'Holds none' }]} />
        <NativeSelect label="Previous paid access" value={audience.previousAccess} onChange={(event) => patch({ previousAccess: event.target.value as FreeTrialAudience['previousAccess'] })} options={[{ value: 'any', label: 'Any' }, { value: 'had', label: 'Had paid access that ended' }, { value: 'never', label: 'Never had paid access' }]} />
        <NativeSelect label="Free trial wallet" value={audience.wallet} onChange={(event) => patch({ wallet: event.target.value as FreeTrialAudience['wallet'] })} options={[{ value: 'any', label: 'Any' }, { value: 'none', label: 'No wallet yet' }, { value: 'granted', label: 'Has credits' }, { value: 'exhausted', label: 'Used all credits' }]} />
      </div>
      <div className="mt-3 grid gap-3 md:grid-cols-2">
        <ProductPicker label="Package groups for the two access filters (none: any paid product)" products={products} selected={audience.productCodes} onChange={(codes) => patch({ productCodes: codes })} />
        <div>
          <RegistrationFields value={registration} onChange={(change) => patch(change)} />
        </div>
      </div>

      {canWrite ? (
        <div className="mt-4 grid gap-3 md:grid-cols-3">
          <NativeSelect label="Action" value={action} onChange={(event) => { setAction(event.target.value as FreeTrialBulkAction); setPreview(null); }} options={(Object.keys(BULK_COPY) as FreeTrialBulkAction[]).map((value) => ({ value, label: BULK_COPY[value].label }))} />
          {action === 'adjust' ? (
            <Input
              label={`Credits per wallet (steps of ${step}; negative removes)`}
              inputMode="numeric"
              value={delta}
              onChange={(event) => { setDelta(event.target.value); setPreview(null); }}
              error={deltaOk ? undefined : `A non-zero multiple of ${step}, at most 10000.`}
            />
          ) : <div />}
          <div className="flex items-end"><Button variant="outline" onClick={() => void runPreview()} loading={busy} disabled={!deltaOk}>Preview the audience</Button></div>
        </div>
      ) : null}
      <p className="mt-1 text-xs text-admin-fg-muted">{copy.body}</p>

      {preview ? (
        <div className="mt-4 rounded-admin border border-admin-primary/40 bg-admin-bg-subtle p-3">
          <div className="grid grid-cols-2 gap-3 md:grid-cols-4">
            <KpiTile label="Accounts in the audience" value={preview.matched} size="sm" />
            <KpiTile label="With a wallet" value={preview.withWallet} size="sm" />
            <KpiTile label="Without a wallet" value={preview.withoutWallet} size="sm" />
            {action === 'adjust' ? (
              <KpiTile label="Wallets that can take it" value={preview.adjustable} hint={`${preview.adjustSkipped} would be skipped`} size="sm" tone="success" />
            ) : (
              <KpiTile label="Would receive the trial" value={preview.eligibleForGrant} hint={`${preview.excludedByPolicy} excluded · ${preview.deniedByOverride} denied`} size="sm" tone="success" />
            )}
          </div>
          {Object.keys(preview.reasons).length > 0 && action !== 'adjust' ? (
            <p className="mt-2 text-xs text-admin-fg-muted">Why excluded: {Object.entries(preview.reasons).map(([code, n]) => `${REASON_TEXT[code] ?? code}: ${n}`).join(' · ')}</p>
          ) : null}
          {preview.sample.length > 0 ? <p className="mt-2 text-xs text-admin-fg-muted">Sample: {preview.sample.map((row) => row.email).join(', ')}</p> : null}
          <p className="mt-1 text-xs text-admin-fg-muted">{preview.note}</p>
          {preview.tooLarge ? <InlineAlert variant="error" className="mt-2">This audience is larger than the bulk limit of {preview.bulkMax}. Narrow the filters or raise the limit under Trial settings.</InlineAlert> : null}
          {canWrite ? (
            <div className="mt-3 flex flex-wrap items-end gap-3">
              <Input label="Reason (required)" value={reason} onChange={(event) => setReason(event.target.value)} wrapperClassName="min-w-[18rem]" />
              <Button onClick={() => setConfirming(true)} disabled={busy || reason.trim().length < 3 || preview.matched === 0 || preview.tooLarge}>Apply to {preview.matched} accounts</Button>
            </div>
          ) : null}
        </div>
      ) : null}

      <ConfirmDialog
        open={confirming}
        title={`Apply to ${preview?.matched ?? 0} accounts?`}
        body={`${copy.body} The audience is checked again and the action refuses if it changed since the preview. Audited with your reason.`}
        actionLabel="Apply"
        destructive={copy.destructive}
        busy={busy}
        onCancel={() => setConfirming(false)}
        onConfirm={() => void apply()}
      />
    </section>
  );
}
