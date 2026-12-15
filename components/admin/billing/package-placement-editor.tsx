'use client';

// Admin > Pricing > Storefront > Placement (owner brief 5 Dec 2026, "Package placement and admin controls").
// Chooses which storefront sections each package appears in, and its position in each. The result is saved as the LIVE
// `placements` setting: the learner pages read it on their next load, so no code change, build or deployment is needed.
// It is a display setting only: price, status, purchase eligibility, billing and access grants are never touched, and a
// draft or hidden package still does not show to learners wherever it is placed.

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ArrowDown, ArrowUp, RotateCcw, Save, Undo2, X } from 'lucide-react';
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
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { Badge } from '@/components/ui/badge';
import { InlineAlert } from '@/components/ui/alert';
import { fetchAdminCatalogPresentation, isApiError, saveAdminPlacements } from '@/lib/api';
import type {
  AdminCatalogAddOnSummary,
  AdminCatalogPlanSummary,
  CatalogPresentation,
  PackagePlacement,
} from '@/lib/catalog-presentation';
import {
  SEPARATE_AI_PACKAGES_GROUP,
  WEBSITE_PACKAGES,
  WEBSITE_SECTION_KEYS,
  buildCustomWebsitePackages,
  groupPackagesBySection,
  resolveWebsitePackageByCode,
  resolveWebsitePackageWithOverlay,
  resolveWebsiteSections,
  websitePackageNumber,
  type WebsitePackage,
  type WebsiteSectionKey,
} from '@/lib/catalog-website-packages';

const inputCls =
  'h-9 w-16 rounded-lg border border-admin-border bg-transparent px-2 text-sm text-admin-fg-default focus:outline-none focus:ring-2 focus:ring-[var(--admin-primary)] disabled:opacity-50';
const selectCls =
  'w-full max-w-md rounded-lg border border-admin-border bg-transparent px-3 py-2 text-sm text-admin-fg-default focus:outline-none focus:ring-2 focus:ring-[var(--admin-primary)] disabled:opacity-50';

/** Codes in display order, one list per section. */
type Board = Record<WebsiteSectionKey, string[]>;

interface Placeable {
  /** The key the placement is stored under. */
  code: string;
  name: string;
  label: string | null;
  /** A billing plan or add-on carries this code, so a placement can be stored for it. */
  hasRecord: boolean;
  /** Why learners cannot buy it yet (draft, hidden, archived, no billing record); null when it is on sale. */
  note: string | null;
}

interface Snapshot {
  revision: string;
  presentation: CatalogPresentation | null;
  plans: AdminCatalogPlanSummary[];
  addOns: AdminCatalogAddOnSummary[];
  catalogue: Map<string, Placeable>;
  base: Board;
}

function emptyBoard(): Board {
  const board = {} as Board;
  for (const key of WEBSITE_SECTION_KEYS) board[key] = [];
  return board;
}

function cloneBoard(board: Board): Board {
  const out = emptyBoard();
  for (const key of WEBSITE_SECTION_KEYS) out[key] = [...board[key]];
  return out;
}

function capitalise(value: string): string {
  return value === '' ? 'No status' : value.charAt(0).toUpperCase() + value.slice(1);
}

type LiveRow = { kind: 'plan'; row: AdminCatalogPlanSummary } | { kind: 'addon'; row: AdminCatalogAddOnSummary };

function findLive(codes: string[], plans: AdminCatalogPlanSummary[], addOns: AdminCatalogAddOnSummary[]): LiveRow | null {
  const wanted = codes.map((code) => code.trim().toLowerCase());
  const plan = plans.find((row) => wanted.includes(row.code.trim().toLowerCase()));
  if (plan) return { kind: 'plan', row: plan };
  const addOn = addOns.find((row) => wanted.includes(row.code.trim().toLowerCase()));
  return addOn ? { kind: 'addon', row: addOn } : null;
}

function holdNote(live: LiveRow | null): string | null {
  if (!live) return 'No billing record yet';
  const status = (live.row.status ?? '').toLowerCase();
  if (live.kind === 'plan') {
    if (live.row.isDraft || status === 'draft') return 'Draft';
    if (status !== 'active') return capitalise(status);
    return live.row.isVisible ? null : 'Hidden';
  }
  return status === 'active' ? null : capitalise(status);
}

function describePackage(pkg: WebsitePackage, plans: AdminCatalogPlanSummary[], addOns: AdminCatalogAddOnSummary[]): Placeable {
  const live = findLive([pkg.code, ...(pkg.legacyCodes ?? [])], plans, addOns);
  const number = websitePackageNumber(pkg);
  return {
    code: pkg.code,
    name: pkg.name,
    label: number === null ? null : `Package ${number}`,
    hasRecord: live !== null,
    note: holdNote(live),
  };
}

function buildSnapshot(
  plans: AdminCatalogPlanSummary[],
  addOns: AdminCatalogAddOnSummary[],
  presentation: CatalogPresentation | null,
  revision: string,
): Snapshot {
  const statics = WEBSITE_PACKAGES.map((pkg) => resolveWebsitePackageWithOverlay(pkg, presentation) ?? pkg);
  const customs = buildCustomWebsitePackages(plans, presentation, addOns);
  const catalogue = new Map<string, Placeable>();
  for (const pkg of [...statics, ...customs]) catalogue.set(pkg.code, describePackage(pkg, plans, addOns));
  // Every other plan or add-on can be placed too (a new package starts unplaced), so it is offered in the add list.
  for (const [kind, rows] of [['plan', plans], ['addon', addOns]] as const) {
    for (const row of rows as Array<AdminCatalogPlanSummary | AdminCatalogAddOnSummary>) {
      const code = row.code.trim().toLowerCase();
      if (catalogue.has(code) || resolveWebsitePackageByCode(code)) continue;
      const live: LiveRow = kind === 'plan'
        ? { kind: 'plan', row: row as AdminCatalogPlanSummary }
        : { kind: 'addon', row: row as AdminCatalogAddOnSummary };
      catalogue.set(code, { code, name: row.name, label: null, hasRecord: true, note: holdNote(live) });
    }
  }
  const grouped = groupPackagesBySection([...statics, ...customs], presentation);
  const base = emptyBoard();
  for (const key of WEBSITE_SECTION_KEYS) base[key] = (grouped.get(key) ?? []).map((pkg) => pkg.code);
  return { revision, presentation, plans, addOns, catalogue, base };
}

/** The whole board as explicit placements (a saved entry replaces the factory placement), one position per section. */
function toPlacements(board: Board, catalogue: Map<string, Placeable>): Record<string, PackagePlacement[]> {
  const out: Record<string, PackagePlacement[]> = {};
  for (const section of WEBSITE_SECTION_KEYS) {
    board[section].forEach((code, index) => {
      if (!catalogue.get(code)?.hasRecord) return;
      (out[code] ??= []).push({ section, order: index + 1 });
    });
  }
  return out;
}

interface SectionChange {
  section: WebsiteSectionKey;
  rows: Array<{ code: string; isNew: boolean; was: number | null }>;
  removed: string[];
}

function diffBoards(before: Board, after: Board): SectionChange[] {
  const changes: SectionChange[] = [];
  for (const section of WEBSITE_SECTION_KEYS) {
    const was = before[section];
    const now = after[section];
    if (was.length === now.length && was.every((code, index) => code === now[index])) continue;
    changes.push({
      section,
      rows: now.map((code) => {
        const index = was.indexOf(code);
        return { code, isNew: index < 0, was: index < 0 ? null : index + 1 };
      }),
      removed: was.filter((code) => !now.includes(code)),
    });
  }
  return changes;
}

export function PackagePlacementEditor({ canWrite = true }: { canWrite?: boolean }) {
  const [loading, setLoading] = useState(true);
  const [reloading, setReloading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [conflict, setConflict] = useState(false);
  const [saving, setSaving] = useState(false);
  const [savedAt, setSavedAt] = useState<string | null>(null);
  const [droppedCodes, setDroppedCodes] = useState<string[]>([]);
  const [snap, setSnap] = useState<Snapshot | null>(null);
  const [board, setBoard] = useState<Board>(emptyBoard);
  const aliveRef = useRef(true);

  const load = useCallback(async (initial: boolean) => {
    if (!initial) setReloading(true);
    try {
      const res = await fetchAdminCatalogPresentation();
      if (!aliveRef.current) return;
      const next = buildSnapshot(res.plans ?? [], res.addOns ?? [], res.presentation, res.revisions?.placements ?? '');
      setSnap(next);
      setBoard(next.base);
      setError(null);
      setConflict(false);
      setDroppedCodes([]);
    } catch (err) {
      if (!aliveRef.current) return;
      setError(err instanceof Error ? err.message : 'Failed to load package placement.');
    } finally {
      if (aliveRef.current) {
        setLoading(false);
        setReloading(false);
      }
    }
  }, []);

  useEffect(() => {
    aliveRef.current = true;
    return () => {
      aliveRef.current = false;
    };
  }, []);

  useEffect(() => {
    void load(true);
  }, [load]);

  const titles = useMemo(
    () => new Map(resolveWebsiteSections(snap?.presentation?.websitePackages?.sections).map((section) => [section.key, section.title])),
    [snap],
  );
  const dirty = snap !== null && JSON.stringify(board) !== JSON.stringify(snap.base);
  const changes = useMemo(() => (snap ? diffBoards(snap.base, board) : []), [snap, board]);
  const editable = canWrite && !saving;

  const placedIn = useCallback(
    (code: string) => WEBSITE_SECTION_KEYS.filter((section) => board[section].includes(code)),
    [board],
  );
  const nameOf = (code: string) => snap?.catalogue.get(code)?.name ?? code;
  const titleOf = (section: WebsiteSectionKey) => titles.get(section) ?? section;

  const moveTo = (section: WebsiteSectionKey, code: string, target: number) =>
    setBoard((current) => {
      const list = current[section].filter((item) => item !== code);
      list.splice(Math.min(Math.max(target, 0), list.length), 0, code);
      return { ...current, [section]: list };
    });
  const addTo = (section: WebsiteSectionKey, code: string) =>
    setBoard((current) => (current[section].includes(code) ? current : { ...current, [section]: [...current[section], code] }));
  const removeFrom = (section: WebsiteSectionKey, code: string) =>
    setBoard((current) => ({ ...current, [section]: current[section].filter((item) => item !== code) }));

  const persist = async (placements: Record<string, PackagePlacement[]>) => {
    if (!snap) return;
    setSaving(true);
    setError(null);
    setConflict(false);
    setDroppedCodes([]);
    try {
      const res = await saveAdminPlacements({ expectedRevision: snap.revision, placements });
      const next = buildSnapshot(snap.plans, snap.addOns, res.presentation, res.revisions?.placements ?? '');
      setSnap(next);
      setBoard(next.base);
      setDroppedCodes(res.droppedCodes ?? []);
      setSavedAt(new Date().toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' }));
    } catch (err) {
      if (isApiError(err) && (err.status === 409 || err.code === 'catalog_presentation_conflict')) {
        setConflict(true);
        setError(err.message);
      } else if (isApiError(err) && err.status === 400 && err.fieldErrors.length > 0) {
        setError(err.fieldErrors[0].message);
      } else {
        setError(err instanceof Error ? err.message : 'Failed to save package placement.');
      }
    } finally {
      setSaving(false);
    }
  };

  const handleSave = () => {
    if (snap) void persist(toPlacements(board, snap.catalogue));
  };

  const handleRestore = () => {
    void persist({});
  };

  if (loading) {
    return <div className="h-64 animate-pulse rounded-2xl border border-admin-border bg-admin-bg-page" />;
  }
  if (!snap) {
    return (
      <InlineAlert
        variant="error"
        action={
          <Button size="sm" variant="secondary" loading={reloading} onClick={() => void load(false)}>
            Try again
          </Button>
        }
      >
        {error ?? 'Package placement could not be loaded.'}
      </InlineAlert>
    );
  }

  const unplacedOptions = [...snap.catalogue.values()]
    .filter((item) => item.hasRecord && placedIn(item.code).length === 0)
    .sort((left, right) => left.name.localeCompare(right.name));

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-admin-border bg-admin-bg-page px-4 py-3">
        <div className="flex items-center gap-1 text-sm text-admin-fg-muted" aria-live="polite">
          {dirty ? (
            <span className="font-semibold text-admin-fg-default">Unsaved placement changes.</span>
          ) : savedAt ? (
            <span className="font-semibold text-admin-fg-default">Saved at {savedAt}. Live now.</span>
          ) : (
            <span>No unsaved placement changes.</span>
          )}
          <InfoTip label="About placement">
            Placement is a live setting. It appears on the learner Subscriptions and AI packages pages after a refresh, with no build or
            deployment. It never changes a price, a package&apos;s status, purchase eligibility, billing or access.
          </InfoTip>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <AlertDialog>
            <AlertDialogTrigger asChild>
              <Button variant="ghost" size="sm" disabled={!editable} startIcon={<RotateCcw className="h-4 w-4" />}>
                Restore factory placement
              </Button>
            </AlertDialogTrigger>
            <AlertDialogContent>
              <AlertDialogHeader>
                <AlertDialogTitle>Restore the factory placement of every package?</AlertDialogTitle>
                <AlertDialogDescription>
                  Each package returns to the section it was built for and any order or extra section you saved is removed. This is
                  saved immediately and changes only where packages are listed, never a price, access or checkout.
                </AlertDialogDescription>
              </AlertDialogHeader>
              <AlertDialogFooter>
                <AlertDialogCancel>Cancel</AlertDialogCancel>
                <AlertDialogAction onClick={handleRestore}>Restore placement</AlertDialogAction>
              </AlertDialogFooter>
            </AlertDialogContent>
          </AlertDialog>
          <Button variant="ghost" size="sm" onClick={() => setBoard(snap.base)} disabled={!editable || !dirty} startIcon={<Undo2 className="h-4 w-4" />}>
            Discard changes
          </Button>
          <Button size="sm" onClick={handleSave} disabled={!editable || !dirty || snap.revision === ''} startIcon={<Save className="h-4 w-4" />}>
            {saving ? 'Saving...' : 'Save placement'}
          </Button>
        </div>
      </div>

      {!canWrite ? <InlineAlert variant="warning">Read-only billing access: saving is disabled.</InlineAlert> : null}

      {error ? (
        <InlineAlert
          variant={conflict ? 'warning' : 'error'}
          action={
            conflict || snap.revision === '' ? (
              <Button size="sm" variant="secondary" loading={reloading} onClick={() => void load(false)}>
                Reload latest
              </Button>
            ) : undefined
          }
        >
          {error}
          {conflict ? ' Your edits are still on screen; reloading replaces them with the latest saved placement.' : ''}
        </InlineAlert>
      ) : null}

      {droppedCodes.length > 0 ? (
        <InlineAlert variant="info" live="polite">
          Saved. These codes have no billing record, so their placement was not stored: {droppedCodes.join(', ')}.
        </InlineAlert>
      ) : null}

      <p className="text-sm text-admin-fg-muted">
        Choose the sections each package appears in and its position there. A package can sit in several sections (it is the same
        product, one price and one cart line); removing it from one section leaves the others alone, and every package stays in at least
        one. A draft, hidden or archived package keeps its place but stays off the learner pages until it is published in Billing. The
        marketing website and the ads landing page keep their own lists.
      </p>

      {changes.length > 0 ? (
        <Card>
          <CardContent className="space-y-4 pt-6">
            <h2 className="text-base font-bold text-admin-fg-default">Review before saving</h2>
            <p className="text-sm text-admin-fg-muted">
              The order each changed section will have once you press Save placement. Nothing is live until then.
            </p>
            {changes.map((change) => (
              <div key={change.section} className="space-y-1">
                <h3 className="text-sm font-semibold text-admin-fg-default">{titleOf(change.section)}</h3>
                {change.rows.length > 0 ? (
                  <ol className="list-decimal space-y-0.5 ps-6 text-sm text-admin-fg-default">
                    {change.rows.map((row) => (
                      <li key={row.code}>
                        {nameOf(row.code)}
                        {row.isNew ? (
                          <Badge variant="success" className="ms-2">New here</Badge>
                        ) : null}
                        {row.was !== null && row.was !== change.rows.indexOf(row) + 1 ? (
                          <span className="ms-2 text-xs text-admin-fg-muted">was {row.was}</span>
                        ) : null}
                      </li>
                    ))}
                  </ol>
                ) : (
                  <p className="text-sm text-admin-fg-muted">No packages.</p>
                )}
                {change.removed.length > 0 ? (
                  <p className="text-sm text-admin-fg-muted">Removed here: {change.removed.map(nameOf).join(', ')}</p>
                ) : null}
              </div>
            ))}
          </CardContent>
        </Card>
      ) : null}

      {WEBSITE_SECTION_KEYS.map((section) => {
        const list = board[section];
        const addable = [...snap.catalogue.values()]
          .filter((item) => item.hasRecord && !list.includes(item.code) && placedIn(item.code).length > 0)
          .sort((left, right) => left.name.localeCompare(right.name));
        const isGroupStart = section === SEPARATE_AI_PACKAGES_GROUP.sectionKeys[0];
        return (
          <div key={section} className="space-y-3">
            {isGroupStart ? (
              <h2 className="pt-2 text-lg font-extrabold text-admin-fg-default">{SEPARATE_AI_PACKAGES_GROUP.title}</h2>
            ) : null}
            <Card>
              <CardContent className="space-y-3 pt-6">
                <div className="flex flex-wrap items-baseline justify-between gap-2">
                  <h3 className="text-base font-bold text-admin-fg-default">{titleOf(section)}</h3>
                  <span className="text-xs text-admin-fg-muted">
                    {list.length} {list.length === 1 ? 'package' : 'packages'}
                  </span>
                </div>

                {list.length === 0 ? (
                  <p className="text-sm text-admin-fg-muted">No packages in this section.</p>
                ) : (
                  <ol className="space-y-2">
                    {list.map((code, index) => {
                      const item = snap.catalogue.get(code);
                      const elsewhere = placedIn(code).filter((other) => other !== section);
                      const locked = !item?.hasRecord;
                      return (
                        <li
                          key={code}
                          className="flex flex-wrap items-center gap-2 rounded-xl border border-admin-border px-3 py-2"
                        >
                          <input
                            key={`${section}-${code}-${index}`}
                            type="number"
                            min={1}
                            max={list.length}
                            defaultValue={index + 1}
                            aria-label={`Position of ${nameOf(code)} in ${titleOf(section)}`}
                            className={inputCls}
                            disabled={!editable || locked}
                            onBlur={(event) => {
                              const target = Number(event.currentTarget.value);
                              if (Number.isInteger(target) && target !== index + 1) moveTo(section, code, target - 1);
                            }}
                            onKeyDown={(event) => {
                              if (event.key === 'Enter') event.currentTarget.blur();
                            }}
                          />
                          <div className="min-w-0 flex-1">
                            <p className="truncate text-sm font-semibold text-admin-fg-default">{nameOf(code)}</p>
                            <p className="truncate text-xs text-admin-fg-muted">
                              {code}
                              {item?.label ? ` · ${item.label}` : ''}
                              {elsewhere.length > 0 ? ` · also in ${elsewhere.map(titleOf).join(', ')}` : ''}
                            </p>
                          </div>
                          {item?.note ? <Badge variant="warning">{item.note}: not shown to learners</Badge> : null}
                          <Button
                            variant="ghost"
                            size="sm"
                            aria-label={`Move ${nameOf(code)} up`}
                            disabled={!editable || locked || index === 0}
                            onClick={() => moveTo(section, code, index - 1)}
                          >
                            <ArrowUp className="h-4 w-4" aria-hidden="true" />
                          </Button>
                          <Button
                            variant="ghost"
                            size="sm"
                            aria-label={`Move ${nameOf(code)} down`}
                            disabled={!editable || locked || index === list.length - 1}
                            onClick={() => moveTo(section, code, index + 1)}
                          >
                            <ArrowDown className="h-4 w-4" aria-hidden="true" />
                          </Button>
                          <Button
                            variant="ghost"
                            size="sm"
                            aria-label={`Remove ${nameOf(code)} from ${titleOf(section)}`}
                            title={elsewhere.length === 0 ? 'A package must stay in at least one section. Add it to another section first.' : undefined}
                            disabled={!editable || locked || elsewhere.length === 0}
                            onClick={() => removeFrom(section, code)}
                          >
                            <X className="h-4 w-4" aria-hidden="true" />
                          </Button>
                        </li>
                      );
                    })}
                  </ol>
                )}

                <div>
                  <label className="sr-only" htmlFor={`add-${section}`}>Add a package to {titleOf(section)}</label>
                  <select
                    id={`add-${section}`}
                    className={selectCls}
                    value=""
                    disabled={!editable}
                    onChange={(event) => {
                      if (event.target.value) addTo(section, event.target.value);
                    }}
                  >
                    <option value="">Add a package to this section...</option>
                    {addable.length > 0 ? (
                      <optgroup label="Already shown in another section">
                        {addable.map((item) => (
                          <option key={item.code} value={item.code}>{item.name} ({item.code})</option>
                        ))}
                      </optgroup>
                    ) : null}
                    {unplacedOptions.filter((item) => !list.includes(item.code)).length > 0 ? (
                      <optgroup label="Not shown anywhere yet">
                        {unplacedOptions.filter((item) => !list.includes(item.code)).map((item) => (
                          <option key={item.code} value={item.code}>
                            {item.name} ({item.code}){item.note ? ` - ${item.note}` : ''}
                          </option>
                        ))}
                      </optgroup>
                    ) : null}
                  </select>
                </div>
              </CardContent>
            </Card>
          </div>
        );
      })}
    </div>
  );
}
