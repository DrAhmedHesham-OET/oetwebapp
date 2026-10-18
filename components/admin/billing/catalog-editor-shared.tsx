'use client';

/**
 * Pieces the billing catalog editors (plans, add-ons, AI packages) all need: the same validators,
 * messages, option helpers and the add-on / AI package table and form blocks. Plan, add-on and AI
 * package fields themselves stay in their own editors because they differ per product.
 */

import { useCallback, useEffect, useState, type ReactNode } from 'react';
import Link from 'next/link';
import { AlertTriangle, Archive, CheckCircle2, History as HistoryIcon, Layers, Trash2 } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Badge } from '@/components/ui/badge';
import { Input, Textarea } from '@/components/ui/form-controls';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { BillingConfirmDialog } from './confirm-dialog';
import type { CatalogHistoryTarget } from './catalog-version-history-drawer';
import { deleteAdminBillingAddOn, fetchAdminBillingAddOns } from '@/lib/api';
import { parseBillingPrice } from '@/lib/api/admin-users';

// ---------------------------------------------------------------------------
// Constants and plain helpers (plans, add-ons and AI packages)
// ---------------------------------------------------------------------------

export const MANAGED_COPY_HINT = 'Managed in Packages.';
export const READ_ONLY_FIELD_CLASS = 'cursor-not-allowed text-muted';
export const READ_ONLY_BILLING_MESSAGE = 'You have read-only billing access.';
export const ORIGINAL_PRICE_ERROR = 'Original price must be 0 or more, for example 59 or 59.99, or blank for none.';

export type CatalogFeedback = { tone: 'success' | 'error'; message: string };

/** A block title with its rule behind a small "i", so each block stays one line of chrome. */
export function BlockHeading({ title, tip, action }: { title: string; tip?: ReactNode; action?: ReactNode }) {
  return (
    <div className="mb-3 flex items-center justify-between gap-2">
      <div className="flex items-center gap-1">
        <p className="text-sm font-semibold text-navy">{title}</p>
        {tip ? <InfoTip label={`About ${title}`} className="h-7 w-7">{tip}</InfoTip> : null}
      </div>
      {action}
    </div>
  );
}

/** One row of status tiles above a catalog table, counted from the rows the editor already loaded. */
export function CatalogStatusTiles({ rows, label }: { rows: { status?: string }[]; label: string }) {
  if (rows.length === 0) return null;
  let active = 0;
  let archived = 0;
  for (const row of rows) {
    const value = (row.status ?? 'active').toLowerCase();
    if (value === 'active') active += 1;
    else if (value === 'archived') archived += 1;
  }
  const notLive = rows.length - active - archived;
  return (
    <div role="group" aria-label={`${label} status summary`} className="grid grid-cols-2 gap-3 lg:grid-cols-4">
      <KpiTile size="sm" label={label} value={rows.length} tone="info" icon={<Layers className="h-4 w-4" />} />
      <KpiTile size="sm" label="Active" value={active} tone="success" icon={<CheckCircle2 className="h-4 w-4" />} />
      <KpiTile
        size="sm"
        label="Not live"
        value={notLive}
        hint="Draft, inactive or legacy"
        tone={notLive > 0 ? 'warning' : 'default'}
        icon={<AlertTriangle className="h-4 w-4" />}
      />
      <KpiTile size="sm" label="Archived" value={archived} icon={<Archive className="h-4 w-4" />} />
    </div>
  );
}

// Keep an unknown stored value selectable, so opening a legacy row and pressing Save never
// silently changes it.
export function withCurrentOption(options: { value: string; label: string }[], current: string) {
  if (!current || options.some((option) => option.value === current)) return options;
  return [...options, { value: current, label: `${current} (current)` }];
}

export function intOr(v: string, fallback = 0): number {
  const n = Number(v.trim());
  return Number.isFinite(n) ? Math.max(0, Math.round(n)) : fallback;
}

export function sortByDisplayOrder<T extends { displayOrder?: number; price: number }>(rows: T[]): T[] {
  return [...rows].sort((a, b) => (a.displayOrder ?? 0) - (b.displayOrder ?? 0) || a.price - b.price);
}

/**
 * Blank is valid and means an empty object; anything else must parse to a JSON object.
 * `hint` finishes the sentence "Must be a JSON object, ...".
 */
export function parseJsonObject(raw: string, hint: string): { value: Record<string, unknown>; error: string | null } {
  const trimmed = raw.trim();
  if (!trimmed) return { value: {}, error: null };
  let parsed: unknown;
  try {
    parsed = JSON.parse(trimmed);
  } catch (error) {
    return { value: {}, error: error instanceof Error ? `Invalid JSON — ${error.message}` : 'Invalid JSON.' };
  }
  if (parsed === null || typeof parsed !== 'object' || Array.isArray(parsed)) {
    return { value: {}, error: `Must be a JSON object, ${hint}.` };
  }
  return { value: parsed as Record<string, unknown>, error: null };
}

export function validateNameAndPrice(
  rawName: string,
  rawPrice: string,
): { ok: true; name: string; price: number } | { ok: false; message: string } {
  const name = rawName.trim();
  if (!name) return { ok: false, message: 'Name is required.' };
  // parseBillingPrice rejects a blank box: Number('') is 0 and would publish it for free.
  const price = parseBillingPrice(rawPrice);
  if (price === null) return { ok: false, message: 'Enter a price of 0 or more, for example 49 or 49.99.' };
  return { ok: true, name, price };
}

/**
 * Blank means "no strikethrough". The server only clears the stored price when it receives 0
 * (a missing value keeps it), so a blank box is sent as 0. Null means the box is not a valid price.
 */
export function parseOriginalPriceGbp(raw: string): number | null {
  if (!raw.trim()) return 0;
  return parseBillingPrice(raw);
}

// ---------------------------------------------------------------------------
// Add-on and AI package editors (both edit AddOn rows through the same admin API)
// ---------------------------------------------------------------------------

/** The admin add-on read projection fields both the add-on and AI package editors read. */
export interface AdminAddOnBaseRow {
  id: string;
  code: string;
  name: string;
  description?: string;
  price: number;
  currency: string;
  durationDays?: number;
  displayOrder?: number;
  status?: string;
  addonKind?: string;
  grantEntitlements?: Record<string, unknown> | null;
  // Catalog version metadata.
  versionCount?: number;
  activeVersionNumber?: number | null;
  latestVersionNumber?: number | null;
  // Server flag: Name/Description are owned by the Packages tab.
  packageManaged?: boolean;
}

export type AddOnDeleteTarget = Pick<AdminAddOnBaseRow, 'id' | 'code' | 'name'>;

function isAiPackageAddOn(row: { addonKind?: string }): boolean {
  return (row.addonKind ?? '').toLowerCase() === 'ai_package';
}

/** Loads the add-on list and keeps either the AI packages or every other add-on. */
export function useAddOnRows<T extends AdminAddOnBaseRow>({
  aiPackages,
  failureMessage,
}: {
  aiPackages: boolean;
  failureMessage: string;
}) {
  const [rows, setRows] = useState<T[]>([]);
  const [status, setStatus] = useState<'loading' | 'success' | 'error'>('loading');
  const [loadError, setLoadError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setStatus('loading');
    try {
      const result = (await fetchAdminBillingAddOns()) as unknown as T[];
      // AI packages have their own tab; every other add-on belongs to the add-ons tab.
      const wanted = (Array.isArray(result) ? result : []).filter((row) => isAiPackageAddOn(row) === aiPackages);
      setRows(wanted);
      setStatus('success');
      setLoadError(null);
    } catch (error) {
      setLoadError(error instanceof Error ? error.message : failureMessage);
      setStatus('error');
    }
  }, [aiPackages, failureMessage]);

  useEffect(() => { void load(); }, [load]);

  return { rows, status, loadError, load };
}

/** Typed hard-delete flow. `label` is the lower-case noun used in messages, e.g. "add-on" or "AI package". */
export function useAddOnHardDelete({
  canWrite,
  label,
  reload,
  setFeedback,
}: {
  canWrite: boolean;
  label: string;
  reload: () => Promise<void>;
  setFeedback: (feedback: CatalogFeedback | null) => void;
}) {
  const [target, setTarget] = useState<AddOnDeleteTarget | null>(null);
  const [confirmInput, setConfirmInput] = useState('');
  const [deleting, setDeleting] = useState(false);

  const requestDelete = useCallback((row: AddOnDeleteTarget) => {
    setTarget(row);
    setConfirmInput('');
    setFeedback(null);
  }, [setFeedback]);

  const cancel = useCallback(() => {
    setTarget(null);
    setConfirmInput('');
  }, []);

  const confirm = useCallback(async () => {
    if (!canWrite) {
      setFeedback({ tone: 'error', message: READ_ONLY_BILLING_MESSAGE });
      return;
    }
    if (!target) return;
    setDeleting(true);
    setFeedback(null);
    try {
      await deleteAdminBillingAddOn(target.id);
      setTarget(null);
      setConfirmInput('');
      setFeedback({ tone: 'success', message: `${label.charAt(0).toUpperCase()}${label.slice(1)} "${target.name}" hard-deleted.` });
      await reload();
    } catch (error) {
      const message = error instanceof Error ? error.message : `Failed to delete ${label}.`;
      setFeedback({
        tone: 'error',
        message: /in[_ ]use|archive|subscription|quote/i.test(message)
          ? `${message} Use Edit to archive instead (Status = Archived).`
          : message,
      });
    } finally {
      setDeleting(false);
    }
  }, [canWrite, label, reload, setFeedback, target]);

  return { target, confirmInput, setConfirmInput, deleting, requestDelete, cancel, confirm };
}

export function AddOnHardDeleteDialog({
  deletion,
  title,
  describe,
}: {
  deletion: ReturnType<typeof useAddOnHardDelete>;
  title: string;
  describe: (row: AddOnDeleteTarget) => string;
}) {
  const { target } = deletion;
  return (
    <BillingConfirmDialog
      open={target !== null}
      title={title}
      description={target ? describe(target) : ''}
      confirmPhrase={target?.code ?? ''}
      confirmInput={deletion.confirmInput}
      onConfirmInputChange={deletion.setConfirmInput}
      confirmLabel="Permanently delete"
      variant="danger"
      loading={deletion.deleting}
      onConfirm={() => { void deletion.confirm(); }}
      onCancel={deletion.cancel}
    />
  );
}

export function AddOnStatusBadge({ status }: { status?: string }) {
  const value = (status ?? 'active').toLowerCase();
  return <Badge variant={value === 'active' ? 'success' : 'default'}>{value}</Badge>;
}

/** The History / Edit / Delete cell of an add-on or AI package table row. `label` names the row's kind for the Delete button. */
export function AddOnRowActions({
  row,
  label,
  canWrite,
  onHistory,
  onEdit,
  onDelete,
}: {
  row: AddOnDeleteTarget;
  label: string;
  canWrite: boolean;
  onHistory: (target: CatalogHistoryTarget) => void;
  onEdit: () => void;
  onDelete: () => void;
}) {
  return (
    <td className="px-3 py-3 text-right">
      <div className="flex justify-end gap-2">
        <Button
          variant="secondary"
          size="sm"
          onClick={() => onHistory({ kind: 'add_on', id: row.id, name: row.name, code: row.code })}
          aria-label={`View version history for ${row.name}`}
        >
          <HistoryIcon className="h-4 w-4" /> History
        </Button>
        <Button variant="secondary" size="sm" onClick={onEdit}>Edit</Button>
        <Button
          variant="destructive"
          size="sm"
          onClick={onDelete}
          disabled={!canWrite}
          aria-label={`Hard delete ${label} ${row.name}`}
        >
          <Trash2 className="h-4 w-4" /> Delete
        </Button>
      </div>
    </td>
  );
}

/** Per-editor wording of the Name / Code / Description block. */
export interface AddOnIdentityCopy {
  namePlaceholder: string;
  descriptionPlaceholder: string;
  codePlaceholder?: string;
  codeHintOnCreate: string;
  codeHintOnEdit: string;
  managedNoteTestId: string;
  /** Last sentence of the note shown when Name and Description are managed in the Packages tab. */
  managedNoteTail: string;
}

/** Name, Code and Description fields plus the "managed in Packages" note. */
export function AddOnIdentityFields({
  form,
  copyManaged,
  copy,
  onFieldChange,
}: {
  form: { id: string | null; code: string; name: string; description: string };
  copyManaged: boolean;
  copy: AddOnIdentityCopy;
  onFieldChange: (field: 'name' | 'code' | 'description', value: string) => void;
}) {
  return (
    <>
      <div className="grid gap-4 sm:grid-cols-2">
        <Input
          label="Name"
          value={form.name}
          onChange={(e) => onFieldChange('name', e.target.value)}
          placeholder={copy.namePlaceholder}
          readOnly={copyManaged}
          className={copyManaged ? READ_ONLY_FIELD_CLASS : undefined}
          hint={copyManaged ? MANAGED_COPY_HINT : undefined}
        />
        <Input
          label="Code"
          value={form.code}
          onChange={(e) => onFieldChange('code', e.target.value)}
          placeholder={copy.codePlaceholder}
          hint={form.id ? copy.codeHintOnEdit : copy.codeHintOnCreate}
          disabled={!!form.id}
        />
      </div>
      <Textarea
        label="Description"
        value={form.description}
        onChange={(e) => onFieldChange('description', e.target.value)}
        placeholder={copy.descriptionPlaceholder}
        readOnly={copyManaged}
        className={copyManaged ? READ_ONLY_FIELD_CLASS : undefined}
        hint={copyManaged ? MANAGED_COPY_HINT : undefined}
      />
      {copyManaged ? (
        <p className="text-xs leading-5 text-muted" data-testid={copy.managedNoteTestId}>
          Name and description come from the package record.{' '}
          <Link
            href={`/admin/billing/pricing?tab=packages&code=${encodeURIComponent(form.code)}`}
            className="font-medium text-primary hover:underline"
          >
            Edit in Packages
          </Link>
          . {copy.managedNoteTail}
        </p>
      ) : null}
    </>
  );
}
