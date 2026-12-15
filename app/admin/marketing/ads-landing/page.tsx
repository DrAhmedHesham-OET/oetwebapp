'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import { ArrowDown, ArrowUp, ExternalLink, Megaphone, Plus, RefreshCw, RotateCcw, Save, Trash2 } from 'lucide-react';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
  AlertDialogTrigger,
} from '@/components/admin/ui/alert-dialog';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { PageHeader } from '@/components/admin/ui/page-header';
import { Switch } from '@/components/admin/ui/switch';
import { InlineAlert } from '@/components/ui/alert';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import {
  fetchAdminAdsLandingSettings,
  fetchAdsLanding,
  saveAdminAdsLandingSettings,
  type AdsAdminConfig,
  type AdsAdminList,
  type AdsAdminListItem,
  type AdsAdminSettings,
  type AdsCardLabel,
  type AdsCurrencyMode,
  type AdsLanding,
  type AdsProductKind,
} from '@/lib/api/ads-funnel';
import { fetchAdminCatalogPresentation } from '@/lib/api/catalog';
import { isPaperEligibleProfession } from '@/lib/billing/exam-format';

// Matches AdsLandingService.MaxItemsPerList (seven since 5 Dec 2026: Individual Skills plus the Listening & Reading Pro bundle).
const MAX_VISIBLE = 7;

const LABEL_OPTIONS: { value: '' | AdsCardLabel; label: string }[] = [
  { value: '', label: 'None' },
  { value: 'recommended', label: 'Recommended' },
  { value: 'ultimate', label: 'Gold / Ultimate' },
  { value: 'best_value', label: 'Best value' },
  { value: 'recall_based', label: 'Recall-based' },
  { value: 'bundle', label: 'Bundle' },
];

const FORMAT_OPTIONS = [
  { value: 'computer', label: 'Computer-based' },
  { value: 'paper', label: 'Paper-based' },
  { value: 'all', label: 'All formats' },
];

/** Used only when the public landing reply is unavailable; the saved configuration holds the ids. */
const FALLBACK_LABELS: Record<string, string> = {
  medicine: 'Medicine',
  nursing: 'Nursing',
  pharmacy: 'Pharmacy',
  physiotherapy: 'Physiotherapy',
  'other-allied-health': 'Modified Allied Health Professions',
  courses: 'Courses',
  skills: 'Individual Skills',
  assessments: 'Assessment Packages',
  mocks: 'Mock Exams',
  full: 'Full Courses',
  crash: 'Crash Courses',
};

type Product = { code: string; kind: AdsProductKind; name: string; status: string };

function clone<T>(value: T): T {
  return JSON.parse(JSON.stringify(value)) as T;
}

function sameList(list: AdsAdminList, sectionId: string, subTabId: string | null, professionId: string, format: string): boolean {
  return list.sectionId === sectionId && (list.subTabId ?? null) === subTabId && list.professionId === professionId && list.format === format;
}

function errorText(error: unknown, fallback: string): string {
  if (error && typeof error === 'object' && 'userMessage' in error && typeof (error as { userMessage: unknown }).userMessage === 'string') {
    return (error as { userMessage: string }).userMessage || fallback;
  }
  return error instanceof Error && error.message ? error.message : fallback;
}

/**
 * Admin > Marketing > Ads landing page (docs/ADS-FUNNEL-2026-12-01.md section 4): currency display mode, section and
 * sub-tab visibility, Mock Exams OFF / Coming soon, and the featured products of every list (order, label, visible,
 * at most six visible). Saved in one audited settings row; the ads page uses it on its next load.
 */
export default function AdsLandingAdminPage() {
  const { user } = useAuth();
  const canRead = hasPermission(user?.adminPermissions, AdminPermission.BillingRead);
  const canWrite = hasPermission(user?.adminPermissions, AdminPermission.BillingWrite) || hasPermission(user?.adminPermissions, AdminPermission.SystemAdmin);

  const [settings, setSettings] = useState<AdsAdminSettings | null>(null);
  const [currencyMode, setCurrencyMode] = useState<AdsCurrencyMode>('local');
  const [config, setConfig] = useState<AdsAdminConfig | null>(null);
  const [landing, setLanding] = useState<AdsLanding | null>(null);
  const [products, setProducts] = useState<Product[]>([]);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const [profession, setProfession] = useState('medicine');
  const [format, setFormat] = useState('computer');
  const [sectionId, setSectionId] = useState('courses');
  const [subTabId, setSubTabId] = useState<string | null>('full');

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [loaded, catalog, publicLanding] = await Promise.all([
        fetchAdminAdsLandingSettings(),
        fetchAdminCatalogPresentation().catch(() => null),
        fetchAdsLanding({ country: null, tz: null, lang: null }).catch(() => null),
      ]);
      setSettings(loaded);
      setCurrencyMode(loaded.currencyMode);
      setConfig(clone(loaded.config));
      setLanding(publicLanding);
      if (catalog) {
        setProducts([
          ...catalog.plans.map((plan) => ({ code: plan.code, kind: 'plan' as const, name: plan.name, status: plan.status })),
          ...catalog.addOns.map((addOn) => ({ code: addOn.code, kind: 'addon' as const, name: addOn.name, status: addOn.status })),
        ]);
      }
    } catch (err) {
      setError(errorText(err, 'The ads landing settings could not be loaded.'));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    if (canRead) void load();
  }, [canRead, load]);

  const labelFor = useCallback(
    (id: string) =>
      landing?.professions.find((p) => p.id === id)?.label ??
      landing?.sections.find((s) => s.id === id)?.label ??
      landing?.sections.flatMap((s) => s.subTabs).find((t) => t.id === id)?.label ??
      FALLBACK_LABELS[id] ??
      id,
    [landing],
  );

  const professionIds = useMemo(() => {
    const ids = new Set<string>(landing?.professions.map((p) => p.id) ?? []);
    for (const list of config?.lists ?? []) if (list.professionId) ids.add(list.professionId);
    if (ids.size === 0) Object.keys(FALLBACK_LABELS).slice(0, 5).forEach((id) => ids.add(id));
    return [...ids];
  }, [config, landing]);

  const sections = config?.sections ?? [];
  const activeSection = sections.find((section) => section.id === sectionId) ?? sections[0] ?? null;
  const subTabs = activeSection?.subTabs ?? [];
  const activeSubTab = subTabs.length > 0 ? (subTabs.find((tab) => tab.id === subTabId)?.id ?? subTabs[0]!.id) : null;
  // Paper-Based lists exist for Medicine and Nursing only (product rule 5 Dec 2026; the server refuses to save one for another profession).
  const paperListAllowed = profession === 'all' || isPaperEligibleProfession(profession);
  const formatOptions = paperListAllowed ? FORMAT_OPTIONS : FORMAT_OPTIONS.filter((option) => option.value !== 'paper');
  const activeFormat = paperListAllowed || format !== 'paper' ? format : 'computer';
  const listIndex = config && activeSection
    ? config.lists.findIndex((list) => sameList(list, activeSection.id, activeSubTab, profession, activeFormat))
    : -1;
  const list = listIndex >= 0 && config ? config.lists[listIndex]! : null;
  const visibleCount = list?.items.filter((item) => item.visible).length ?? 0;

  const productOptions = useMemo(
    () => products.map((product) => ({
      value: `${product.kind}:${product.code}`,
      label: `${product.name} (${product.code})${product.status && product.status !== 'active' ? ` - ${product.status}` : ''}`,
    })),
    [products],
  );

  const updateConfig = (mutate: (draft: AdsAdminConfig) => void) => {
    setConfig((current) => {
      if (!current) return current;
      const draft = clone(current);
      mutate(draft);
      return draft;
    });
    setNotice(null);
  };

  const updateList = (mutate: (items: AdsAdminListItem[]) => AdsAdminListItem[]) => {
    if (!activeSection) return;
    updateConfig((draft) => {
      let target = draft.lists.find((entry) => sameList(entry, activeSection.id, activeSubTab, profession, activeFormat));
      if (!target) {
        target = { sectionId: activeSection.id, subTabId: activeSubTab, professionId: profession, format: activeFormat as AdsAdminList['format'], items: [] };
        draft.lists.push(target);
      }
      target.items = mutate(target.items);
    });
  };

  const save = async (message: string) => {
    if (!config) return;
    setSaving(true);
    setError(null);
    setNotice(null);
    try {
      const saved = await saveAdminAdsLandingSettings({ currencyMode, config });
      setSettings(saved);
      setCurrencyMode(saved.currencyMode);
      setConfig(clone(saved.config));
      setNotice(message);
    } catch (err) {
      setError(errorText(err, 'The settings could not be saved.'));
    } finally {
      setSaving(false);
    }
  };

  if (!canRead) {
    return (
      <AdminPageShell>
        <PageHeader title="Ads landing page" description="You do not have permission to view this page." />
      </AdminPageShell>
    );
  }

  return (
    <AdminPageShell>
      <PageHeader
        title="Ads landing page"
        icon={<Megaphone className="h-5 w-5" aria-hidden="true" />}
        description="The direct-purchase page for paid ads (go.oetwithdrhesham.co.uk). Prices, products and checkout come from the live catalogue; this page only chooses what the ads page shows and in which order."
        actions={
          <div className="flex flex-wrap gap-2">
            <Button variant="outline" startIcon={<ExternalLink className="h-4 w-4" aria-hidden="true" />} asChild>
              <a href="/go" target="_blank" rel="noopener noreferrer">Preview</a>
            </Button>
            <Button variant="secondary" startIcon={<RefreshCw className="h-4 w-4" aria-hidden="true" />} onClick={() => void load()} loading={loading}>
              Refresh
            </Button>
          </div>
        }
      />

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      {notice ? <InlineAlert variant="success">{notice}</InlineAlert> : null}
      {!canWrite ? <InlineAlert variant="info">You can view these settings. Saving needs billing write permission.</InlineAlert> : null}
      {settings?.updatedAt ? (
        <p className="text-xs text-admin-fg-muted">
          Last saved {new Date(settings.updatedAt).toLocaleString('en-GB', { timeZone: 'Europe/London' })} (UK time){settings.updatedBy ? ` by ${settings.updatedBy}` : ''}.
        </p>
      ) : null}

      {config ? (
        <>
          <section className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-5" aria-labelledby="ads-currency">
            <h2 id="ads-currency" className="text-lg font-semibold text-admin-fg-default">Currency display mode</h2>
            <div className="mt-3 grid gap-3 md:grid-cols-2">
              {([
                { value: 'local', title: 'Automatic local currency', hint: 'Detect country; use its supported currency; fallback USD.' },
                { value: 'usd', title: 'USD only', hint: 'Always display USD; do not use GBP on this page.' },
              ] as const).map((option) => (
                <label
                  key={option.value}
                  className={`flex cursor-pointer gap-3 rounded-admin-md border p-4 ${currencyMode === option.value ? 'border-admin-primary bg-admin-bg-subtle' : 'border-admin-border'}`}
                >
                  <input
                    type="radio"
                    name="currencyMode"
                    value={option.value}
                    checked={currencyMode === option.value}
                    disabled={!canWrite}
                    onChange={() => {
                      setCurrencyMode(option.value);
                      setNotice(null);
                    }}
                    className="mt-1"
                  />
                  <span>
                    <span className="block text-sm font-semibold text-admin-fg-default">{option.title}</span>
                    <span className="block text-xs text-admin-fg-muted">{option.hint}</span>
                  </span>
                </label>
              ))}
            </div>
            <p className="mt-2 text-xs text-admin-fg-muted">
              Checkout always charges what each payment method really charges; when that differs from the shown currency the buyer sees the exact amount before paying.
            </p>
            <div className="mt-4">
              <Button startIcon={<Save className="h-4 w-4" aria-hidden="true" />} onClick={() => void save('Settings saved.')} loading={saving} disabled={!canWrite}>
                Save settings
              </Button>
            </div>
          </section>

          <section className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-5" aria-labelledby="ads-sections">
            <h2 id="ads-sections" className="text-lg font-semibold text-admin-fg-default">Sections and sub-tabs</h2>
            <ul className="mt-3 divide-y divide-admin-border">
              {config.sections.map((section, sectionIndex) => (
                <li key={section.id} className="flex flex-wrap items-center gap-x-6 gap-y-2 py-3">
                  <span className="min-w-[10rem] text-sm font-semibold text-admin-fg-default">{labelFor(section.id)}</span>
                  <label className="inline-flex items-center gap-2 text-sm text-admin-fg-default">
                    <Switch
                      checked={section.visible}
                      disabled={!canWrite}
                      onCheckedChange={(checked) => updateConfig((draft) => { draft.sections[sectionIndex]!.visible = checked; })}
                      aria-label={`Show ${labelFor(section.id)}`}
                    />
                    Visible
                  </label>
                  {section.id === 'mocks' ? (
                    <label className="inline-flex items-center gap-2 text-sm text-admin-fg-default">
                      <Switch
                        checked={!config.mocksEnabled}
                        disabled={!canWrite}
                        onCheckedChange={(checked) => updateConfig((draft) => {
                          draft.mocksEnabled = !checked;
                          draft.sections[sectionIndex]!.comingSoon = checked;
                        })}
                        aria-label="Mock Exams coming soon"
                      />
                      Mock Exams: {config.mocksEnabled ? 'ON (sold)' : 'OFF / Coming soon'}
                    </label>
                  ) : null}
                  {section.subTabs.map((tab, tabIndex) => (
                    <label key={tab.id} className="inline-flex items-center gap-2 text-sm text-admin-fg-default">
                      <Switch
                        checked={tab.visible}
                        disabled={!canWrite}
                        onCheckedChange={(checked) => updateConfig((draft) => { draft.sections[sectionIndex]!.subTabs[tabIndex]!.visible = checked; })}
                        aria-label={`Show ${labelFor(tab.id)}`}
                      />
                      {labelFor(tab.id)}
                    </label>
                  ))}
                </li>
              ))}
            </ul>
            <p className="mt-2 text-xs text-admin-fg-muted">Mock Exams stay a disabled &quot;Coming soon&quot; tab with no price or checkout until they are switched ON. Save with &quot;Save featured order&quot; below.</p>
          </section>

          <section className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-5" aria-labelledby="ads-featured">
            <div className="flex flex-wrap items-start justify-between gap-3">
              <h2 id="ads-featured" className="text-lg font-semibold text-admin-fg-default">Featured catalogue</h2>
              <Badge variant={visibleCount > MAX_VISIBLE ? 'danger' : 'default'}>{visibleCount} / {MAX_VISIBLE} visible</Badge>
            </div>
            <div className="mt-3 grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
              <NativeSelect
                label="Profession"
                value={profession}
                onChange={(event) => {
                  const id = event.target.value;
                  setProfession(id);
                  if (id !== 'all' && !isPaperEligibleProfession(id) && format === 'paper') setFormat('computer');
                }}
                options={professionIds.map((id) => ({ value: id, label: labelFor(id) }))}
              />
              <NativeSelect label="Exam" value={activeFormat} onChange={(event) => setFormat(event.target.value)} options={formatOptions} />
              <NativeSelect
                label="Section"
                value={activeSection?.id ?? ''}
                onChange={(event) => {
                  setSectionId(event.target.value);
                  setSubTabId(null);
                }}
                options={config.sections.map((section) => ({ value: section.id, label: labelFor(section.id) }))}
              />
              {subTabs.length > 0 ? (
                <NativeSelect
                  label="Sub-tab"
                  value={activeSubTab ?? ''}
                  onChange={(event) => setSubTabId(event.target.value)}
                  options={subTabs.map((tab) => ({ value: tab.id, label: labelFor(tab.id) }))}
                />
              ) : null}
            </div>
            <p className="mt-2 text-xs text-admin-fg-muted">
              Only products that suit the chosen profession and exam format are shown to buyers, even when listed here. &quot;All formats&quot; lists apply when a format has no list of its own.
            </p>

            {!list || list.items.length === 0 ? (
              <p className="mt-4 text-sm text-admin-fg-muted">No products in this list yet.</p>
            ) : (
              <div className="mt-4 overflow-x-auto">
                <table className="w-full min-w-[44rem] text-left text-sm">
                  <thead>
                    <tr className="border-b border-admin-border text-xs uppercase tracking-wide text-admin-fg-muted">
                      <th scope="col" className="py-2 pr-3">Order</th>
                      <th scope="col" className="py-2 pr-3">Product</th>
                      <th scope="col" className="py-2 pr-3">Label</th>
                      <th scope="col" className="py-2 pr-3">Visible</th>
                      <th scope="col" className="py-2 pr-3"><span className="sr-only">Actions</span></th>
                    </tr>
                  </thead>
                  <tbody>
                    {list.items.map((item, index) => {
                      const known = productOptions.some((option) => option.value === `${item.kind}:${item.code}`);
                      return (
                        <tr key={`${item.kind}:${item.code}:${index}`} className="border-b border-admin-border/70">
                          <td className="py-2 pr-3 tabular-nums text-admin-fg-muted">{String(index + 1).padStart(2, '0')}</td>
                          <td className="py-2 pr-3">
                            <NativeSelect
                              aria-label={`Product ${index + 1}`}
                              value={`${item.kind}:${item.code}`}
                              disabled={!canWrite}
                              onChange={(event) => {
                                const [kind, ...rest] = event.target.value.split(':');
                                const code = rest.join(':');
                                updateList((items) => items.map((entry, i) => (i === index ? { ...entry, kind: (kind === 'addon' ? 'addon' : 'plan') as AdsProductKind, code } : entry)));
                              }}
                            >
                              {!known ? <option value={`${item.kind}:${item.code}`}>{item.code} (not in catalogue)</option> : null}
                              {productOptions.map((option) => (
                                <option key={option.value} value={option.value}>{option.label}</option>
                              ))}
                            </NativeSelect>
                          </td>
                          <td className="py-2 pr-3">
                            <NativeSelect
                              aria-label={`Label ${index + 1}`}
                              value={item.label ?? ''}
                              disabled={!canWrite}
                              onChange={(event) => {
                                const value = event.target.value as '' | AdsCardLabel;
                                updateList((items) => items.map((entry, i) => (i === index ? { ...entry, label: value || null } : entry)));
                              }}
                              options={LABEL_OPTIONS}
                            />
                          </td>
                          <td className="py-2 pr-3">
                            <Switch
                              checked={item.visible}
                              disabled={!canWrite || (!item.visible && visibleCount >= MAX_VISIBLE)}
                              onCheckedChange={(checked) => updateList((items) => items.map((entry, i) => (i === index ? { ...entry, visible: checked } : entry)))}
                              aria-label={`Show product ${index + 1}`}
                            />
                          </td>
                          <td className="py-2 pr-3">
                            <div className="flex gap-1">
                              <Button
                                variant="ghost"
                                size="icon"
                                aria-label="Move up"
                                disabled={!canWrite || index === 0}
                                onClick={() => updateList((items) => {
                                  const next = [...items];
                                  [next[index - 1], next[index]] = [next[index]!, next[index - 1]!];
                                  return next;
                                })}
                              >
                                <ArrowUp className="h-4 w-4" aria-hidden="true" />
                              </Button>
                              <Button
                                variant="ghost"
                                size="icon"
                                aria-label="Move down"
                                disabled={!canWrite || index === list.items.length - 1}
                                onClick={() => updateList((items) => {
                                  const next = [...items];
                                  [next[index], next[index + 1]] = [next[index + 1]!, next[index]!];
                                  return next;
                                })}
                              >
                                <ArrowDown className="h-4 w-4" aria-hidden="true" />
                              </Button>
                              <Button
                                variant="ghost"
                                size="icon"
                                aria-label="Remove"
                                disabled={!canWrite}
                                onClick={() => updateList((items) => items.filter((_, i) => i !== index))}
                              >
                                <Trash2 className="h-4 w-4" aria-hidden="true" />
                              </Button>
                            </div>
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            )}

            <div className="mt-4 flex flex-wrap gap-2">
              <Button
                variant="outline"
                startIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
                disabled={!canWrite || productOptions.length === 0}
                onClick={() => {
                  const first = products[0];
                  if (!first) return;
                  updateList((items) => [...items, { code: first.code, kind: first.kind, label: null, visible: visibleCount < MAX_VISIBLE }]);
                }}
              >
                Add product
              </Button>
              <Button startIcon={<Save className="h-4 w-4" aria-hidden="true" />} onClick={() => void save('Featured order saved.')} loading={saving} disabled={!canWrite || visibleCount > MAX_VISIBLE}>
                Save featured order
              </Button>
              <AlertDialog>
                <AlertDialogTrigger asChild>
                  <Button
                    variant="secondary"
                    startIcon={<RotateCcw className="h-4 w-4" aria-hidden="true" />}
                    disabled={!canWrite || !settings}
                  >
                    Reset to defaults
                  </Button>
                </AlertDialogTrigger>
                <AlertDialogContent>
                  <AlertDialogHeader>
                    <AlertDialogTitle>Replace every section and featured list with the built-in defaults?</AlertDialogTitle>
                    <AlertDialogDescription>Nothing is saved until you press Save.</AlertDialogDescription>
                  </AlertDialogHeader>
                  <AlertDialogFooter>
                    <AlertDialogCancel>Cancel</AlertDialogCancel>
                    <AlertDialogAction
                      onClick={() => {
                        if (!settings) return;
                        setConfig(clone(settings.defaults));
                        setNotice('Defaults loaded. Press "Save featured order" to apply them.');
                      }}
                    >
                      Load defaults
                    </AlertDialogAction>
                  </AlertDialogFooter>
                </AlertDialogContent>
              </AlertDialog>
            </div>
          </section>
        </>
      ) : loading ? (
        <p className="text-sm text-admin-fg-muted">Loading…</p>
      ) : null}
    </AdminPageShell>
  );
}
