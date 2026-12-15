'use client';

import { useCallback, useMemo, useState } from 'react';
import { Plus } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { Input, Select, Textarea, Checkbox } from '@/components/ui/form-controls';
import { InlineAlert } from '@/components/ui/alert';
import { Modal } from '@/components/ui/modal';
import { TabPanel, Tabs, type Tab } from '@/components/ui/tabs';
import { BillingArchiveDialog, needsArchiveConfirmation } from './confirm-dialog';
import {
  CatalogVersionHistoryDrawer,
  CatalogVersionMeta,
  type CatalogHistoryTarget,
} from './catalog-version-history-drawer';
import {
  AddOnHardDeleteDialog,
  AddOnIdentityFields,
  AddOnRowActions,
  AddOnStatusBadge,
  BlockHeading,
  CatalogStatusTiles,
  ORIGINAL_PRICE_ERROR,
  READ_ONLY_BILLING_MESSAGE,
  intOr,
  parseJsonObject,
  parseOriginalPriceGbp,
  sortByDisplayOrder,
  useAddOnHardDelete,
  useAddOnRows,
  validateNameAndPrice,
  withCurrentOption,
  type AddOnDeleteTarget,
  type AddOnIdentityCopy,
  type AdminAddOnBaseRow,
  type CatalogFeedback,
} from './catalog-editor-shared';
import { resolveWebsitePackageByCode } from '@/lib/catalog-website-packages';
import type { PackagePlacement } from '@/lib/catalog-presentation';
import { PlacementPicker } from './placement-picker';
import { createAdminBillingAddOn, updateAdminBillingAddOn } from '@/lib/api';

interface AdminAddOnRow extends AdminAddOnBaseRow {
  interval?: string;
  grantCredits?: number;
  isRecurring?: boolean;
  appliesToAllPlans?: boolean;
  isStackable?: boolean;
  quantityStep?: number;
  maxQuantity?: number | null;
  compatiblePlanCodes?: string[];
  // OET 2026 catalog fields.
  originalPriceGbp?: number | null;
  eligibilityFlag?: string | null;
  requiresEligibleParent?: boolean;
  lettersGranted?: number;
  sessionsGranted?: number;
}

const IDENTITY_COPY: AddOnIdentityCopy = {
  namePlaceholder: '3 Review Credits',
  descriptionPlaceholder: 'Pack of 3 tutor review credits.',
  codeHintOnCreate: 'Leave blank to auto-generate.',
  codeHintOnEdit: 'Immutable after creation.',
  managedNoteTestId: 'addon-package-managed-note',
  managedNoteTail: 'Price, currency, interval and status stay editable here.',
};

// Local tabs of the add-on modal. All form state stays in AddOnCatalogEditor; a tab only decides what is shown.
const ADDON_TABS: Tab[] = [
  { id: 'addon-basics', label: 'Basics' },
  { id: 'addon-grants', label: 'Grants' },
  { id: 'addon-catalog', label: 'OET 2026' },
];

const describeDelete = (row: AddOnDeleteTarget) =>
  `Permanently removes "${row.name}" (${row.code}): the add-on row, all its version history, and the linked content package. This cannot be undone. If the add-on has any historical subscription items or quotes, the server will refuse and ask you to archive instead.`;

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
  // Create only: where the new add-on appears on the storefront (a live display setting; edited later in Storefront > Placement).
  placements: PackagePlacement[];
}

function emptyForm(): FormState {
  return {
    id: null, code: '', name: '', description: '', price: '', currency: 'GBP',
    interval: 'one_time', durationDays: '0', grantCredits: '0', displayOrder: '0',
    isRecurring: false, appliesToAllPlans: true, isStackable: true, maxQuantity: '',
    status: 'active', addonKind: 'review_credits', compatiblePlanCodes: '', packageManaged: false,
    grantEntitlementsJson: '{}', quantityStep: '1',
    originalPriceGbp: '', eligibilityFlag: '', requiresEligibleParent: false,
    lettersGranted: '0', sessionsGranted: '0', placements: [],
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
    placements: [],
  };
}

/** Blank is valid and means "no entitlements"; anything else must be a JSON object. */
function grantEntitlementsError(raw: string): string | null {
  return parseJsonObject(raw, 'for example {"ai_credits":5}').error;
}

export interface AddOnCatalogEditorProps {
  canWrite?: boolean;
}

export function AddOnCatalogEditor({ canWrite = true }: AddOnCatalogEditorProps) {
  // AI packages have their own tab, so the hook leaves them out here.
  const { rows, status, loadError, load } = useAddOnRows<AdminAddOnRow>({ aiPackages: false, failureMessage: 'Failed to load add-ons.' });
  const [feedback, setFeedback] = useState<CatalogFeedback | null>(null);
  const [modalOpen, setModalOpen] = useState(false);
  const [addOnTab, setAddOnTab] = useState('addon-basics');
  const [form, setForm] = useState<FormState>(emptyForm);
  const [saving, setSaving] = useState(false);
  const deletion = useAddOnHardDelete({ canWrite, label: 'add-on', reload: load, setFeedback });
  const [archiveOpen, setArchiveOpen] = useState(false);
  const [historyTarget, setHistoryTarget] = useState<CatalogHistoryTarget | null>(null);

  const sortedRows = useMemo(() => sortByDisplayOrder(rows), [rows]);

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

  const openCreate = useCallback(() => { setForm(emptyForm()); setAddOnTab('addon-basics'); setFeedback(null); setModalOpen(true); }, []);
  const openEdit = useCallback((row: AdminAddOnRow) => { setForm(toForm(row)); setAddOnTab('addon-basics'); setFeedback(null); setModalOpen(true); }, []);

  const handleSave = useCallback(async (archiveConfirmed = false) => {
    if (!canWrite) { setFeedback({ tone: 'error', message: READ_ONLY_BILLING_MESSAGE }); return; }
    // A validation error opens the tab that holds the field, so it is never hidden behind another tab.
    const fail = (tab: string, message: string) => { setAddOnTab(tab); setFeedback({ tone: 'error', message }); };
    const basics = validateNameAndPrice(form.name, form.price);
    if (!basics.ok) { fail('addon-basics', basics.message); return; }
    const { name, price } = basics;

    // Blank means "no strikethrough" and is sent as 0 (see parseOriginalPriceGbp).
    const originalPriceGbp = parseOriginalPriceGbp(form.originalPriceGbp);
    if (originalPriceGbp === null) { fail('addon-catalog', ORIGINAL_PRICE_ERROR); return; }

    const quantityStep = Number(form.quantityStep.trim());
    if (!Number.isInteger(quantityStep) || quantityStep < 1) {
      fail('addon-grants', 'Quantity step must be a whole number, 1 or more.');
      return;
    }
    const compatibleCodes = form.compatiblePlanCodes.split(',').map((c) => c.trim()).filter(Boolean);
    const maxQ = form.maxQuantity.trim() === '' ? null : intOr(form.maxQuantity);
    if (maxQ !== null && maxQ < quantityStep) {
      fail('addon-grants', 'Max quantity must be at least the quantity step, or blank for unlimited.');
      return;
    }
    const grantProblem = grantEntitlementsError(form.grantEntitlementsJson);
    if (grantProblem) { fail('addon-grants', `Grant entitlements JSON: ${grantProblem}`); return; }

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
        await createAdminBillingAddOn({ code: form.code.trim() || undefined, ...payload, placements: form.placements });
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

  return (
    <div className="space-y-4" data-testid="addon-catalog-editor">
      <div className="flex justify-end">
        <Button variant="primary" onClick={openCreate} disabled={!canWrite}><Plus className="mr-1 h-4 w-4" /> New add-on</Button>
      </div>

      {!canWrite ? (
        <InlineAlert variant="info" title="Read-only access">Saving needs Billing catalog write permission.</InlineAlert>
      ) : null}
      {feedback ? (
        <InlineAlert variant={feedback.tone === 'success' ? 'success' : 'error'} title={feedback.tone === 'success' ? 'Saved' : 'Error'}>{feedback.message}</InlineAlert>
      ) : null}
      {status === 'error' ? (
        <InlineAlert variant="error" title="Couldn’t load add-ons">{loadError ?? 'An unexpected error occurred.'}</InlineAlert>
      ) : null}

      <CatalogStatusTiles rows={rows} label="Add-ons" />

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
                    <td className="px-3 py-3">{row.addonKind || 'Not set'}</td>
                    <td className="px-3 py-3 tabular-nums">{row.currency} {row.price}</td>
                    <td className="px-3 py-3 tabular-nums">{row.grantCredits ?? 0}</td>
                    <td className="px-3 py-3"><AddOnStatusBadge status={row.status} /></td>
                    <AddOnRowActions
                      row={row}
                      label="add-on"
                      canWrite={canWrite}
                      onHistory={setHistoryTarget}
                      onEdit={() => openEdit(row)}
                      onDelete={() => deletion.requestDelete(row)}
                    />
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

          <Tabs tabs={ADDON_TABS} activeTab={addOnTab} onChange={setAddOnTab} ariaLabel="Add-on sections" />

          <TabPanel id="addon-basics" activeTab={addOnTab} className="space-y-5">
            <AddOnIdentityFields
              form={form}
              copyManaged={copyManaged}
              copy={IDENTITY_COPY}
              onFieldChange={(field, value) => setField(field, value)}
            />

            <div className="grid gap-4 sm:grid-cols-3">
              <Input label="Price" inputMode="decimal" value={form.price} onChange={(e) => setField('price', e.target.value)} />
              <Input label="Currency" value={form.currency} maxLength={3} onChange={(e) => setField('currency', e.target.value.toUpperCase())} className="uppercase" />
              <Select label="Interval" value={form.interval} onChange={(e) => setField('interval', e.target.value)} options={INTERVAL_OPTIONS} />
              <Input label="Duration (days)" inputMode="numeric" value={form.durationDays} onChange={(e) => setField('durationDays', e.target.value)} hint="0 = no expiry" />
              <Input label="Display order" inputMode="numeric" value={form.displayOrder} onChange={(e) => setField('displayOrder', e.target.value)} />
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

            {form.id ? null : (
              <PlacementPicker value={form.placements} onChange={(next) => setField('placements', next)} disabled={saving || !canWrite} />
            )}
          </TabPanel>

          <TabPanel id="addon-grants" activeTab={addOnTab} className="space-y-5">
            <div>
              <BlockHeading
                title="Granted per purchase"
                tip="Grant credits are review credits (the legacy AI-credit counter when the entitlement JSON has ai_credits). AI Writing/Speaking credits come only from AI packages."
              />
              <div className="grid gap-4 sm:grid-cols-2">
                <Input
                  label="Grant credits"
                  inputMode="numeric"
                  value={form.grantCredits}
                  onChange={(e) => setField('grantCredits', e.target.value)}
                  hint="Review credits per purchase."
                />
                <Select label="Add-on kind" value={form.addonKind} onChange={(e) => setField('addonKind', e.target.value)} options={addonKindOptions} hint="Blank keeps the stored kind." />
                <Input label="Quantity step" inputMode="numeric" value={form.quantityStep} onChange={(e) => setField('quantityStep', e.target.value)} hint="Whole number, 1 or more." />
                <Input label="Max quantity" inputMode="numeric" value={form.maxQuantity} onChange={(e) => setField('maxQuantity', e.target.value)} hint="Blank = unlimited. At least the quantity step." />
              </div>
            </div>

            <Textarea
              label="Grant entitlements JSON"
              value={form.grantEntitlementsJson}
              onChange={(e) => setField('grantEntitlementsJson', e.target.value)}
              rows={4}
              spellCheck={false}
              className="font-mono text-xs"
              error={grantJsonError ?? undefined}
              hint="Advanced. JSON object; blank saves an empty object."
            />
          </TabPanel>

          <TabPanel id="addon-catalog" activeTab={addOnTab} className="space-y-4">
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
            <div className="grid gap-4 sm:grid-cols-2">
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
          </TabPanel>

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

      <AddOnHardDeleteDialog deletion={deletion} title="Hard-delete this add-on?" describe={describeDelete} />
    </div>
  );
}
