'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { History as HistoryIcon, Plus, Trash2 } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { Badge } from '@/components/ui/badge';
import { Input, Select, Textarea, Checkbox } from '@/components/ui/form-controls';
import { InlineAlert } from '@/components/ui/alert';
import { Modal } from '@/components/ui/modal';
import { BillingArchiveDialog, BillingConfirmDialog, needsArchiveConfirmation } from './confirm-dialog';
import {
  CatalogVersionHistoryDrawer,
  CatalogVersionMeta,
  type CatalogHistoryTarget,
} from './catalog-version-history-drawer';
import { resolveWebsitePackageByCode } from '@/lib/catalog-website-packages';
import {
  createAdminBillingAddOn,
  deleteAdminBillingAddOn,
  updateAdminBillingAddOn,
  fetchAdminBillingAddOns,
} from '@/lib/api';
import { parseBillingPrice } from '@/lib/api/admin-users';

interface AdminAddOnRow {
  id: string;
  code: string;
  name: string;
  description?: string;
  price: number;
  currency: string;
  interval?: string;
  durationDays?: number;
  grantCredits?: number;
  displayOrder?: number;
  isRecurring?: boolean;
  appliesToAllPlans?: boolean;
  isStackable?: boolean;
  quantityStep?: number;
  maxQuantity?: number | null;
  status?: string;
  addonKind?: string;
  grantEntitlements?: Record<string, unknown> | null;
  compatiblePlanCodes?: string[];
  // OET 2026 catalog fields.
  originalPriceGbp?: number | null;
  eligibilityFlag?: string | null;
  requiresEligibleParent?: boolean;
  lettersGranted?: number;
  sessionsGranted?: number;
  // Catalog version metadata.
  versionCount?: number;
  activeVersionNumber?: number | null;
  latestVersionNumber?: number | null;
  // Server flag: Name/Description are owned by Subscriptions & Packages.
  packageManaged?: boolean;
}

const MANAGED_COPY_HINT = 'Managed in Subscriptions & Packages.';
const READ_ONLY_FIELD_CLASS = 'cursor-not-allowed text-muted';

const INTERVAL_OPTIONS = [
  { value: 'one_time', label: 'One-time' },
  { value: 'month', label: 'Monthly' },
  { value: 'year', label: 'Yearly' },
];
const STATUS_OPTIONS = [
  { value: 'active', label: 'Active (visible)' },
  { value: 'inactive', label: 'Inactive' },
  { value: 'draft', label: 'Draft' },
  { value: 'archived', label: 'Archived' },
];

// A blank kind keeps the stored one (the server ignores a blank). AI packages are managed on their own tab.
const ADDON_KIND_OPTIONS = [
  { value: '', label: 'Not set' },
  { value: 'review_credits', label: 'Review credits' },
  { value: 'writing_assessments', label: 'Writing assessments' },
  { value: 'speaking_sessions', label: 'Speaking sessions' },
  { value: 'tutor_book', label: 'Tutor Book' },
  { value: 'other', label: 'Other' },
];
const ELIGIBILITY_FLAG_OPTIONS = [
  { value: '', label: 'None' },
  { value: 'writing_addons', label: 'writing_addons' },
  { value: 'speaking_addons', label: 'speaking_addons' },
  { value: 'tutor_book_discount', label: 'tutor_book_discount' },
];

// Keep an unknown stored value selectable, so opening a legacy add-on and pressing Save never
// silently changes it.
function withCurrentOption(options: { value: string; label: string }[], current: string) {
  if (!current || options.some((option) => option.value === current)) return options;
  return [...options, { value: current, label: `${current} (current)` }];
}

interface FormState {
  id: string | null;
  code: string;
  name: string;
  description: string;
  price: string;
  currency: string;
  interval: string;
  durationDays: string;
  grantCredits: string;
  displayOrder: string;
  isRecurring: boolean;
  appliesToAllPlans: boolean;
  isStackable: boolean;
  maxQuantity: string;
  status: string;
  addonKind: string;
  compatiblePlanCodes: string;
  packageManaged: boolean;
  grantEntitlementsJson: string;
  quantityStep: string;
  // OET 2026 catalog fields.
  originalPriceGbp: string;
  eligibilityFlag: string;
  requiresEligibleParent: boolean;
  lettersGranted: string;
  sessionsGranted: string;
}

function emptyForm(): FormState {
  return {
    id: null, code: '', name: '', description: '', price: '', currency: 'GBP',
    interval: 'one_time', durationDays: '0', grantCredits: '0', displayOrder: '0',
    isRecurring: false, appliesToAllPlans: true, isStackable: true, maxQuantity: '',
    status: 'active', addonKind: 'review_credits', compatiblePlanCodes: '', packageManaged: false,
    grantEntitlementsJson: '{}', quantityStep: '1',
    originalPriceGbp: '', eligibilityFlag: '', requiresEligibleParent: false,
    lettersGranted: '0', sessionsGranted: '0',
  };
}

// A code that only resolves through a package's legacy alias is not managed: the server never
// mirrors overlay copy onto aliased add-on rows, so locking them would make them uneditable.
function isCopyManaged(row: AdminAddOnRow): boolean {
  if (row.packageManaged === true) return true;
  const pkg = row.code ? resolveWebsitePackageByCode(row.code) : undefined;
  return pkg !== undefined && !(pkg.legacyCodes && pkg.legacyCodes.length > 0);
}

function toForm(row: AdminAddOnRow): FormState {
  return {
    id: row.id,
    code: row.code ?? '',
    name: row.name ?? '',
    description: row.description ?? '',
    price: row.price != null ? String(row.price) : '',
    currency: row.currency || 'GBP',
    interval: row.interval || 'one_time',
    durationDays: row.durationDays != null ? String(row.durationDays) : '0',
    grantCredits: row.grantCredits != null ? String(row.grantCredits) : '0',
    displayOrder: row.displayOrder != null ? String(row.displayOrder) : '0',
    isRecurring: row.isRecurring ?? false,
    appliesToAllPlans: row.appliesToAllPlans ?? true,
    isStackable: row.isStackable ?? true,
    maxQuantity: row.maxQuantity != null ? String(row.maxQuantity) : '',
    status: (row.status || 'active').toLowerCase(),
    // A stored blank stays blank (the server then keeps it) instead of becoming review_credits.
    addonKind: row.addonKind || '',
    compatiblePlanCodes: Array.isArray(row.compatiblePlanCodes) ? row.compatiblePlanCodes.join(', ') : '',
    packageManaged: isCopyManaged(row),
    grantEntitlementsJson: JSON.stringify(row.grantEntitlements ?? {}, null, 2),
    quantityStep: String(typeof row.quantityStep === 'number' && row.quantityStep >= 1 ? row.quantityStep : 1),
    originalPriceGbp: row.originalPriceGbp == null ? '' : String(row.originalPriceGbp),
    eligibilityFlag: row.eligibilityFlag ?? '',
    requiresEligibleParent: row.requiresEligibleParent ?? false,
    lettersGranted: String(row.lettersGranted ?? 0),
    sessionsGranted: String(row.sessionsGranted ?? 0),
  };
}

/** Blank is valid and means "no entitlements"; anything else must be a JSON object. */
function grantEntitlementsError(raw: string): string | null {
  const trimmed = raw.trim();
  if (!trimmed) return null;
  let parsed: unknown;
  try {
    parsed = JSON.parse(trimmed);
  } catch (error) {
    return error instanceof Error ? `Invalid JSON — ${error.message}` : 'Invalid JSON.';
  }
  if (parsed === null || typeof parsed !== 'object' || Array.isArray(parsed)) {
    return 'Must be a JSON object, for example {"ai_credits":5}.';
  }
  return null;
}

function intOr(v: string, fallback = 0): number {
  const n = Number(v.trim());
  return Number.isFinite(n) ? Math.max(0, Math.round(n)) : fallback;
}

export interface AddOnCatalogEditorProps {
  canWrite?: boolean;
}

export function AddOnCatalogEditor({ canWrite = true }: AddOnCatalogEditorProps) {
  const [rows, setRows] = useState<AdminAddOnRow[]>([]);
  const [status, setStatus] = useState<'loading' | 'success' | 'error'>('loading');
  const [loadError, setLoadError] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<{ tone: 'success' | 'error'; message: string } | null>(null);
  const [modalOpen, setModalOpen] = useState(false);
  const [form, setForm] = useState<FormState>(emptyForm);
  const [saving, setSaving] = useState(false);
  const [deleteTarget, setDeleteTarget] = useState<AdminAddOnRow | null>(null);
  const [deleteConfirmInput, setDeleteConfirmInput] = useState('');
  const [deleting, setDeleting] = useState(false);
  const [archiveOpen, setArchiveOpen] = useState(false);
  const [historyTarget, setHistoryTarget] = useState<CatalogHistoryTarget | null>(null);

  const load = useCallback(async () => {
    setStatus('loading');
    try {
      const result = (await fetchAdminBillingAddOns()) as unknown as AdminAddOnRow[];
      // AI packages have their own tab — exclude them here.
      const addOns = (Array.isArray(result) ? result : []).filter((r) => (r.addonKind ?? '').toLowerCase() !== 'ai_package');
      setRows(addOns);
      setStatus('success');
      setLoadError(null);
    } catch (error) {
      setLoadError(error instanceof Error ? error.message : 'Failed to load add-ons.');
      setStatus('error');
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  const sortedRows = useMemo(
    () => [...rows].sort((a, b) => (a.displayOrder ?? 0) - (b.displayOrder ?? 0) || a.price - b.price),
    [rows],
  );

  // Edit mode only: a new add-on's code is not known yet, so its fields stay editable.
  const copyManaged = !!form.id && form.packageManaged;

  const grantJsonError = useMemo(() => grantEntitlementsError(form.grantEntitlementsJson), [form.grantEntitlementsJson]);
  const addonKindOptions = useMemo(() => withCurrentOption(ADDON_KIND_OPTIONS, form.addonKind), [form.addonKind]);
  const eligibilityFlagOptions = useMemo(
    () => withCurrentOption(ELIGIBILITY_FLAG_OPTIONS, form.eligibilityFlag),
    [form.eligibilityFlag],
  );

  const setField = useCallback(<K extends keyof FormState>(key: K, value: FormState[K]) => {
    setForm((prev) => ({ ...prev, [key]: value }));
  }, []);

  const openCreate = useCallback(() => { setForm(emptyForm()); setFeedback(null); setModalOpen(true); }, []);
  const openEdit = useCallback((row: AdminAddOnRow) => { setForm(toForm(row)); setFeedback(null); setModalOpen(true); }, []);

  const handleSave = useCallback(async (archiveConfirmed = false) => {
    if (!canWrite) { setFeedback({ tone: 'error', message: 'You have read-only billing access.' }); return; }
    const name = form.name.trim();
    if (!name) { setFeedback({ tone: 'error', message: 'Name is required.' }); return; }
    // parseBillingPrice rejects a blank box: Number('') is 0 and would publish a free add-on.
    const price = parseBillingPrice(form.price);
    if (price === null) { setFeedback({ tone: 'error', message: 'Enter a price of 0 or more, for example 49 or 49.99.' }); return; }

    // Blank means "no strikethrough". The server only clears the stored price when it receives 0
    // (a missing value keeps it), so a blank box is sent as 0.
    let originalPriceGbp = 0;
    if (form.originalPriceGbp.trim()) {
      const parsedOriginalPrice = parseBillingPrice(form.originalPriceGbp);
      if (parsedOriginalPrice === null) {
        setFeedback({ tone: 'error', message: 'Original price must be 0 or more, for example 59 or 59.99, or blank for none.' });
        return;
      }
      originalPriceGbp = parsedOriginalPrice;
    }

    const quantityStep = Number(form.quantityStep.trim());
    if (!Number.isInteger(quantityStep) || quantityStep < 1) {
      setFeedback({ tone: 'error', message: 'Quantity step must be a whole number, 1 or more.' });
      return;
    }
    const compatibleCodes = form.compatiblePlanCodes.split(',').map((c) => c.trim()).filter(Boolean);
    const maxQ = form.maxQuantity.trim() === '' ? null : intOr(form.maxQuantity);
    if (maxQ !== null && maxQ < quantityStep) {
      setFeedback({ tone: 'error', message: 'Max quantity must be at least the quantity step, or blank for unlimited.' });
      return;
    }
    const grantProblem = grantEntitlementsError(form.grantEntitlementsJson);
    if (grantProblem) { setFeedback({ tone: 'error', message: `Grant entitlements JSON: ${grantProblem}` }); return; }

    // Archiving needs a typed confirmation, but only when the stored add-on is not archived already.
    const storedStatus = form.id ? rows.find((row) => row.id === form.id)?.status : undefined;
    if (!archiveConfirmed && needsArchiveConfirmation(form.status, storedStatus)) {
      setArchiveOpen(true);
      return;
    }

    const payload = {
      name,
      description: form.description.trim(),
      price,
      currency: form.currency.trim().toUpperCase() || 'GBP',
      interval: form.interval,
      durationDays: intOr(form.durationDays),
      grantCredits: intOr(form.grantCredits),
      displayOrder: intOr(form.displayOrder),
      isRecurring: form.isRecurring,
      appliesToAllPlans: form.appliesToAllPlans,
      isStackable: form.isStackable,
      quantityStep,
      maxQuantity: maxQ,
      status: form.status,
      compatiblePlanCodesJson: JSON.stringify(compatibleCodes),
      // Blank is sent as an empty object, so clearing the box clears the entitlements on purpose.
      grantEntitlementsJson: form.grantEntitlementsJson.trim() || '{}',
      // A blank kind or flag is left out: the server keeps the stored value when it gets none.
      addonKind: form.addonKind.trim() || undefined,
      // OET 2026 catalog fields.
      originalPriceGbp,
      eligibilityFlag: form.eligibilityFlag.trim() || undefined,
      requiresEligibleParent: form.requiresEligibleParent,
      lettersGranted: intOr(form.lettersGranted),
      sessionsGranted: intOr(form.sessionsGranted),
    };

    setSaving(true);
    setFeedback(null);
    try {
      if (form.id) {
        await updateAdminBillingAddOn(form.id, { code: form.code, ...payload });
      } else {
        await createAdminBillingAddOn({ code: form.code.trim() || undefined, ...payload });
      }
      setModalOpen(false);
      setFeedback({ tone: 'success', message: `Add-on ${form.id ? 'updated' : 'created'}.` });
      await load();
    } catch (error) {
      setFeedback({ tone: 'error', message: error instanceof Error ? error.message : 'Failed to save add-on.' });
    } finally {
      setSaving(false);
    }
  }, [canWrite, form, load, rows]);

  const requestDelete = useCallback((row: AdminAddOnRow) => {
    setDeleteTarget(row);
    setDeleteConfirmInput('');
    setFeedback(null);
  }, []);

  const handleDelete = useCallback(async () => {
    if (!canWrite) { setFeedback({ tone: 'error', message: 'You have read-only billing access.' }); return; }
    if (!deleteTarget) return;
    setDeleting(true);
    setFeedback(null);
    try {
      await deleteAdminBillingAddOn(deleteTarget.id);
      setDeleteTarget(null);
      setDeleteConfirmInput('');
      setFeedback({ tone: 'success', message: `Add-on "${deleteTarget.name}" hard-deleted.` });
      await load();
    } catch (error) {
      const message = error instanceof Error ? error.message : 'Failed to delete add-on.';
      setFeedback({
        tone: 'error',
        message: /in[_ ]use|archive|subscription|quote/i.test(message)
          ? `${message} Use Edit to archive instead (Status = Archived).`
          : message,
      });
    } finally {
      setDeleting(false);
    }
  }, [canWrite, deleteTarget, load]);

  return (
    <div className="space-y-4" data-testid="addon-catalog-editor">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <p className="text-sm text-muted">Add-ons shown on the learner <strong>Credits &amp; Add-ons</strong> tab (review credits, extras). AI packages have their own tab.</p>
        <Button variant="primary" onClick={openCreate} disabled={!canWrite}><Plus className="mr-1 h-4 w-4" /> New add-on</Button>
      </div>

      {!canWrite ? (
        <InlineAlert variant="info" title="Read-only access">Saving changes requires Billing catalog write permission.</InlineAlert>
      ) : null}
      {feedback ? (
        <InlineAlert variant={feedback.tone === 'success' ? 'success' : 'error'} title={feedback.tone === 'success' ? 'Saved' : 'Error'}>{feedback.message}</InlineAlert>
      ) : null}
      {status === 'error' ? (
        <InlineAlert variant="error" title="Couldn’t load add-ons">{loadError ?? 'An unexpected error occurred.'}</InlineAlert>
      ) : null}

      <Card className="overflow-hidden p-0">
        <div className="overflow-x-auto">
          <table className="min-w-full divide-y divide-border text-sm">
            <thead className="bg-admin-bg-subtle">
              <tr className="text-left text-xs font-semibold uppercase tracking-[0.12em] text-muted">
                <th className="px-3 py-3">Name</th>
                <th className="px-3 py-3">Kind</th>
                <th className="px-3 py-3">Price</th>
                <th className="px-3 py-3">Credits</th>
                <th className="px-3 py-3">Status</th>
                <th className="px-3 py-3 sr-only">Actions</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-border bg-surface">
              {status === 'loading' ? (
                <tr><td colSpan={6} className="px-4 py-8 text-center text-muted">Loading…</td></tr>
              ) : sortedRows.length === 0 ? (
                <tr><td colSpan={6} className="px-4 py-8 text-center text-muted">No add-ons yet.</td></tr>
              ) : (
                sortedRows.map((row) => (
                  <tr key={row.id} className="align-middle">
                    <td className="px-3 py-3">
                      <div className="font-semibold text-navy">{row.name}</div>
                      <div className="text-xs text-muted">{row.code}</div>
                      <CatalogVersionMeta versionCount={row.versionCount} activeVersionNumber={row.activeVersionNumber} latestVersionNumber={row.latestVersionNumber} />
                    </td>
                    <td className="px-3 py-3">{row.addonKind || '—'}</td>
                    <td className="px-3 py-3 tabular-nums">{row.currency} {row.price}</td>
                    <td className="px-3 py-3 tabular-nums">{row.grantCredits ?? 0}</td>
                    <td className="px-3 py-3"><Badge variant={(row.status ?? 'active').toLowerCase() === 'active' ? 'success' : 'default'}>{(row.status ?? 'active').toLowerCase()}</Badge></td>
                    <td className="px-3 py-3 text-right">
                      <div className="flex justify-end gap-2">
                        <Button
                          variant="secondary"
                          size="sm"
                          onClick={() => setHistoryTarget({ kind: 'add_on', id: row.id, name: row.name, code: row.code })}
                          aria-label={`View version history for ${row.name}`}
                        >
                          <HistoryIcon className="h-4 w-4" /> History
                        </Button>
                        <Button variant="secondary" size="sm" onClick={() => openEdit(row)}>Edit</Button>
                        <Button
                          variant="destructive"
                          size="sm"
                          onClick={() => requestDelete(row)}
                          disabled={!canWrite}
                          aria-label={`Hard delete add-on ${row.name}`}
                        >
                          <Trash2 className="h-4 w-4" /> Delete
                        </Button>
                      </div>
                    </td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      </Card>

      <Modal open={modalOpen} onClose={() => setModalOpen(false)} title={form.id ? 'Edit add-on' : 'New add-on'} size="lg">
        <div className="space-y-5">
          {feedback && feedback.tone === 'error' ? <InlineAlert variant="error" title="Error">{feedback.message}</InlineAlert> : null}

          <div className="grid gap-4 sm:grid-cols-2">
            <Input
              label="Name"
              value={form.name}
              onChange={(e) => setField('name', e.target.value)}
              placeholder="3 Review Credits"
              readOnly={copyManaged}
              className={copyManaged ? READ_ONLY_FIELD_CLASS : undefined}
              hint={copyManaged ? MANAGED_COPY_HINT : undefined}
            />
            <Input label="Code" value={form.code} onChange={(e) => setField('code', e.target.value)} disabled={!!form.id} hint={form.id ? 'Immutable after creation.' : 'Leave blank to auto-generate.'} />
          </div>
          <Textarea
            label="Description"
            value={form.description}
            onChange={(e) => setField('description', e.target.value)}
            placeholder="Pack of 3 tutor review credits."
            readOnly={copyManaged}
            className={copyManaged ? READ_ONLY_FIELD_CLASS : undefined}
            hint={copyManaged ? MANAGED_COPY_HINT : undefined}
          />
          {copyManaged ? (
            <p className="text-xs leading-5 text-muted" data-testid="addon-package-managed-note">
              The learner-facing name and description are derived from the package record.{' '}
              <Link
                href={`/admin/billing/pricing?tab=packages&code=${encodeURIComponent(form.code)}`}
                className="font-medium text-primary hover:underline"
              >
                Edit them in Subscriptions &amp; Packages
              </Link>
              . Price, currency, interval and status stay editable here.
            </p>
          ) : null}

          <div className="grid gap-4 sm:grid-cols-3">
            <Input label="Price" inputMode="decimal" value={form.price} onChange={(e) => setField('price', e.target.value)} />
            <Input label="Currency" value={form.currency} maxLength={3} onChange={(e) => setField('currency', e.target.value.toUpperCase())} className="uppercase" />
            <Select label="Interval" value={form.interval} onChange={(e) => setField('interval', e.target.value)} options={INTERVAL_OPTIONS} />
            <Input
              label="Grant credits"
              inputMode="numeric"
              value={form.grantCredits}
              onChange={(e) => setField('grantCredits', e.target.value)}
              hint="Review credits per purchase (the legacy AI-credit counter if the entitlement JSON has ai_credits). Not AI Writing/Speaking credits - those come only from AI packages."
            />
            <Input label="Duration (days)" inputMode="numeric" value={form.durationDays} onChange={(e) => setField('durationDays', e.target.value)} hint="0 = no expiry" />
            <Select label="Add-on kind" value={form.addonKind} onChange={(e) => setField('addonKind', e.target.value)} options={addonKindOptions} hint="Blank keeps the stored kind." />
            <Input label="Display order" inputMode="numeric" value={form.displayOrder} onChange={(e) => setField('displayOrder', e.target.value)} />
            <Input label="Quantity step" inputMode="numeric" value={form.quantityStep} onChange={(e) => setField('quantityStep', e.target.value)} hint="Whole number, 1 or more." />
            <Input label="Max quantity" inputMode="numeric" value={form.maxQuantity} onChange={(e) => setField('maxQuantity', e.target.value)} hint="Blank = unlimited. At least the quantity step." />
            <Select label="Status" value={form.status} onChange={(e) => setField('status', e.target.value)} options={STATUS_OPTIONS} />
          </div>

          <div className="grid gap-3 sm:grid-cols-3">
            <Checkbox label="Recurring" checked={form.isRecurring} onChange={(e) => setField('isRecurring', e.target.checked)} />
            <Checkbox label="Applies to all plans" checked={form.appliesToAllPlans} onChange={(e) => setField('appliesToAllPlans', e.target.checked)} />
            <Checkbox label="Stackable" checked={form.isStackable} onChange={(e) => setField('isStackable', e.target.checked)} />
          </div>

          {!form.appliesToAllPlans ? (
            <Input label="Compatible plan codes (comma-separated)" value={form.compatiblePlanCodes} onChange={(e) => setField('compatiblePlanCodes', e.target.value)} placeholder="premium-monthly, premium-yearly" />
          ) : null}

          <Textarea
            label="Grant entitlements JSON"
            value={form.grantEntitlementsJson}
            onChange={(e) => setField('grantEntitlementsJson', e.target.value)}
            rows={4}
            spellCheck={false}
            className="font-mono text-xs"
            error={grantJsonError ?? undefined}
            hint="Advanced. What a purchase grants, as a JSON object. Blank saves an empty object."
          />

          <div className="rounded-2xl border border-border bg-background-light/50 p-4">
            <p className="mb-1 text-sm font-semibold text-navy">OET 2026 catalog</p>
            <p className="mb-3 text-xs text-muted">
              The “was £X” strikethrough, parent-eligibility enforcement, and per-purchase entitlement increments.
            </p>
            <div className="grid gap-4 sm:grid-cols-3">
              <Input
                label="Original price £ (was)"
                inputMode="decimal"
                value={form.originalPriceGbp}
                onChange={(e) => setField('originalPriceGbp', e.target.value)}
                hint="Blank removes the strikethrough."
              />
              <Select
                label="Eligibility flag (parent must have)"
                value={form.eligibilityFlag}
                onChange={(e) => setField('eligibilityFlag', e.target.value)}
                options={eligibilityFlagOptions}
                hint="The server keeps the stored flag when this is None."
              />
              <div className="flex items-end pb-1">
                <Checkbox
                  label="Requires eligible parent enrolment"
                  checked={form.requiresEligibleParent}
                  onChange={(e) => setField('requiresEligibleParent', e.target.checked)}
                />
              </div>
            </div>
            <div className="mt-4 grid gap-4 sm:grid-cols-2">
              <Input
                label="Letters granted per purchase"
                inputMode="numeric"
                value={form.lettersGranted}
                onChange={(e) => setField('lettersGranted', e.target.value)}
                hint="Adds to the learner's tutor writing review counter. Not AI Writing credits."
              />
              <Input
                label="Sessions granted per purchase"
                inputMode="numeric"
                value={form.sessionsGranted}
                onChange={(e) => setField('sessionsGranted', e.target.value)}
                hint="Adds to the learner's live speaking session counter. Not AI Speaking credits."
              />
            </div>
          </div>

          <div className="flex items-center justify-end gap-3 pt-2">
            <Button variant="secondary" onClick={() => setModalOpen(false)} disabled={saving}>Cancel</Button>
            <Button variant="primary" onClick={() => { void handleSave(); }} disabled={!canWrite || saving}>{saving ? 'Saving…' : form.id ? 'Save add-on' : 'Create add-on'}</Button>
          </div>
        </div>
      </Modal>

      <BillingArchiveDialog
        open={archiveOpen}
        entity="add-on"
        loading={saving}
        onConfirm={() => { setArchiveOpen(false); void handleSave(true); }}
        onCancel={() => setArchiveOpen(false)}
      />

      <CatalogVersionHistoryDrawer target={historyTarget} onClose={() => setHistoryTarget(null)} />

      <BillingConfirmDialog
        open={deleteTarget !== null}
        title="Hard-delete this add-on?"
        description={
          deleteTarget
            ? `Permanently removes "${deleteTarget.name}" (${deleteTarget.code}): the add-on row, all its version history, and the linked content package. This cannot be undone. If the add-on has any historical subscription items or quotes, the server will refuse and ask you to archive instead.`
            : ''
        }
        confirmPhrase={deleteTarget?.code ?? ''}
        confirmInput={deleteConfirmInput}
        onConfirmInputChange={setDeleteConfirmInput}
        confirmLabel="Permanently delete"
        variant="danger"
        loading={deleting}
        onConfirm={() => { void handleDelete(); }}
        onCancel={() => {
          setDeleteTarget(null);
          setDeleteConfirmInput('');
        }}
      />
    </div>
  );
}
