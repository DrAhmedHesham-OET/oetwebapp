import { useId, useMemo, useState, type ReactNode } from 'react';
import Link from 'next/link';
import { ChevronDown, ChevronRight, Eye, EyeOff, Lock, Plus, Search, Trash2 } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { EmptyState } from '@/components/admin/ui/empty-state';
import type { RuntimeSettingsIntegrationTestResponse } from './runtime-settings-types';
import type { SectionId } from './runtime-settings-fields';
import { SECTION_META } from './runtime-settings-defaults';
import { MASKED } from './runtime-settings-transforms';

/** The small "i" beside a label: a rule or warning that does not need a line under the field. */
function FieldTip({ label, tip }: { label: string; tip?: string }) {
  return tip ? (
    <InfoTip label={`About ${label}`} className="h-7 w-7">
      {tip}
    </InfoTip>
  ) : null;
}

/* SecretField */

export interface SecretFieldProps {
  label: string;
  hint?: string;
  tip?: string;
  /** Original server value: '' = unset, '********' = set, anything else = literal. */
  serverValue: string;
  /** Working draft value (same conventions as serverValue). */
  draftValue: string;
  onChange: (next: string) => void;
}

export function SecretField({ label, hint, tip, serverValue, draftValue, onChange }: SecretFieldProps) {
  const reactId = useId();
  const inputId = `secret-${reactId}`;
  const [reveal, setReveal] = useState(false);

  const isSetOnServer = serverValue === MASKED;
  const isUntouched = draftValue === serverValue;
  // Display empty when untouched + server-set so user sees the placeholder, not the literal '********'.
  const displayValue = isUntouched && isSetOnServer ? '' : draftValue;

  return (
    <div className="flex flex-col gap-1.5">
      <div className="flex items-center justify-between gap-2">
        <span className="flex min-w-0 items-center gap-0.5">
          <label htmlFor={inputId} className="text-sm font-semibold tracking-tight text-admin-fg-strong">
            {label}
          </label>
          <FieldTip label={label} tip={tip} />
        </span>
        {isSetOnServer ? (
          <Badge variant="success">Set</Badge>
        ) : (
          <Badge variant="default">Not set</Badge>
        )}
      </div>
      <div className="flex items-stretch gap-2">
        <div className="relative flex-1">
          <input
            id={inputId}
            type={reveal ? 'text' : 'password'}
            value={displayValue}
            placeholder={isSetOnServer ? MASKED : 'Enter value'}
            onChange={(event) => onChange(event.target.value)}
            autoComplete="off"
            spellCheck={false}
            className="w-full rounded-admin border border-admin-border bg-admin-bg-surface px-4 py-3 pr-12 text-sm text-admin-fg-default shadow-sm transition-[border-color,box-shadow] focus:border-[var(--admin-primary)] focus:outline-none focus:ring-2 focus:ring-[var(--admin-primary)]"
          />
          <button
            type="button"
            onClick={() => setReveal((v) => !v)}
            className="absolute inset-y-0 right-2 my-auto flex h-9 w-9 items-center justify-center rounded-admin text-admin-fg-muted hover:bg-[var(--admin-state-hover)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--admin-primary)]"
            aria-label={reveal ? `Hide ${label}` : `Show ${label}`}
          >
            {reveal ? <EyeOff className="h-4 w-4" aria-hidden="true" /> : <Eye className="h-4 w-4" aria-hidden="true" />}
          </button>
        </div>
        {isSetOnServer && (
          <Button
            type="button"
            variant="outline"
            size="sm"
            onClick={() => onChange('')}
            aria-label={`Clear ${label}`}
          >
            Clear
          </Button>
        )}
      </div>
      {hint ? <p className="text-xs leading-5 text-admin-fg-muted">{hint}</p> : null}
    </div>
  );
}

/* Read-only helpers */

/** Link to the AI Providers page, where a credential that is no longer edited here lives. */
export function ProvidersLink({ code }: { code: string }) {
  return (
    <Link href="/admin/ai-providers" className="font-medium text-[var(--admin-primary)] underline underline-offset-2">
      Managed on AI Providers ({code})
    </Link>
  );
}

/** Pointer to the one home of the global AI kill-switch and the per-feature kill list. */
export function KillSwitchLink() {
  return (
    <>
      The global AI kill-switch and the per-feature kill list are managed in{' '}
      <Link href="/admin/ai-usage" className="font-medium text-[var(--admin-primary)] underline underline-offset-2">
        AI Usage &gt; Budget &amp; Kill-switch
      </Link>
      , not here.
    </>
  );
}

/** A full-width note at the top of a section's field grid. */
export function SectionNote({ children }: { children: ReactNode }) {
  return <p className="text-xs leading-5 text-admin-fg-muted md:col-span-2">{children}</p>;
}

/** Set / not set status for a secret that is managed on another page. The value is never shown or sent from here. */
export function ReadOnlySecretStatus({ label, serverValue, hint }: { label: string; serverValue: string; hint?: ReactNode }) {
  return (
    <div className="flex flex-col gap-1.5">
      <div className="flex items-center justify-between gap-2">
        <span className="text-sm font-semibold tracking-tight text-admin-fg-strong">{label}</span>
        {serverValue === MASKED ? <Badge variant="success">Set</Badge> : <Badge variant="default">Not set</Badge>}
      </div>
      {hint ? <p className="text-xs leading-5 text-admin-fg-muted">{hint}</p> : null}
    </div>
  );
}

/* PlainField */

export interface PlainFieldProps {
  label: string;
  hint?: string;
  tip?: string;
  type?: 'text' | 'number' | 'url' | 'checkbox' | 'select' | 'textarea';
  options?: { value: string; label: string }[];
  value: string | number | boolean | null | undefined;
  onChange: (next: string | boolean) => void;
  /** Shown for reference only: the value is managed elsewhere (server configuration or AI Providers). */
  readOnly?: boolean;
}

export function PlainField({ label, hint, tip, type = 'text', options, value, onChange, readOnly = false }: PlainFieldProps) {
  const reactId = useId();
  const inputId = `plain-${reactId}`;
  const tone = readOnly ? 'bg-admin-bg-subtle text-admin-fg-muted' : 'bg-admin-bg-surface text-admin-fg-default';
  if (type === 'select') {
    return (
      <div className="flex flex-col gap-1.5">
        <span className="flex items-center gap-0.5">
          <label htmlFor={inputId} className="text-sm font-semibold tracking-tight text-admin-fg-strong">
            {label}
          </label>
          <FieldTip label={label} tip={tip} />
        </span>
        <select
          id={inputId}
          value={value === null || value === undefined ? '' : String(value)}
          onChange={(event) => onChange(event.target.value)}
          disabled={readOnly}
          className={`w-full rounded-admin border border-admin-border ${tone} px-4 py-3 text-sm shadow-sm transition-[border-color,box-shadow] focus:border-[var(--admin-primary)] focus:outline-none focus:ring-2 focus:ring-[var(--admin-primary)]`}
        >
          {(options ?? []).map((opt) => (
            <option key={opt.value} value={opt.value}>
              {opt.label}
            </option>
          ))}
        </select>
        {hint ? <p className="text-xs leading-5 text-admin-fg-muted">{hint}</p> : null}
      </div>
    );
  }
  if (type === 'textarea') {
    return (
      <div className="flex flex-col gap-1.5 md:col-span-2">
        <span className="flex items-center gap-0.5">
          <label htmlFor={inputId} className="text-sm font-semibold tracking-tight text-admin-fg-strong">
            {label}
          </label>
          <FieldTip label={label} tip={tip} />
        </span>
        <textarea
          id={inputId}
          rows={3}
          value={value === null || value === undefined ? '' : String(value)}
          onChange={(event) => onChange(event.target.value)}
          readOnly={readOnly}
          aria-readonly={readOnly || undefined}
          spellCheck={false}
          className={`w-full rounded-admin border border-admin-border ${tone} px-4 py-3 text-sm shadow-sm transition-[border-color,box-shadow] focus:border-[var(--admin-primary)] focus:outline-none focus:ring-2 focus:ring-[var(--admin-primary)]`}
        />
        {hint ? <p className="text-xs leading-5 text-admin-fg-muted">{hint}</p> : null}
      </div>
    );
  }
  if (type === 'checkbox') {
    return (
      <div className="flex flex-col gap-1.5">
        <span className="flex items-center gap-0.5">
          <label htmlFor={inputId} className="flex items-center gap-3 text-sm font-semibold tracking-tight text-admin-fg-strong">
            <input
              id={inputId}
              type="checkbox"
              checked={Boolean(value)}
              onChange={(event) => onChange(event.target.checked)}
              disabled={readOnly}
              className="h-4 w-4 rounded border-admin-border text-[var(--admin-primary)] focus:ring-[var(--admin-primary)]"
            />
            {label}
          </label>
          <FieldTip label={label} tip={tip} />
        </span>
        {hint ? <p className="text-xs leading-5 text-admin-fg-muted">{hint}</p> : null}
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-1.5">
      <span className="flex items-center gap-0.5">
        <label htmlFor={inputId} className="text-sm font-semibold tracking-tight text-admin-fg-strong">
          {label}
        </label>
        <FieldTip label={label} tip={tip} />
      </span>
      <input
        id={inputId}
        type={type}
        value={value === null || value === undefined ? '' : String(value)}
        onChange={(event) => onChange(event.target.value)}
        readOnly={readOnly}
        aria-readonly={readOnly || undefined}
        spellCheck={false}
        className={`w-full rounded-admin border border-admin-border ${tone} px-4 py-3 text-sm shadow-sm transition-[border-color,box-shadow] focus:border-[var(--admin-primary)] focus:outline-none focus:ring-2 focus:ring-[var(--admin-primary)]`}
      />
      {hint ? <p className="text-xs leading-5 text-admin-fg-muted">{hint}</p> : null}
    </div>
  );
}

/* Section */

export const DEVICE_EXEMPTION_EMAIL_PATTERN = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

/** The stored list is one comma-separated string. Mirrors AdminSecurityService.DeviceExemptionMaxCharacters on the server. */
export const DEVICE_EXEMPTION_MAX_CHARACTERS = 2000;

export function parseDeviceExemptionEmails(value: string | null | undefined): string[] {
  const seen = new Set<string>();
  return (value ?? '')
    .split(/[,;\r\n]+/)
    .map((email) => email.trim().toLowerCase())
    .filter((email) => {
      if (!email || seen.has(email)) return false;
      seen.add(email);
      return true;
    });
}

export interface DeviceExemptionEmailTableProps {
  value: string | null;
  onChange: (next: string) => void;
}

export function DeviceExemptionEmailTable({ value, onChange }: DeviceExemptionEmailTableProps) {
  const reactId = useId();
  const searchId = `device-exemption-search-${reactId}`;
  const addId = `device-exemption-add-${reactId}`;
  const [search, setSearch] = useState('');
  const [newEmail, setNewEmail] = useState('');
  const [addError, setAddError] = useState<string | null>(null);

  const emails = useMemo(() => parseDeviceExemptionEmails(value), [value]);
  const usedCharacters = emails.join(',').length;
  const visibleEmails = useMemo(() => {
    const query = search.trim().toLowerCase();
    return query ? emails.filter((email) => email.includes(query)) : emails;
  }, [emails, search]);

  function replaceEmails(next: string[]) {
    onChange(next.join(','));
  }

  function addEmail() {
    const email = newEmail.trim().toLowerCase();
    if (!DEVICE_EXEMPTION_EMAIL_PATTERN.test(email)) {
      setAddError('Enter a valid email address.');
      return;
    }
    if (emails.includes(email)) {
      setAddError('That email is already on the exemption list.');
      return;
    }

    if ([...emails, email].join(',').length > DEVICE_EXEMPTION_MAX_CHARACTERS) {
      setAddError(`The list would be longer than ${DEVICE_EXEMPTION_MAX_CHARACTERS} characters. Delete an entry first.`);
      return;
    }

    replaceEmails([...emails, email]);
    setNewEmail('');
    setAddError(null);
  }

  return (
    <div className="md:col-span-2 flex flex-col gap-4 rounded-admin border border-admin-border bg-admin-bg-subtle p-4">
      <div className="flex flex-col gap-1 sm:flex-row sm:items-start sm:justify-between sm:gap-4">
        <div>
          <h3 className="text-sm font-semibold tracking-tight text-admin-fg-strong">Device Verification Exemption List</h3>
          <p className="mt-1 max-w-3xl text-xs leading-5 text-admin-fg-muted">
            These addresses skip device OTP and risk step-up checks on every device and location. Staged until you click Save All.
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <Badge variant="default">{emails.length} email{emails.length === 1 ? '' : 's'}</Badge>
          <span className={usedCharacters > DEVICE_EXEMPTION_MAX_CHARACTERS ? 'text-xs text-admin-danger' : 'text-xs text-admin-fg-muted'}>
            {usedCharacters} of {DEVICE_EXEMPTION_MAX_CHARACTERS} characters used
          </span>
        </div>
      </div>

      <div className="grid grid-cols-1 gap-3 md:grid-cols-2">
        <div className="flex flex-col gap-1.5">
          <label htmlFor={searchId} className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">
            Search list
          </label>
          <div className="relative">
            <Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-admin-fg-muted" aria-hidden="true" />
            <input
              id={searchId}
              type="search"
              value={search}
              onChange={(event) => setSearch(event.target.value)}
              placeholder="Search by email"
              aria-label="Search exempt email addresses"
              spellCheck={false}
              className="w-full rounded-admin border border-admin-border bg-admin-bg-surface py-3 pl-10 pr-4 text-sm text-admin-fg-default shadow-sm transition-[border-color,box-shadow] focus:border-[var(--admin-primary)] focus:outline-none focus:ring-2 focus:ring-[var(--admin-primary)]"
            />
          </div>
        </div>

        <form
          className="flex flex-col gap-1.5"
          onSubmit={(event) => {
            event.preventDefault();
            addEmail();
          }}
        >
          <label htmlFor={addId} className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">
            Add email address
          </label>
          <div className="flex items-stretch gap-2">
            <input
              id={addId}
              type="email"
              value={newEmail}
              onChange={(event) => {
                setNewEmail(event.target.value);
                if (addError) setAddError(null);
              }}
              placeholder="owner@example.com"
              aria-label="Add exempt email address"
              spellCheck={false}
              className="min-w-0 flex-1 rounded-admin border border-admin-border bg-admin-bg-surface px-4 py-3 text-sm text-admin-fg-default shadow-sm transition-[border-color,box-shadow] focus:border-[var(--admin-primary)] focus:outline-none focus:ring-2 focus:ring-[var(--admin-primary)]"
            />
            <Button type="submit" variant="outline" size="sm" startIcon={<Plus className="h-4 w-4" />}>
              Add
            </Button>
          </div>
          {addError ? <p className="text-xs text-admin-danger" role="alert">{addError}</p> : null}
        </form>
      </div>

      <div className="overflow-x-auto rounded-admin border border-admin-border bg-admin-bg-surface">
        <table className="min-w-full text-left text-sm" aria-label="Device Verification Exemption List">
          <caption className="sr-only">Device Verification Exemption List</caption>
          <thead className="border-b border-admin-border bg-admin-bg-subtle text-xs uppercase tracking-wide text-admin-fg-muted">
            <tr>
              <th scope="col" className="w-16 px-4 py-3">#</th>
              <th scope="col" className="px-4 py-3">Email address</th>
              <th scope="col" className="w-32 px-4 py-3 text-right">Action</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-admin-border">
            {visibleEmails.length > 0 ? (
              visibleEmails.map((email, index) => (
                <tr key={email} className="align-middle">
                  <td className="px-4 py-3 tabular-nums text-admin-fg-muted">{index + 1}</td>
                  <td className="px-4 py-3 font-medium text-admin-fg-strong">{email}</td>
                  <td className="px-4 py-3 text-right">
                    <Button
                      type="button"
                      variant="destructive"
                      size="sm"
                      startIcon={<Trash2 className="h-3.5 w-3.5" />}
                      aria-label={`Delete ${email}`}
                      onClick={() => replaceEmails(emails.filter((candidate) => candidate !== email))}
                    >
                      Delete
                    </Button>
                  </td>
                </tr>
              ))
            ) : (
              <tr>
                <td colSpan={3} className="px-4 py-8 text-center text-sm text-admin-fg-muted">
                  {emails.length === 0 ? 'No exempt email addresses configured.' : 'No addresses match this search.'}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </div>
    </div>
  );
}

export interface SectionProps {
  id: SectionId;
  title: string;
  /** One short line under the title. */
  description: string;
  /** Longer rules for the section, behind a small "i" beside the header. */
  tip?: string;
  open: boolean;
  onToggle: () => void;
  testing: boolean;
  testStatus?: RuntimeSettingsIntegrationTestResponse;
  onTest: () => void;
  /** Hide the connection check when its result would depend on a setting that is no longer shown. */
  hideTest?: boolean;
  children: ReactNode;
}

export function Section({ id, title, description, tip, open, onToggle, testing, testStatus, onTest, hideTest = false, children }: SectionProps) {
  const headingId = `runtime-settings-${id}-heading`;
  return (
    <Card
      role="region"
      aria-labelledby={headingId}
      id={`runtime-settings-${id}`}
      className="scroll-mt-24"
    >
      <div className="flex items-center gap-1 pr-3">
        <button
          type="button"
          onClick={onToggle}
          aria-expanded={open}
          aria-controls={`runtime-settings-${id}-body`}
          className="flex min-w-0 flex-1 items-center justify-between gap-4 px-5 py-4 text-left rounded-admin-lg focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--admin-primary)]"
        >
          <span>
            <span id={headingId} className="block text-base font-semibold text-admin-fg-strong">
              {title}
            </span>
            <span className="mt-0.5 block text-xs text-admin-fg-muted">{description}</span>
          </span>
          {open ? (
            <ChevronDown className="h-5 w-5 shrink-0 text-admin-fg-muted" aria-hidden="true" />
          ) : (
            <ChevronRight className="h-5 w-5 shrink-0 text-admin-fg-muted" aria-hidden="true" />
          )}
        </button>
        <FieldTip label={title} tip={tip} />
      </div>
      {open && (
        <div id={`runtime-settings-${id}-body`} className="border-t border-admin-border px-5 py-5">
          {!hideTest && (
            <div className="mb-5 flex flex-col gap-3 rounded-admin border border-admin-border bg-admin-bg-subtle p-4 sm:flex-row sm:items-center sm:justify-between">
              <div>
                <div className="flex items-center gap-2">
                  <span className="text-sm font-semibold text-admin-fg-strong">Connection check</span>
                  {testStatus ? (
                    <Badge variant={testStatus.status === 'ok' ? 'success' : 'danger'}>
                      {testStatus.status === 'ok' ? 'Green' : 'Failed'}
                    </Badge>
                  ) : (
                    <Badge variant="default">Not tested</Badge>
                  )}
                </div>
                <p className="mt-1 text-xs leading-5 text-admin-fg-muted">
                  {testStatus?.message ?? 'Non-mutating check. No learner data is sent.'}
                </p>
              </div>
              <Button
                type="button"
                variant="outline"
                size="sm"
                onClick={onTest}
                disabled={testing}
                loading={testing}
                loadingText="Testing..."
                aria-label={`Test ${title}`}
              >
                Test
              </Button>
            </div>
          )}
          <div className="grid grid-cols-1 gap-5 md:grid-cols-2">{children}</div>
        </div>
      )}
    </Card>
  );
}

/* Loading skeleton */

export function LoadingState() {
  return (
    <div className="space-y-4" aria-busy="true" aria-live="polite">
      {SECTION_META.slice(0, 6).map((s) => (
        <Card key={s.id}>
          <CardContent className="p-5 pt-5">
            <Skeleton className="h-5 w-1/3" />
            <Skeleton className="mt-3 h-4 w-2/3" />
            <div className="mt-4 grid grid-cols-1 gap-3 md:grid-cols-2">
              <Skeleton className="h-12 w-full" />
              <Skeleton className="h-12 w-full" />
            </div>
          </CardContent>
        </Card>
      ))}
    </div>
  );
}

/* Locked state */

export function LockedState() {
  return (
    <Card surface="tinted-warning">
      <CardContent className="p-8 pt-8">
        <EmptyState
          variant="error"
          size="md"
          illustration={<Lock aria-hidden="true" />}
          title="System administrator access required"
          description="Runtime Settings holds production secrets and needs the system_admin permission. Ask a super-admin for access."
        />
      </CardContent>
    </Card>
  );
}
