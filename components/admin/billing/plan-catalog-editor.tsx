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
import { TabPanel, Tabs, type Tab } from '@/components/ui/tabs';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { ContentScopePanel } from '@/components/domain/ContentScopePanel';
import { BillingArchiveDialog, BillingConfirmDialog, needsArchiveConfirmation } from './confirm-dialog';
import {
  CatalogVersionHistoryDrawer,
  CatalogVersionMeta,
  type CatalogHistoryTarget,
} from './catalog-version-history-drawer';
import { isUltimatePackageCode, resolveWebsitePackageByCode } from '@/lib/catalog-website-packages';
import type { PackagePlacement } from '@/lib/catalog-presentation';
import { PlacementPicker } from './placement-picker';
import {
  createAdminBillingPlan,
  deleteAdminBillingPlan,
  updateAdminBillingPlan,
  fetchAdminBillingPlans,
} from '@/lib/api';
import {
  BlockHeading,
  CatalogStatusTiles,
  MANAGED_COPY_HINT,
  ORIGINAL_PRICE_ERROR,
  READ_ONLY_BILLING_MESSAGE,
  READ_ONLY_FIELD_CLASS,
  intOr,
  parseJsonObject,
  parseOriginalPriceGbp,
  sortByDisplayOrder,
  validateNameAndPrice,
  withCurrentOption,
} from './catalog-editor-shared';
import {
  fetchProfessionCatalog,
  professionCatalogOptions,
  PROFESSION_CATALOG_FALLBACK,
  type ProfessionCatalogEntry,
} from '@/lib/api/professions';
import {
  PlanVideoOverrides,
  EMPTY_PLAN_VIDEO_OVERRIDES,
  type PlanVideoOverridesValue,
} from './plan-video-overrides';

interface AdminPlanRow {
  id: string;
  code: string;
  name: string;
  description?: string;
  price: number;
  currency: string;
  interval?: string;
  durationMonths?: number;
  includedCredits?: number;
  bundledAiCredits?: number;
  trialDays?: number;
  displayOrder?: number;
  isVisible?: boolean;
  isRenewable?: boolean;
  status?: string;
  activeSubscribers?: number;
  includedSubtests?: string[];
  dashboardModules?: string[];
  profession?: string;
  accessDurationDays?: number;
  deliveryMethod?: string;
  telegramInviteUrl?: string | null;
  deliveryInstructions?: string | null;
  contentOverridesJson?: string | null;
  entitlements?: Record<string, unknown> | null;
  // The server rewrites this on every save (a missing value resets it to one_per_lifetime),
  // so it is read here and sent back unchanged.
  diagnosticMockEntitlement?: string | null;
  // OET 2026 catalog fields.
  originalPriceGbp?: number | null;
  productCategory?: string | null;
  writingAddonsEnabled?: boolean;
  speakingAddonsEnabled?: boolean;
  speakingPracticeAccessEnabled?: boolean;
  tutorBookDiscountEnabled?: boolean;
  bundledWritingAssessments?: number;
  bundledSpeakingSessions?: number;
  bundledTutorBook?: boolean;
  bundledBasicEnglish?: boolean;
  isDraft?: boolean;
  extensionAllowed?: boolean;
  recallUpdatesEnabled?: boolean;
  // Website practice counts (Full Course / Crash bundles): numbers of assessments / exams, not credits.
  websiteWritingAssessments?: number;
  websiteSpeakingCards?: number;
  websiteListeningExams?: number;
  websiteReadingExams?: number;
  // Catalog version metadata.
  versionCount?: number;
  activeVersionNumber?: number | null;
  latestVersionNumber?: number | null;
  // Server flag: Name/Description are owned by the Packages tab.
  packageManaged?: boolean;
}

// Local tabs of the plan modal. All form state stays in PlanCatalogEditor; a tab only decides what is shown.
const PLAN_TABS: Tab[] = [
  { id: 'plan-basics', label: 'Basics' },
  { id: 'plan-access', label: 'Access' },
  { id: 'plan-delivery', label: 'Delivery' },
  { id: 'plan-overrides', label: 'Overrides' },
  { id: 'plan-catalog', label: 'OET 2026' },
];

const SUBTESTS = ['listening', 'reading', 'writing', 'speaking'] as const;
const NO_PLATFORM_ACCESS = 'none';

// Mirrors backend DeliveryMethods (Domain/Enums.cs). Anything but automatic_web parks the
// buyer's subscription at Pending + FulfilmentStatus=pending_manual until an admin marks it
// fulfilled — so switching a live plan away from automatic_web stops new orders self-activating.
const DELIVERY_METHOD_OPTIONS = [
  { value: 'automatic_web', label: 'Automatic Web Access' },
  { value: 'manual_web', label: 'Manual Web Access' },
  { value: 'whatsapp', label: 'WhatsApp Access' },
  { value: 'manual_material', label: 'Manual Material Delivery' },
];
const MANUAL_DELIVERY_METHODS = ['manual_web', 'whatsapp', 'telegram', 'manual_material'];
const DEFAULT_WHATSAPP_ACCESS_URL = 'https://wa.me/447961725989';
const DEFAULT_ACCESS_DURATION_DAYS = 180;
const MATERIAL_OVERRIDES_PLACEHOLDER = '{\n  "include": [],\n  "exclude": []\n}';

// 'all' is a billing-only pseudo-profession (every discipline tab); the rest come from the
// canonical SignupProfessionCatalog so this list can never drift from registration again.
const ALL_PROFESSIONS_OPTION = { value: 'all', label: 'All disciplines' };

function professionOptionsFor(catalog: ProfessionCatalogEntry[], current: string) {
  const options = [ALL_PROFESSIONS_OPTION, ...professionCatalogOptions(catalog)];
  // Keep an unknown stored value selectable, so opening a legacy plan and pressing Save
  // never silently reallocates it to "All disciplines".
  if (current && !options.some((option) => option.value === current)) {
    options.push({ value: current, label: `${current} — not in catalog` });
  }
  return options;
}

// Admin-togglable "student subscription modules". Keys are the canonical PascalCase strings stored
// in DashboardModulesJson (see backend ModuleKeys / hooks/use-enabled-modules MODULE_KEYS). Toggling
// these now gates BOTH the learner nav/tiles and real backend access.
const MODULE_TOGGLES = [
  { key: 'Recalls', label: 'Recalls' },
  { key: 'MaterialsLibrary', label: 'Materials' },
  { key: 'VideoLibrary', label: 'Videos' },
] as const;
const RECALLS_PLAN_CODES = new Set([
  'full-condensed-medicine',
  'full-condensed-medicine-tbook',
  'full-nursing',
  'full-nursing-assessment',
  'full-nursing-premium',
  'full-nursing-g9',
  'full-pharmacy',
  'full-physiotherapy',
  'full-allied-health',
  'crash-course',
  'crash-3letters',
  'crash-5letters',
  'listening-recalls',
  // TutorBook includes 6 months of website Listening Recalls (ads funnel, 1 Dec 2026).
  'tutor-book',
  // Full Course and Crash Course bundles (28 Oct 2026). Keep equal to backend PlanModulePolicy.RecallPlanCodes.
  'full-practice-medicine',
  'full-tutorbook-medicine',
  'full-practice-nursing',
  'full-tutorbook-nursing',
  'full-practice-pharmacy',
  'full-tutorbook-pharmacy',
  'full-practice-physiotherapy',
  'full-tutorbook-physiotherapy',
  'full-practice-allied-health',
  'full-tutorbook-allied-health',
  'crash-essential',
  'crash-letters',
  'crash-complete',
]);
// Mirrors backend PlanModulePolicy.AllowsRecalls: the Ultimate OET Course family carries Recalls (TutorBook of Recalls).
const allowsRecalls = (code: string) => RECALLS_PLAN_CODES.has(code) || isUltimatePackageCode(code);
const MODULE_STATUS_OPTIONS = [
  { value: 'enabled', label: 'Enabled' },
  { value: 'disabled', label: 'Disabled' },
];
// New plans start fail-closed. Modules are enabled deliberately from the approved
// product matrix; mock access is never granted by a plan and is sold separately.
const DEFAULT_NEW_PLAN_MODULES: string[] = [];

function planHasModule(modules: string[], key: string): boolean {
  return modules.some((m) => m.toLowerCase() === key.toLowerCase());
}
const INTERVAL_OPTIONS = [
  { value: 'month', label: 'Monthly' },
  { value: 'year', label: 'Yearly' },
  { value: 'one_time', label: 'One-time' },
];
const STATUS_OPTIONS = [
  { value: 'active', label: 'Active (visible)' },
  { value: 'inactive', label: 'Inactive' },
  { value: 'draft', label: 'Draft' },
  { value: 'archived', label: 'Archived' },
  { value: 'legacy', label: 'Legacy' },
];

// Mirrors the backend DiagnosticMockEntitlementValues.
const DEFAULT_DIAGNOSTIC_MOCK = 'one_per_lifetime';
const DIAGNOSTIC_MOCK_OPTIONS = [
  { value: 'one_per_lifetime', label: 'One per lifetime' },
  { value: 'one_per_renewal_period', label: 'One per renewal period' },
  { value: 'unlimited', label: 'Unlimited' },
  { value: 'paid_per_use', label: 'Paid per use' },
  { value: 'disabled', label: 'Disabled' },
];

const PRODUCT_CATEGORY_OPTIONS = [
  { value: '', label: 'Not set' },
  { value: 'full_course', label: 'Full course' },
  { value: 'full_course_bundle', label: 'Full course bundle' },
  { value: 'crash_course', label: 'Crash course' },
  { value: 'crash_course_bundle', label: 'Crash course bundle' },
  { value: 'writing_crash', label: 'Writing crash course' },
  { value: 'writing_crash_bundle', label: 'Writing crash bundle' },
  { value: 'speaking_crash', label: 'Speaking crash course' },
  { value: 'speaking_session', label: 'Speaking session' },
  { value: 'combo_double', label: 'Combo: Double Special' },
  { value: 'combo_mega', label: 'Combo: Mega Special' },
  { value: 'foundation', label: 'Foundation' },
  { value: 'book', label: 'Book' },
];

interface FormState {
  id: string | null;
  code: string;
  name: string;
  description: string;
  price: string;
  currency: string;
  interval: string;
  durationMonths: string;
  includedCredits: string;
  bundledAiCredits: string;
  trialDays: string;
  displayOrder: string;
  isVisible: boolean;
  isRenewable: boolean;
  status: string;
  subtests: string[];
  modules: string[];
  profession: string;
  accessDurationDays: string;
  deliveryMethod: string;
  telegramInviteUrl: string;
  deliveryInstructions: string;
  videoOverrides: PlanVideoOverridesValue;
  materialOverridesJson: string;
  invoiceDownloads: boolean;
  // The stored entitlements as editable JSON, WITHOUT invoiceDownloadsAvailable (the checkbox owns
  // that key and handleSave merges it back), so unknown keys survive a save.
  entitlementsJson: string;
  diagnosticMockEntitlement: string;
  // OET 2026 catalog fields.
  originalPriceGbp: string;
  productCategory: string;
  writingAddonsEnabled: boolean;
  speakingAddonsEnabled: boolean;
  speakingPracticeAccessEnabled: boolean;
  tutorBookDiscountEnabled: boolean;
  bundledWritingAssessments: string;
  bundledSpeakingSessions: string;
  bundledTutorBook: boolean;
  bundledBasicEnglish: boolean;
  isDraft: boolean;
  extensionAllowed: boolean;
  recallUpdatesEnabled: boolean;
  websiteWritingAssessments: string;
  websiteSpeakingCards: string;
  websiteListeningExams: string;
  websiteReadingExams: string;
  // Edit mode only: Name/Description are derived from the Packages tab and read-only here.
  packageManaged: boolean;
  // Create only: where the new package appears on the storefront (a live display setting; edited later in Storefront > Placement).
  placements: PackagePlacement[];
}

function emptyForm(): FormState {
  return {
    id: null, code: '', name: '', description: '', price: '', currency: 'GBP',
    interval: 'month', durationMonths: '1', includedCredits: '0', bundledAiCredits: '0', trialDays: '0',
    displayOrder: '0', isVisible: true, isRenewable: true, status: 'active',
    subtests: [], modules: [...DEFAULT_NEW_PLAN_MODULES], profession: 'all',
    accessDurationDays: String(DEFAULT_ACCESS_DURATION_DAYS), deliveryMethod: 'automatic_web',
    telegramInviteUrl: '', deliveryInstructions: '',
    videoOverrides: { ...EMPTY_PLAN_VIDEO_OVERRIDES }, materialOverridesJson: '',
    invoiceDownloads: false, entitlementsJson: '{}', packageManaged: false,
    diagnosticMockEntitlement: DEFAULT_DIAGNOSTIC_MOCK,
    originalPriceGbp: '', productCategory: '',
    writingAddonsEnabled: false, speakingAddonsEnabled: false,
    speakingPracticeAccessEnabled: true, tutorBookDiscountEnabled: false,
    bundledWritingAssessments: '0', bundledSpeakingSessions: '0',
    bundledTutorBook: false, bundledBasicEnglish: false,
    isDraft: false, extensionAllowed: true, recallUpdatesEnabled: false,
    websiteWritingAssessments: '0', websiteSpeakingCards: '0',
    websiteListeningExams: '0', websiteReadingExams: '0',
    placements: [],
  };
}

function toForm(row: AdminPlanRow): FormState {
  const ent = (row.entitlements ?? {}) as Record<string, unknown>;
  const editableEntitlements = Object.fromEntries(
    Object.entries(ent).filter(([key]) => key !== 'invoiceDownloadsAvailable'),
  );
  const { videoOverrides, materialOverridesJson } = parseContentOverrides(row.contentOverridesJson);
  return {
    id: row.id,
    code: row.code ?? '',
    name: row.name ?? '',
    description: row.description ?? '',
    price: row.price != null ? String(row.price) : '',
    currency: row.currency || 'GBP',
    interval: row.interval || 'month',
    durationMonths: row.durationMonths != null ? String(row.durationMonths) : '1',
    includedCredits: row.includedCredits != null ? String(row.includedCredits) : '0',
    bundledAiCredits: row.bundledAiCredits != null ? String(row.bundledAiCredits) : '0',
    trialDays: row.trialDays != null ? String(row.trialDays) : '0',
    displayOrder: row.displayOrder != null ? String(row.displayOrder) : '0',
    isVisible: row.isVisible ?? true,
    isRenewable: row.isRenewable ?? true,
    status: (row.status || 'active').toLowerCase(),
    subtests: Array.isArray(row.includedSubtests) ? row.includedSubtests : [],
    modules: Array.isArray(row.dashboardModules) ? row.dashboardModules : [],
    profession: (row.profession && row.profession.trim()) || 'all',
    accessDurationDays: String(row.accessDurationDays ?? DEFAULT_ACCESS_DURATION_DAYS),
    deliveryMethod: row.deliveryMethod?.trim() === 'telegram'
      ? 'whatsapp'
      : (row.deliveryMethod && row.deliveryMethod.trim()) || 'automatic_web',
    telegramInviteUrl: row.telegramInviteUrl ?? '',
    deliveryInstructions: row.deliveryInstructions ?? '',
    videoOverrides,
    materialOverridesJson,
    invoiceDownloads: ent.invoiceDownloadsAvailable === true,
    entitlementsJson: JSON.stringify(editableEntitlements, null, 2),
    packageManaged: row.packageManaged === true
      || (!!row.code && resolveWebsitePackageByCode(row.code) !== undefined),
    diagnosticMockEntitlement: (row.diagnosticMockEntitlement && row.diagnosticMockEntitlement.trim()) || DEFAULT_DIAGNOSTIC_MOCK,
    originalPriceGbp: row.originalPriceGbp == null ? '' : String(row.originalPriceGbp),
    productCategory: row.productCategory ?? '',
    writingAddonsEnabled: row.writingAddonsEnabled ?? false,
    speakingAddonsEnabled: row.speakingAddonsEnabled ?? false,
    speakingPracticeAccessEnabled: row.speakingPracticeAccessEnabled ?? true,
    tutorBookDiscountEnabled: row.tutorBookDiscountEnabled ?? false,
    bundledWritingAssessments: String(row.bundledWritingAssessments ?? 0),
    bundledSpeakingSessions: String(row.bundledSpeakingSessions ?? 0),
    bundledTutorBook: row.bundledTutorBook ?? false,
    bundledBasicEnglish: row.bundledBasicEnglish ?? false,
    isDraft: row.isDraft ?? false,
    extensionAllowed: row.extensionAllowed ?? true,
    recallUpdatesEnabled: row.recallUpdatesEnabled ?? false,
    websiteWritingAssessments: String(row.websiteWritingAssessments ?? 0),
    websiteSpeakingCards: String(row.websiteSpeakingCards ?? 0),
    websiteListeningExams: String(row.websiteListeningExams ?? 0),
    websiteReadingExams: String(row.websiteReadingExams ?? 0),
    placements: [],
  };
}

/**
 * Splits the stored ContentOverridesJson blob (shape: {videos:{include,exclude},
 * materialFolders:{include,exclude}}) into the video picker's structured arrays and a raw
 * textarea string for the materialFolders node only. Unparseable stored JSON is dumped into the
 * material textarea verbatim rather than discarded, so an admin can see and repair what is
 * actually persisted; the video picker just starts empty in that case.
 */
function parseContentOverrides(raw: string | null | undefined): {
  videoOverrides: PlanVideoOverridesValue;
  materialOverridesJson: string;
} {
  const empty = { videoOverrides: { ...EMPTY_PLAN_VIDEO_OVERRIDES }, materialOverridesJson: '' };
  if (!raw || !raw.trim()) return empty;
  try {
    const parsed = JSON.parse(raw) as unknown;
    if (parsed === null || typeof parsed !== 'object' || Array.isArray(parsed)) return empty;
    const root = parsed as Record<string, unknown>;

    const videoOverrides: PlanVideoOverridesValue = { include: [], exclude: [] };
    const videosNode = root.videos;
    if (videosNode && typeof videosNode === 'object' && !Array.isArray(videosNode)) {
      const node = videosNode as Record<string, unknown>;
      if (Array.isArray(node.include)) {
        videoOverrides.include = node.include.filter((v): v is string => typeof v === 'string');
      }
      if (Array.isArray(node.exclude)) {
        videoOverrides.exclude = node.exclude.filter((v): v is string => typeof v === 'string');
      }
    }

    const materialNode = root.materialFolders ?? root.material_folders;
    const materialOverridesJson = materialNode ? JSON.stringify(materialNode, null, 2) : '';

    return { videoOverrides, materialOverridesJson };
  } catch {
    return { videoOverrides: { ...EMPTY_PLAN_VIDEO_OVERRIDES }, materialOverridesJson: raw };
  }
}

/** Null = valid (empty is valid and means "no overrides"); string = the message to show. */
function materialOverridesError(raw: string): string | null {
  const { value, error } = parseJsonObject(raw, 'e.g. {"exclude":["<folder-id>"]}');
  if (error) return error;
  for (const [listName, list] of Object.entries(value)) {
    if (listName !== 'include' && listName !== 'exclude') {
      return `"${listName}" is not read. Use "include" or "exclude".`;
    }
    if (!Array.isArray(list) || list.some((item) => typeof item !== 'string')) {
      return `"${listName}" must be an array of folder id strings.`;
    }
  }
  return null;
}

/** Recombines the video picker state + the raw materialFolders textarea into one
 * ContentOverridesJson blob. Empty string = no overrides at all. */
function buildContentOverridesJson(videoOverrides: PlanVideoOverridesValue, materialOverridesRaw: string): string {
  const overrides: Record<string, unknown> = {};
  if (videoOverrides.include.length > 0 || videoOverrides.exclude.length > 0) {
    const videos: Record<string, string[]> = {};
    if (videoOverrides.include.length > 0) videos.include = videoOverrides.include;
    if (videoOverrides.exclude.length > 0) videos.exclude = videoOverrides.exclude;
    overrides.videos = videos;
  }
  const trimmedMaterial = materialOverridesRaw.trim();
  if (trimmedMaterial) {
    overrides.materialFolders = JSON.parse(trimmedMaterial);
  }
  return Object.keys(overrides).length > 0 ? JSON.stringify(overrides) : '';
}

/** Blank is valid and means "no extra entitlements"; anything else must be a JSON object. */
function parseEntitlementsJson(raw: string): { value: Record<string, unknown>; error: string | null } {
  return parseJsonObject(raw, 'for example {"content":{"tier":"premium","subtests":["writing"]}}');
}

export interface PlanCatalogEditorProps {
  canWrite?: boolean;
}

export function PlanCatalogEditor({ canWrite = true }: PlanCatalogEditorProps) {
  const [rows, setRows] = useState<AdminPlanRow[]>([]);
  const [status, setStatus] = useState<'loading' | 'success' | 'error'>('loading');
  const [loadError, setLoadError] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<{
    tone: 'success' | 'error';
    message: string;
    link?: { href: string; label: string };
  } | null>(null);
  const [modalOpen, setModalOpen] = useState(false);
  const [planTab, setPlanTab] = useState('plan-basics');
  const [form, setForm] = useState<FormState>(emptyForm);
  const [saving, setSaving] = useState(false);
  const [deleteTarget, setDeleteTarget] = useState<AdminPlanRow | null>(null);
  const [deleteConfirmInput, setDeleteConfirmInput] = useState('');
  const [deleting, setDeleting] = useState(false);
  const [archiveOpen, setArchiveOpen] = useState(false);
  const [historyTarget, setHistoryTarget] = useState<CatalogHistoryTarget | null>(null);
  const [professionCatalog, setProfessionCatalog] = useState<ProfessionCatalogEntry[]>(PROFESSION_CATALOG_FALLBACK);

  const load = useCallback(async () => {
    setStatus('loading');
    try {
      const result = (await fetchAdminBillingPlans()) as unknown as AdminPlanRow[];
      setRows(Array.isArray(result) ? result : []);
      setStatus('success');
      setLoadError(null);
    } catch (error) {
      setLoadError(error instanceof Error ? error.message : 'Failed to load plans.');
      setStatus('error');
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  // fetchProfessionCatalog never rejects — it resolves to the static fallback when the API is
  // unreachable, so the dropdown always has something selectable.
  useEffect(() => {
    let cancelled = false;
    void fetchProfessionCatalog().then((entries) => {
      if (!cancelled) setProfessionCatalog(entries);
    });
    return () => { cancelled = true; };
  }, []);

  const sortedRows = useMemo(() => sortByDisplayOrder(rows), [rows]);

  const professionOptions = useMemo(
    () => professionOptionsFor(professionCatalog, form.profession),
    [professionCatalog, form.profession],
  );

  const isManualDelivery = MANUAL_DELIVERY_METHODS.includes(form.deliveryMethod);
  const noPlatformAccess = form.subtests.includes(NO_PLATFORM_ACCESS);

  // Edit mode only: a new plan's code is not known yet, so its fields stay editable.
  const copyManaged = !!form.id && form.packageManaged;

  // Live parse feedback while typing; handleSave re-checks so an invalid blob can never be sent.
  const materialsOverridesError = useMemo(
    () => materialOverridesError(form.materialOverridesJson),
    [form.materialOverridesJson],
  );

  const entitlementsParsed = useMemo(
    () => parseEntitlementsJson(form.entitlementsJson),
    [form.entitlementsJson],
  );
  const contentScopeNode = entitlementsParsed.value.content;
  const hasContentScope = entitlementsParsed.error === null
    && contentScopeNode !== null && typeof contentScopeNode === 'object' && !Array.isArray(contentScopeNode);

  const diagnosticMockOptions = useMemo(
    () => withCurrentOption(DIAGNOSTIC_MOCK_OPTIONS, form.diagnosticMockEntitlement),
    [form.diagnosticMockEntitlement],
  );
  const productCategoryOptions = useMemo(
    () => withCurrentOption(PRODUCT_CATEGORY_OPTIONS, form.productCategory),
    [form.productCategory],
  );

  const setField = useCallback(<K extends keyof FormState>(key: K, value: FormState[K]) => {
    setForm((prev) => ({ ...prev, [key]: value }));
  }, []);

  const toggleSubtest = useCallback((subtest: string) => {
    setForm((prev) => ({
      ...prev,
      subtests: prev.subtests.includes(subtest)
        ? prev.subtests.filter((s) => s !== subtest)
        : [...prev.subtests.filter((s) => s !== NO_PLATFORM_ACCESS), subtest],
    }));
  }, []);

  const toggleNoPlatformAccess = useCallback(() => {
    setForm((prev) => {
      const enabled = prev.subtests.includes(NO_PLATFORM_ACCESS);
      return {
        ...prev,
        subtests: enabled ? [] : [NO_PLATFORM_ACCESS],
        modules: enabled ? prev.modules : [],
        deliveryMethod: enabled ? prev.deliveryMethod : 'manual_material',
        includedCredits: enabled ? prev.includedCredits : '0',
        trialDays: enabled ? prev.trialDays : '0',
        entitlementsJson: enabled ? prev.entitlementsJson : '{}',
        videoOverrides: enabled ? prev.videoOverrides : EMPTY_PLAN_VIDEO_OVERRIDES,
        materialOverridesJson: enabled ? prev.materialOverridesJson : MATERIAL_OVERRIDES_PLACEHOLDER,
      };
    });
  }, []);

  // Add/remove a single canonical module key while preserving every OTHER key already on the plan
  // (subtests, TutorBook, etc.), so saving never drops modules the dropdowns don't manage.
  const setModuleEnabled = useCallback((key: string, enabled: boolean) => {
    setForm((prev) => {
      if (key === 'Recalls' && !allowsRecalls(prev.code.toLowerCase())) {
        return { ...prev, modules: prev.modules.filter((m) => m.toLowerCase() !== 'recalls') };
      }
      const without = prev.modules.filter((m) => m.toLowerCase() !== key.toLowerCase());
      return { ...prev, modules: enabled ? [...without, key] : without };
    });
  }, []);

  const openCreate = useCallback(() => { setForm(emptyForm()); setPlanTab('plan-basics'); setFeedback(null); setModalOpen(true); }, []);
  const openEdit = useCallback((row: AdminPlanRow) => { setForm(toForm(row)); setPlanTab('plan-basics'); setFeedback(null); setModalOpen(true); }, []);

  const handleSave = useCallback(async (archiveConfirmed = false) => {
    if (!canWrite) { setFeedback({ tone: 'error', message: READ_ONLY_BILLING_MESSAGE }); return; }
    // A validation error opens the tab that holds the field, so it is never hidden behind another tab.
    const fail = (tab: string, message: string) => { setPlanTab(tab); setFeedback({ tone: 'error', message }); };
    const basics = validateNameAndPrice(form.name, form.price);
    if (!basics.ok) { fail('plan-basics', basics.message); return; }
    const { name, price } = basics;

    // Invalid JSON must never reach the API: the backend silently ignores overrides it cannot
    // parse, so a typo here would look saved but grant nothing.
    const overridesProblem = materialOverridesError(form.materialOverridesJson);
    if (overridesProblem) { fail('plan-overrides', `Material folder overrides: ${overridesProblem}`); return; }

    // Validated rather than defaulted: intOr('') is 0, and a silent 0 would expire every new
    // buyer's access the instant they paid.
    const accessDurationDays = Number(form.accessDurationDays.trim());
    if (!Number.isInteger(accessDurationDays) || accessDurationDays < 1) {
      fail('plan-basics', 'Access duration must be a whole number of days, 1 or more.');
      return;
    }

    const telegramInviteUrl = form.telegramInviteUrl.trim()
      || ((form.deliveryMethod === 'whatsapp' || form.deliveryMethod === 'telegram')
        ? DEFAULT_WHATSAPP_ACCESS_URL
        : '');
    if (form.subtests.includes(NO_PLATFORM_ACCESS) && form.deliveryMethod !== 'manual_material') {
      fail('plan-delivery', 'No platform access requires Manual Material Delivery.');
      return;
    }
    if ((form.deliveryMethod === 'whatsapp' || form.deliveryMethod === 'telegram') && !telegramInviteUrl) {
      fail('plan-delivery', 'WhatsApp Access needs a wa.me link so the candidate can contact the team.');
      return;
    }
    if (telegramInviteUrl && !/^https:\/\//i.test(telegramInviteUrl)) {
      fail('plan-delivery', 'WhatsApp access link must start with https://.');
      return;
    }

    // A plan with no platform access discards its entitlements, so a typo there cannot matter.
    const entitlementsCheck = noPlatformAccess ? { value: {}, error: null } : parseEntitlementsJson(form.entitlementsJson);
    if (entitlementsCheck.error) { fail('plan-access', `Entitlements JSON: ${entitlementsCheck.error}`); return; }

    // Blank means "no strikethrough" and is sent as 0 (see parseOriginalPriceGbp).
    const originalPriceGbp = parseOriginalPriceGbp(form.originalPriceGbp);
    if (originalPriceGbp === null) { fail('plan-catalog', ORIGINAL_PRICE_ERROR); return; }

    // Preserve unknown entitlement keys; the invoice-downloads checkbox owns its own key.
    const entitlements = {
      ...entitlementsCheck.value,
      invoiceDownloadsAvailable: form.invoiceDownloads,
    };

    // Archiving needs a typed confirmation, but only when the stored plan is not archived already.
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
      durationMonths: intOr(form.durationMonths, 1),
      includedCredits: intOr(form.includedCredits),
      bundledAiCredits: intOr(form.bundledAiCredits),
      trialDays: intOr(form.trialDays),
      displayOrder: intOr(form.displayOrder),
      isVisible: form.isVisible,
      isRenewable: form.isRenewable,
      status: form.status,
      // Sent back as read: the server resets a missing value to one_per_lifetime.
      diagnosticMockEntitlement: form.diagnosticMockEntitlement,
      profession: form.profession,
      accessDurationDays,
      // OET 2026 catalog fields.
      originalPriceGbp,
      productCategory: form.productCategory,
      writingAddonsEnabled: form.writingAddonsEnabled,
      speakingAddonsEnabled: form.speakingAddonsEnabled,
      speakingPracticeAccessEnabled: form.speakingPracticeAccessEnabled,
      tutorBookDiscountEnabled: form.tutorBookDiscountEnabled,
      bundledWritingAssessments: intOr(form.bundledWritingAssessments),
      bundledSpeakingSessions: intOr(form.bundledSpeakingSessions),
      bundledTutorBook: form.bundledTutorBook,
      bundledBasicEnglish: form.bundledBasicEnglish,
      isDraft: form.isDraft,
      extensionAllowed: form.extensionAllowed,
      recallUpdatesEnabled: form.recallUpdatesEnabled,
      websiteWritingAssessments: intOr(form.websiteWritingAssessments),
      websiteSpeakingCards: intOr(form.websiteSpeakingCards),
      websiteListeningExams: intOr(form.websiteListeningExams),
      websiteReadingExams: intOr(form.websiteReadingExams),
      deliveryMethod: form.deliveryMethod,
      // Empty string, not undefined: clearing a stale invite link has to be expressible.
      telegramInviteUrl,
      deliveryInstructions: form.deliveryInstructions.trim(),
      contentOverridesJson: buildContentOverridesJson(form.videoOverrides, form.materialOverridesJson),
      includedSubtestsJson: JSON.stringify(form.subtests),
      dashboardModulesJson: JSON.stringify(
        form.modules.filter((module) => {
          if (module.toLowerCase() === 'mocks') return false;
          if (module.toLowerCase() === 'recalls') return allowsRecalls(form.code.toLowerCase());
          return true;
        }),
      ),
      entitlementsJson: JSON.stringify(entitlements),
    };

    setSaving(true);
    setFeedback(null);
    try {
      if (form.id) {
        await updateAdminBillingPlan(form.id, { code: form.code, ...payload });
        setFeedback({ tone: 'success', message: 'Plan updated.' });
      } else {
        const created = await createAdminBillingPlan({ code: form.code.trim() || undefined, ...payload, placements: form.placements });
        // The server auto-creates the package record; use the code it assigned when the field was left blank.
        const createdCode = (typeof created?.code === 'string' && created.code) || form.code.trim();
        setFeedback({
          tone: 'success',
          message: 'Plan created and linked to Packages. Set its learner-facing name, description and features there.',
          link: createdCode
            ? { href: `/admin/billing/pricing?tab=packages&code=${encodeURIComponent(createdCode)}`, label: 'Open in Packages' }
            : undefined,
        });
      }
      setModalOpen(false);
      await load();
    } catch (error) {
      setFeedback({ tone: 'error', message: error instanceof Error ? error.message : 'Failed to save plan.' });
    } finally {
      setSaving(false);
    }
  }, [canWrite, form, load, noPlatformAccess, rows]);

  const requestDelete = useCallback((row: AdminPlanRow) => {
    setDeleteTarget(row);
    setDeleteConfirmInput('');
    setFeedback(null);
  }, []);

  const handleDelete = useCallback(async () => {
    if (!canWrite) { setFeedback({ tone: 'error', message: READ_ONLY_BILLING_MESSAGE }); return; }
    if (!deleteTarget) return;
    setDeleting(true);
    setFeedback(null);
    try {
      await deleteAdminBillingPlan(deleteTarget.id);
      setDeleteTarget(null);
      setDeleteConfirmInput('');
      setFeedback({ tone: 'success', message: `Plan "${deleteTarget.name}" hard-deleted.` });
      await load();
    } catch (error) {
      const message = error instanceof Error ? error.message : 'Failed to delete plan.';
      setFeedback({
        tone: 'error',
        message: /in[_ ]use|archive|subscriber/i.test(message)
          ? `${message} Use Edit to archive instead (Status = Archived).`
          : message,
      });
    } finally {
      setDeleting(false);
    }
  }, [canWrite, deleteTarget, load]);

  return (
    <div className="space-y-4" data-testid="plan-catalog-editor">
      <div className="flex justify-end">
        <Button variant="primary" onClick={openCreate} disabled={!canWrite}><Plus className="mr-1 h-4 w-4" /> New plan</Button>
      </div>

      {!canWrite ? (
        <InlineAlert variant="info" title="Read-only access">Saving needs Billing catalog write permission.</InlineAlert>
      ) : null}
      {feedback ? (
        <InlineAlert variant={feedback.tone === 'success' ? 'success' : 'error'} title={feedback.tone === 'success' ? 'Saved' : 'Error'}>
          {feedback.message}
          {feedback.link ? (
            <>
              {' '}
              <Link href={feedback.link.href} className="font-semibold underline" data-testid="plan-linked-package-link">{feedback.link.label}</Link>
            </>
          ) : null}
        </InlineAlert>
      ) : null}
      {status === 'error' ? (
        <InlineAlert variant="error" title="Couldn’t load plans">{loadError ?? 'An unexpected error occurred.'}</InlineAlert>
      ) : null}

      <CatalogStatusTiles rows={rows} label="Plans" />

      <Card className="overflow-hidden p-0">
        <div className="overflow-x-auto">
          <table className="min-w-full divide-y divide-border text-sm">
            <thead className="bg-admin-bg-subtle">
              <tr className="text-left text-xs font-semibold uppercase tracking-[0.12em] text-muted">
                <th className="px-3 py-3">Name</th>
                <th className="px-3 py-3">Price</th>
                <th className="px-3 py-3">Interval</th>
                <th className="px-3 py-3">Gifted Shared AI Credits</th>
                <th className="px-3 py-3">Status</th>
                <th className="px-3 py-3 sr-only">Actions</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-border bg-surface">
              {status === 'loading' ? (
                <tr><td colSpan={6} className="px-4 py-8 text-center text-muted">Loading…</td></tr>
              ) : sortedRows.length === 0 ? (
                <tr><td colSpan={6} className="px-4 py-8 text-center text-muted">No plans yet.</td></tr>
              ) : (
                sortedRows.map((row) => (
                  <tr key={row.id} className="align-middle">
                    <td className="px-3 py-3">
                      <div className="font-semibold text-navy">{row.name}</div>
                      <div className="text-xs text-muted">{row.code}</div>
                      <CatalogVersionMeta versionCount={row.versionCount} activeVersionNumber={row.activeVersionNumber} latestVersionNumber={row.latestVersionNumber} />
                    </td>
                    <td className="px-3 py-3 tabular-nums">{row.currency} {row.price}</td>
                    <td className="px-3 py-3">{row.interval ?? 'month'}</td>
                    <td className="px-3 py-3 tabular-nums">{row.bundledAiCredits ?? 0}</td>
                    <td className="px-3 py-3"><Badge variant={(row.status ?? 'active').toLowerCase() === 'active' ? 'success' : 'default'}>{(row.status ?? 'active').toLowerCase()}</Badge></td>
                    <td className="px-3 py-3 text-right">
                      <div className="flex justify-end gap-2">
                        <Button
                          variant="secondary"
                          size="sm"
                          onClick={() => setHistoryTarget({ kind: 'plan', id: row.id, name: row.name, code: row.code })}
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
                          aria-label={`Hard delete plan ${row.name}`}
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

      <Modal open={modalOpen} onClose={() => setModalOpen(false)} title={form.id ? 'Edit plan' : 'New plan'} size="lg">
        <div className="space-y-5">
          {feedback && feedback.tone === 'error' ? <InlineAlert variant="error" title="Error">{feedback.message}</InlineAlert> : null}

          <Tabs tabs={PLAN_TABS} activeTab={planTab} onChange={setPlanTab} ariaLabel="Plan sections" />

          <TabPanel id="plan-basics" activeTab={planTab} className="space-y-5">
            <div className="grid gap-4 sm:grid-cols-2">
              <Input
                label="Name"
                value={form.name}
                onChange={(e) => setField('name', e.target.value)}
                placeholder="Premium Monthly"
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
              readOnly={copyManaged}
              className={copyManaged ? READ_ONLY_FIELD_CLASS : undefined}
              hint={copyManaged ? MANAGED_COPY_HINT : undefined}
            />
            {copyManaged ? (
              <p className="text-xs leading-5 text-muted" data-testid="plan-package-managed-note">
                Name and description come from the package record.{' '}
                <Link
                  href={`/admin/billing/pricing?tab=packages&code=${encodeURIComponent(form.code)}`}
                  className="font-medium text-primary hover:underline"
                >
                  Edit in Packages
                </Link>
                . Price, currency, interval and status stay editable here.
              </p>
            ) : null}

            <div className="grid gap-4 sm:grid-cols-3">
              <Input label="Price" inputMode="decimal" value={form.price} onChange={(e) => setField('price', e.target.value)} />
              <Input label="Currency" value={form.currency} maxLength={3} onChange={(e) => setField('currency', e.target.value.toUpperCase())} className="uppercase" />
              <Select label="Interval" value={form.interval} onChange={(e) => setField('interval', e.target.value)} options={INTERVAL_OPTIONS} />
              <Input label="Duration (months)" inputMode="numeric" value={form.durationMonths} onChange={(e) => setField('durationMonths', e.target.value)} />
              <Input label="Trial days" inputMode="numeric" value={form.trialDays} onChange={(e) => setField('trialDays', e.target.value)} />
              <Input label="Display order" inputMode="numeric" value={form.displayOrder} onChange={(e) => setField('displayOrder', e.target.value)} />
              <Select label="Status" value={form.status} onChange={(e) => setField('status', e.target.value)} options={STATUS_OPTIONS} />
              <Select label="Profession" value={form.profession} onChange={(e) => setField('profession', e.target.value)} options={professionOptions} hint="Discipline tab, and the profession a buyer must be registered as." />
              <Input
                label="Access duration (days)"
                inputMode="numeric"
                value={form.accessDurationDays}
                onChange={(e) => setField('accessDurationDays', e.target.value)}
                hint="Days from the start date. 180 = 6 months."
              />
            </div>

            <div className="rounded-2xl border border-primary/30 bg-primary/5 p-4">
              <Input
                label="Gifted Shared AI Credits"
                inputMode="numeric"
                value={form.bundledAiCredits}
                onChange={(e) => setField('bundledAiCredits', e.target.value)}
                hint="Added to the candidate's universal Shared pool when the plan is purchased or assigned. Full Courses use 5."
              />
            </div>

            <div className="grid gap-3 sm:grid-cols-3">
              <Checkbox label="Visible to learners" checked={form.isVisible} onChange={(e) => setField('isVisible', e.target.checked)} />
              <Checkbox label="Auto-renewing" checked={form.isRenewable} onChange={(e) => setField('isRenewable', e.target.checked)} />
              <Checkbox label="Invoice downloads" checked={form.invoiceDownloads} onChange={(e) => setField('invoiceDownloads', e.target.checked)} />
            </div>

            {form.id ? null : (
              <PlacementPicker value={form.placements} onChange={(next) => setField('placements', next)} disabled={saving || !canWrite} />
            )}
          </TabPanel>

          <TabPanel id="plan-access" activeTab={planTab} className="space-y-5">
            <div className="rounded-2xl border border-border bg-background-light/50 p-4">
              <BlockHeading
                title="Included subtests"
                tip="A buyer sees content for these subtests, in their own registered profession. Leave every box unticked for all four subtests: that is how a generic “Speaking Crash Course” maps to whichever profession the buyer registered under."
              />
              <div className="mb-4 rounded-xl border border-warning/40 bg-warning/5 p-3">
                <Checkbox
                  label="No platform or subtest access (external/manual product only)"
                  checked={form.subtests.includes(NO_PLATFORM_ACCESS)}
                  onChange={toggleNoPlatformAccess}
                />
                <p className="mt-1 text-xs text-muted">Also clears every content module and override.</p>
              </div>
              <div className="grid gap-3 sm:grid-cols-4">
                {SUBTESTS.map((subtest) => (
                  <Checkbox
                    key={subtest}
                    label={subtest[0].toUpperCase() + subtest.slice(1)}
                    checked={form.subtests.includes(subtest)}
                    onChange={() => toggleSubtest(subtest)}
                    disabled={form.subtests.includes(NO_PLATFORM_ACCESS)}
                  />
                ))}
              </div>
              <p className="mt-3 text-xs font-medium text-navy">
                {form.subtests.includes(NO_PLATFORM_ACCESS)
                  ? 'No platform content or subtest access will be granted.'
                  : form.subtests.length === 0
                  ? 'Nothing ticked → all subtests included (Listening, Reading, Writing, Speaking).'
                  : `Only ${form.subtests.map((s) => s[0].toUpperCase() + s.slice(1)).join(', ')} included.`}
              </p>
            </div>

            <div className="rounded-2xl border border-border bg-background-light/50 p-4">
              <BlockHeading
                title="Content access scope"
                tip="With no scope set, the Included subtests boxes decide access and the controls here show defaults only. Changing any control creates a scope, and the server then ignores the boxes."
              />
              {noPlatformAccess ? (
                <p className="text-xs text-muted">Not used: a plan with no platform access grants no content and keeps no extra entitlements.</p>
              ) : (
                <div className="space-y-3">
                  {entitlementsParsed.error ? (
                    <InlineAlert variant="error" title="Entitlements JSON is not valid">
                      {entitlementsParsed.error} The scope controls are hidden until it is fixed in “Advanced: raw entitlements JSON” below.
                    </InlineAlert>
                  ) : (
                    <ContentScopePanel
                      entitlementsJson={form.entitlementsJson}
                      onChange={(next) => setField('entitlementsJson', next)}
                    />
                  )}
                  {hasContentScope ? (
                    <InlineAlert variant="warning" title="Content scope is set">
                      The server uses this scope and ignores the Included subtests boxes.
                    </InlineAlert>
                  ) : null}
                  <details>
                    <summary className="cursor-pointer text-xs font-semibold text-navy">Advanced: raw entitlements JSON</summary>
                    <div className="mt-2">
                      <Textarea
                        label="Entitlements JSON"
                        value={form.entitlementsJson}
                        onChange={(e) => setField('entitlementsJson', e.target.value)}
                        rows={8}
                        spellCheck={false}
                        className="font-mono text-xs"
                        error={entitlementsParsed.error ?? undefined}
                        hint="Other keys are kept as written. Invoice downloads is set by its checkbox on Basics, not here."
                      />
                    </div>
                  </details>
                </div>
              )}
            </div>

            <div className="rounded-2xl border border-border bg-background-light/50 p-4">
              <BlockHeading
                title="Candidate subscription modules"
                tip="Disabling a module hides it from the learner’s dashboard and navigation and blocks access on the server. Mock access is always sold separately through the 1, 3, or 5 Full Mocks packages. Recalls can only be enabled for products that include the Recalls module in the approved pricing list."
              />
              <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
                {MODULE_TOGGLES.map((module) => (
                  <Select
                    key={module.key}
                    label={module.label}
                    value={
                      module.key === 'Recalls' && !allowsRecalls(form.code.toLowerCase())
                        ? 'disabled'
                        : planHasModule(form.modules, module.key) ? 'enabled' : 'disabled'
                    }
                    onChange={(e) => setModuleEnabled(module.key, e.target.value === 'enabled')}
                    options={MODULE_STATUS_OPTIONS}
                    disabled={!canWrite || (module.key === 'Recalls' && !allowsRecalls(form.code.toLowerCase()))}
                  />
                ))}
                <Select
                  label="Mocks"
                  value="disabled"
                  options={MODULE_STATUS_OPTIONS}
                  disabled
                />
              </div>
            </div>
          </TabPanel>

          <TabPanel id="plan-delivery" activeTab={planTab} className="space-y-4">
            <div className="grid gap-4 sm:grid-cols-2">
              <div className="flex items-end gap-1">
                <div className="min-w-0 flex-1">
                  <Select
                    label="Delivery method"
                    value={form.deliveryMethod}
                    onChange={(e) => setField('deliveryMethod', e.target.value)}
                    options={DELIVERY_METHOD_OPTIONS}
                  />
                </div>
                <InfoTip label="About delivery method">
                  Anything other than Automatic Web Access holds the order at Pending manual fulfilment after payment.
                  Access and any invite link stay hidden until an admin marks it fulfilled.
                </InfoTip>
              </div>
            </div>
            {isManualDelivery ? (
              <div className="space-y-4">
                {form.deliveryMethod === 'whatsapp' || form.deliveryMethod === 'telegram' ? (
                  <Input
                    label="WhatsApp number and access link"
                    value={form.telegramInviteUrl || DEFAULT_WHATSAPP_ACCESS_URL}
                    onChange={(e) => setField('telegramInviteUrl', e.target.value)}
                    placeholder="https://wa.me/447961725989"
                    hint="Shown on the learner’s order page only after the order is fulfilled."
                  />
                ) : null}
                <Textarea
                  label="Delivery instructions"
                  value={form.deliveryInstructions}
                  onChange={(e) => setField('deliveryInstructions', e.target.value)}
                  rows={3}
                  maxLength={2000}
                  hint="Shown to the learner once the order is fulfilled."
                />
              </div>
            ) : null}
          </TabPanel>

          <TabPanel id="plan-overrides" activeTab={planTab} className="space-y-5">
            <div className="rounded-2xl border border-border bg-background-light/50 p-4">
              <BlockHeading
                title="Video overrides"
                tip="Adds or removes specific videos on top of the plan’s subtests and the buyer’s profession. It never overrides the Videos module toggle on the Access tab: if that is disabled, nothing here unlocks anything."
              />
              <PlanVideoOverrides
                value={form.videoOverrides}
                onChange={(videoOverrides) => setField('videoOverrides', videoOverrides)}
                disabled={!canWrite}
              />
            </div>

            <div className="rounded-2xl border border-border bg-background-light/50 p-4">
              <BlockHeading
                title="Material folder overrides (advanced)"
                tip={
                  <>
                    Escape hatch only; leave blank for none. An <code>include</code> wins over both the subtest/profession
                    scope and an <code>exclude</code>, but never over a module disabled on the Access tab.
                  </>
                }
              />
              <Textarea
                label="Overrides JSON"
                value={form.materialOverridesJson}
                onChange={(e) => setField('materialOverridesJson', e.target.value)}
                rows={5}
                spellCheck={false}
                className="font-mono text-xs"
                placeholder={MATERIAL_OVERRIDES_PLACEHOLDER}
                error={materialsOverridesError ?? undefined}
                hint={materialsOverridesError ? undefined : 'Valid. Ids are material folder ids.'}
              />
            </div>
          </TabPanel>

          <TabPanel id="plan-catalog" activeTab={planTab} className="space-y-4">
            <div className="grid gap-4 sm:grid-cols-3">
              <Input
                label="Original price £ (was)"
                inputMode="decimal"
                value={form.originalPriceGbp}
                onChange={(e) => setField('originalPriceGbp', e.target.value)}
                hint="Strikethrough price. Blank removes it."
              />
              <Select
                label="Product category"
                value={form.productCategory}
                onChange={(e) => setField('productCategory', e.target.value)}
                options={productCategoryOptions}
                hint="Blank keeps the stored category."
              />
              <Select
                label="Diagnostic mock entitlement"
                value={form.diagnosticMockEntitlement}
                onChange={(e) => setField('diagnosticMockEntitlement', e.target.value)}
                options={diagnosticMockOptions}
              />
            </div>

            <div className="rounded-xl border border-border bg-surface p-3">
              <div className="flex items-center gap-1">
                <p className="text-xs font-semibold uppercase tracking-wider text-muted">Add-on eligibility &amp; access flags</p>
                <InfoTip label="About add-on eligibility flags" className="h-7 w-7">
                  “Human Tutor Speaking” (bookable live-tutor sessions) and AI Speaking Credits (self-practice and the full mock exam,
                  sold separately as AI packages) are distinct quotas. Speaking Practice Card Access gates ai_self_practice for this
                  plan; turning it off blocks self-practice whatever AI credit balance the learner holds. Plans without the Human
                  Tutor Speaking flag cannot book live-tutor sessions at all (server-enforced).
                </InfoTip>
              </div>
              <div className="mt-2 grid gap-3 sm:grid-cols-2">
                <Checkbox label="W: Writing letter assessment add-ons" checked={form.writingAddonsEnabled} onChange={(e) => setField('writingAddonsEnabled', e.target.checked)} />
                <Checkbox label="S: Human Tutor Speaking session add-ons" checked={form.speakingAddonsEnabled} onChange={(e) => setField('speakingAddonsEnabled', e.target.checked)} />
                <Checkbox label="Speaking Practice Card Access" checked={form.speakingPracticeAccessEnabled} onChange={(e) => setField('speakingPracticeAccessEnabled', e.target.checked)} />
                <Checkbox label="TB: Subscriber Tutor Book add-on (price set in Pricing)" checked={form.tutorBookDiscountEnabled} onChange={(e) => setField('tutorBookDiscountEnabled', e.target.checked)} />
              </div>
            </div>

            <div>
              <p className="text-xs font-semibold uppercase tracking-wider text-muted">Bundled grants on activation</p>
              <div className="mt-2 grid gap-3 sm:grid-cols-2">
                <Input label="Writing assessments" inputMode="numeric" value={form.bundledWritingAssessments} onChange={(e) => setField('bundledWritingAssessments', e.target.value)} />
                <Input
                  label="Human Tutor Speaking sessions"
                  inputMode="numeric"
                  value={form.bundledSpeakingSessions}
                  onChange={(e) => setField('bundledSpeakingSessions', e.target.value)}
                  hint="Bookable live-tutor sessions, distinct from AI Speaking Credits."
                />
              </div>
              <div className="mt-3 grid gap-3 sm:grid-cols-2">
                <Checkbox label="Bundle includes Tutor Book" checked={form.bundledTutorBook} onChange={(e) => setField('bundledTutorBook', e.target.checked)} />
                <Checkbox label="Bundle includes Basic English foundation" checked={form.bundledBasicEnglish} onChange={(e) => setField('bundledBasicEnglish', e.target.checked)} />
              </div>
            </div>

            <div>
              <div className="flex items-center gap-1">
                <p className="text-xs font-semibold uppercase tracking-wider text-muted">Website practice granted on purchase</p>
                <InfoTip label="About website practice counts" className="h-7 w-7">
                  How many assessments and exams the buyer can take on the website, counted per purchase and valid for the
                  course access period. These are numbers of assessments or exams, not credits: Writing and Speaking are
                  converted to the learner wallet automatically (two credits each). Listening and Reading are granted to
                  Computer-Based candidates only. Leave at 0 for plans that grant no website practice, and for Ultimate
                  (its unlimited practice is part of the plan, not a count).
                </InfoTip>
              </div>
              <div className="mt-2 grid gap-3 sm:grid-cols-2">
                <Input
                  label="Website Writing assessments"
                  inputMode="numeric"
                  value={form.websiteWritingAssessments}
                  onChange={(e) => setField('websiteWritingAssessments', e.target.value)}
                  hint="Default 0. Full Course bundles: 8; Crash bundles: 4."
                />
                <Input
                  label="Website Speaking cards"
                  inputMode="numeric"
                  value={form.websiteSpeakingCards}
                  onChange={(e) => setField('websiteSpeakingCards', e.target.value)}
                  hint="Default 0. Full Course bundles: 8; Crash bundles: 4."
                />
                <Input
                  label="Website Listening exams"
                  inputMode="numeric"
                  value={form.websiteListeningExams}
                  onChange={(e) => setField('websiteListeningExams', e.target.value)}
                  hint="Default 0. Computer-Based only. Full Course bundles: 12; Crash bundles: 6."
                />
                <Input
                  label="Website Reading exams"
                  inputMode="numeric"
                  value={form.websiteReadingExams}
                  onChange={(e) => setField('websiteReadingExams', e.target.value)}
                  hint="Default 0. Computer-Based only. Full Course bundles: 12; Crash bundles: 6."
                />
              </div>
            </div>

            <div className="grid gap-3 sm:grid-cols-3">
              <Checkbox label="Draft (hidden from public catalogue)" checked={form.isDraft} onChange={(e) => setField('isDraft', e.target.checked)} />
              <Checkbox label="Extension allowed" checked={form.extensionAllowed} onChange={(e) => setField('extensionAllowed', e.target.checked)} />
              <Checkbox label="Recall updates enabled" checked={form.recallUpdatesEnabled} onChange={(e) => setField('recallUpdatesEnabled', e.target.checked)} />
            </div>
          </TabPanel>

          <div className="flex items-center justify-end gap-3 pt-2">
            <Button variant="secondary" onClick={() => setModalOpen(false)} disabled={saving}>Cancel</Button>
            <Button variant="primary" onClick={() => { void handleSave(); }} disabled={!canWrite || saving}>{saving ? 'Saving…' : form.id ? 'Save plan' : 'Create plan'}</Button>
          </div>
        </div>
      </Modal>

      <BillingArchiveDialog
        open={archiveOpen}
        entity="plan"
        loading={saving}
        onConfirm={() => { setArchiveOpen(false); void handleSave(true); }}
        onCancel={() => setArchiveOpen(false)}
      />

      <CatalogVersionHistoryDrawer target={historyTarget} onClose={() => setHistoryTarget(null)} />

      <BillingConfirmDialog
        open={deleteTarget !== null}
        title="Hard-delete this plan?"
        description={
          deleteTarget
            ? `Permanently removes "${deleteTarget.name}" (${deleteTarget.code}): the plan row, all its version history, and the linked content package. This cannot be undone.${(deleteTarget.activeSubscribers ?? 0) > 0 ? ` The server will refuse because it has ${deleteTarget.activeSubscribers} active subscriber(s); archive instead.` : ''}`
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
