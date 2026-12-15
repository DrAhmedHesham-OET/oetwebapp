'use client';

import { useState, type ReactNode } from 'react';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { readErrorMessage } from '@/lib/read-error-message';
import {
  setPlacementPackEnabled,
  type PlacementExposure,
  type PlacementInventory,
  type PlacementKeyAudit,
  type PlacementKeyAuditSlots,
  type PlacementKeyAuditSummary,
  type PlacementKeyAuditWords,
  type PlacementListeningVoices,
  type PlacementPack,
  type PlacementSpeakingForms,
  type PlacementWritingForms,
} from '@/lib/api/admin-placement';

/**
 * Item-bank detail for Admin > Placement (closure specification, section 12): the
 * module x band x sub-skill x task type counts and the flags the owner asked for -
 * empty cells, thin cells, duplicated constructs, repeated or over-represented
 * topics, missing parallel forms and the Listening voice gap. Every rule comes from
 * the server (`inventory.thresholds`); nothing here is generated or changes what is
 * served.
 */

export const PLACEMENT_BANDS = ['Pre-A1', 'A1', 'A2', 'B1', 'B2', 'C1', 'C2'] as const;

/** Used only by a server that predates `subskill_keys`. */
const FALLBACK_SUBSKILLS: Record<'RD' | 'LSN', readonly string[]> = {
  RD: ['detail', 'gist', 'inference', 'cohesion', 'synthesis', 'stance'],
  LSN: ['detail', 'gist', 'inference', 'attitude', 'discourse', 'synthesis'],
};

const MODULE_ORDER = ['LS', 'RD', 'LSN', 'SPK', 'WRT'] as const;
const MODULE_LABEL: Record<string, string> = {
  LS: 'Language Systems',
  RD: 'Reading',
  LSN: 'Listening',
  SPK: 'Speaking',
  WRT: 'Writing',
};
/** Rows a findings list shows before "Show all". */
const COLLAPSED_ROWS = 6;

type CellVariant = 'danger' | 'warning' | 'slate';

function moduleRank(module: string): number {
  const index = (MODULE_ORDER as readonly string[]).indexOf(module);
  return index === -1 ? MODULE_ORDER.length : index;
}

function moduleLabel(module: string): string {
  return MODULE_LABEL[module] ?? module;
}

/** Speaking and Writing cells are keyed by route, not by CEFR band. */
function isProductive(module: string): boolean {
  return module === 'SPK' || module === 'WRT';
}

function percent(share: number): string {
  return `${Math.round(share * 100)}%`;
}

/** "A2 x2, B1 x1": known bands in CEFR order first, then any other key. */
function bandsText(bands: Record<string, number>): string {
  const known: readonly string[] = PLACEMENT_BANDS;
  const keys = Object.keys(bands).filter((key) => bands[key] > 0);
  keys.sort((a, b) => {
    const left = known.indexOf(a);
    const right = known.indexOf(b);
    return (left === -1 ? known.length : left) - (right === -1 ? known.length : right) || a.localeCompare(b);
  });
  return keys.map((key) => `${key} ×${bands[key]}`).join(', ');
}

/* ───────────────────────── Band matrices ───────────────────────── */

function BandMatrix({
  title,
  rowHeader,
  rows,
  count,
  variantFor,
}: {
  title: string;
  rowHeader: string;
  rows: readonly string[];
  count: (row: string, band: string) => number;
  variantFor: (row: string, value: number) => CellVariant;
}) {
  return (
    <div className="overflow-x-auto">
      <p className="mb-1 text-xs font-medium text-muted">{title}</p>
      <table className="w-full min-w-[640px] border-collapse text-sm">
        <caption className="sr-only">{title}</caption>
        <thead>
          <tr className="border-b border-border text-left text-xs text-muted">
            <th scope="col" className="py-1.5 pr-3 font-medium">{rowHeader}</th>
            {PLACEMENT_BANDS.map((band) => (
              <th key={band} scope="col" className="px-2 py-1.5 text-center font-medium">{band}</th>
            ))}
            <th scope="col" className="px-2 py-1.5 text-center font-medium">Total</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => {
            const values = PLACEMENT_BANDS.map((band) => count(row, band));
            const total = values.reduce((sum, value) => sum + value, 0);
            return (
              <tr key={row} className="border-b border-border last:border-0">
                <th scope="row" className="py-1.5 pr-3 text-left font-medium capitalize text-navy">{row}</th>
                {PLACEMENT_BANDS.map((band, index) => (
                  <td key={band} className="px-2 py-1.5 text-center">
                    <Badge variant={variantFor(row, values[index])}>{values[index]}</Badge>
                  </td>
                ))}
                <td className="px-2 py-1.5 text-center font-medium text-navy">{total}</td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

function SubskillMatrix({ inventory, moduleKey }: { inventory: PlacementInventory; moduleKey: 'RD' | 'LSN' }) {
  const byBand = inventory.subskillMatrix[moduleKey];
  if (!byBand) return null;

  const serverKeys = inventory.subskillKeys[moduleKey];
  const keys: readonly string[] = serverKeys && serverKeys.length > 0 ? serverKeys : FALLBACK_SUBSKILLS[moduleKey];
  const extra = new Set<string>();
  let hasUnmapped = false;
  for (const band of Object.keys(byBand)) {
    for (const key of Object.keys(byBand[band])) {
      if (key === 'unmapped') {
        if (byBand[band][key] > 0) hasUnmapped = true;
      } else if (!keys.includes(key)) {
        extra.add(key);
      }
    }
  }
  const rows = [...keys, ...Array.from(extra), ...(hasUnmapped ? ['unmapped'] : [])];

  return (
    <BandMatrix
      title={`${moduleKey === 'RD' ? 'Reading' : 'Listening'} items by sub-skill and band (operational, zero shown)`}
      rowHeader="Sub-skill"
      rows={rows}
      count={(row, band) => byBand[band]?.[row] ?? 0}
      variantFor={(row, value) =>
        row === 'unmapped'
          ? value > 0
            ? 'warning'
            : 'slate'
          : value === 0
            ? 'danger'
            : value < inventory.thresholds.thinSubskillItems
              ? 'warning'
              : 'slate'
      }
    />
  );
}

/** Language Systems: the grammar / vocabulary / unlabelled split by band (diagnostic only). */
function LanguageSystemsSplit({ inventory }: { inventory: PlacementInventory }) {
  const hasUnlabelled = Object.values(inventory.lsConstructs).some((cell) => (cell.unlabelled ?? 0) > 0);
  const rows = hasUnlabelled ? ['grammar', 'vocabulary', 'unlabelled'] : ['grammar', 'vocabulary'];
  return (
    <BandMatrix
      title="Language Systems items by construct and band (operational; diagnostic only, never a fifth skill)"
      rowHeader="Construct"
      rows={rows}
      count={(row, band) => inventory.lsConstructs[band]?.[row] ?? 0}
      variantFor={(row, value) => (row === 'unlabelled' && value > 0 ? 'warning' : 'slate')}
    />
  );
}

function TaskTypeMatrix({ inventory, moduleKey }: { inventory: PlacementInventory; moduleKey: 'LS' | 'RD' | 'LSN' }) {
  const byBand = inventory.taskTypeMatrix[moduleKey];
  if (!byBand) return null;
  const types = new Set<string>();
  for (const band of Object.keys(byBand)) {
    for (const type of Object.keys(byBand[band])) types.add(type);
  }
  const rows = Array.from(types).sort((a, b) => a.localeCompare(b));
  if (rows.length === 0) return null;
  return (
    <BandMatrix
      title={`${moduleLabel(moduleKey)} items by task type and band (operational)`}
      rowHeader="Task type"
      rows={rows}
      count={(row, band) => byBand[band]?.[row] ?? 0}
      variantFor={() => 'slate'}
    />
  );
}

/* ───────────────────────── Findings ───────────────────────── */

/**
 * One findings list, grouped by module, collapsed behind "Show all" once it is longer
 * than `limit` rows.
 */
function FindingSection<T extends { module: string }>({
  title,
  items,
  renderItem,
  limit = COLLAPSED_ROWS,
}: {
  title: string;
  items: T[];
  renderItem: (item: T) => ReactNode;
  limit?: number;
}) {
  const [expanded, setExpanded] = useState(false);

  if (items.length === 0) {
    return <p className="text-xs text-muted">{title}: none.</p>;
  }

  const sorted = [...items].sort((a, b) => moduleRank(a.module) - moduleRank(b.module));
  const shown = expanded ? sorted : sorted.slice(0, limit);
  const groups: Array<{ module: string; rows: T[] }> = [];
  for (const item of shown) {
    const last = groups[groups.length - 1];
    if (last && last.module === item.module) last.rows.push(item);
    else groups.push({ module: item.module, rows: [item] });
  }

  return (
    <div>
      <p className="mb-1 text-xs font-medium text-muted">
        {title} ({items.length})
      </p>
      <div className="space-y-2">
        {groups.map((group, groupIndex) => (
          <div key={`${group.module}-${groupIndex}`}>
            <p className="text-xs font-medium text-navy">
              {moduleLabel(group.module)}{' '}
              <span className="font-normal text-muted">
                ({sorted.filter((item) => item.module === group.module).length})
              </span>
            </p>
            <ul className="mt-0.5 space-y-0.5 text-xs text-muted">
              {group.rows.map((item, index) => (
                <li key={`${group.module}-${index}`}>{renderItem(item)}</li>
              ))}
            </ul>
          </div>
        ))}
      </div>
      {sorted.length > limit ? (
        <Button
          variant="ghost"
          size="xs"
          className="mt-1"
          aria-expanded={expanded}
          onClick={() => setExpanded((current) => !current)}
        >
          {expanded ? 'Show fewer' : `Show all ${sorted.length}`}
        </Button>
      ) : null}
    </div>
  );
}

function Findings({ inventory }: { inventory: PlacementInventory }) {
  const rules = inventory.thresholds;
  return (
    <section aria-label="Inventory findings" className="space-y-3">
      <div className="flex items-center gap-2">
        <p className="text-xs font-semibold uppercase tracking-wide text-muted">Findings</p>
        <InfoTip label="About the inventory findings" className="h-7 w-7">
          Server rules. Thin band: fewer than {rules.thinBandItems} operational items at a band. Thin sub-skill: fewer
          than {rules.thinSubskillItems} but not zero. Parallel forms: a band needs {rules.parallelBlockItems} items per
          block and {rules.requiredParallelForms} non-overlapping forms for a retest; a Speaking or Writing route needs{' '}
          {rules.requiredParallelForms} tasks of each type. Duplicated construct: {rules.repeatedConstructTotal} or more
          items, or {rules.repeatedConstructPerBand} in one band. Repeated topic: {rules.repeatedTopicMin} or more uses
          or {percent(rules.repeatedTopicShare)} of a module. Over-represented domain: {percent(rules.overRepresentedShare)}{' '}
          or more of a module. Nothing here changes what is served.
        </InfoTip>
      </div>
      <div className="grid gap-4 lg:grid-cols-2">
        <FindingSection
          title="Empty cells"
          items={inventory.emptyCells}
          renderItem={(cell) => (
            <>
              <span className="font-medium text-navy">
                {isProductive(cell.module) ? `Route ${cell.band}` : cell.band}
                {cell.subskill ? ` · ${cell.subskill}` : ''}
                {cell.taskType ? ` · ${cell.taskType}` : ''}
              </span>:{' '}
              no operational item
            </>
          )}
        />
        <FindingSection
          title="Thin cells to expand with quality-controlled parallel forms"
          items={inventory.thinCells}
          renderItem={(thin) => (
            <>
              <span className="font-medium text-navy">
                {thin.band}
                {thin.subskill ? ` · ${thin.subskill}` : ''}
              </span>:{' '}
              {thin.count} · {thin.reason}
            </>
          )}
        />
        <FindingSection
          title="Parallel forms missing"
          items={inventory.parallelForms}
          renderItem={(gap) => (
            <>
              <span className="font-medium text-navy">
                {gap.route ? `Route ${gap.route}` : gap.band ?? 'All'}
                {gap.taskType ? ` · ${gap.taskType}` : ''}
              </span>:{' '}
              {gap.forms} of {gap.required} forms ({gap.count} {isProductive(gap.module) ? 'tasks' : 'items'}) ·{' '}
              {gap.reason}
            </>
          )}
        />
        <FindingSection
          title="Duplicated constructs"
          items={inventory.duplicatedConstructs}
          renderItem={(duplicate) => (
            <>
              <span className="font-medium text-navy">{duplicate.value}</span> (
              {duplicate.kind === 'evidence_focus' ? 'evidence focus' : duplicate.kind || 'construct'}):{' '}
              {duplicate.count} items{bandsText(duplicate.bands) ? ` · ${bandsText(duplicate.bands)}` : ''}
            </>
          )}
        />
        <FindingSection
          title="Repeated topic families"
          items={inventory.repeatedTopics}
          renderItem={(topic) => (
            <>
              <span className="font-medium text-navy">{topic.topicFamily}</span>: {topic.count} of {topic.total}{' '}
              {topic.unit} ({percent(topic.share)})
            </>
          )}
        />
        <FindingSection
          title="Over-represented domains"
          items={inventory.overRepresented}
          renderItem={(domain) => (
            <>
              <span className="font-medium text-navy">{domain.domain}</span>: {domain.count} of {domain.total}{' '}
              {domain.unit} ({percent(domain.share)})
            </>
          )}
        />
      </div>
    </section>
  );
}

function ListeningVoicesBlock({ voices }: { voices: PlacementListeningVoices | null }) {
  if (!voices) return null;
  const configurations = Object.entries(voices.speakerConfigurations).sort((a, b) => a[0].localeCompare(b[0]));
  const accents = Object.entries(voices.accents).sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]));
  return (
    <div className="space-y-1">
      <div className="flex flex-wrap items-center gap-2">
        <p className="text-xs font-medium text-muted">Listening voices and accents</p>
        <Badge variant={voices.accentTracked ? 'success' : 'warning'}>
          {voices.accentTracked ? 'Accent tracked' : 'Accent not tracked'}
        </Badge>
      </div>
      <p className="text-xs text-muted">
        {voices.stimuli} stimuli
        {configurations.length > 0 ? ` · ${configurations.map(([label, count]) => `${label} ×${count}`).join(' · ')}` : ''}
        {voices.pendingVariants > 0 ? ` · ${voices.pendingVariants} accent clip${voices.pendingVariants === 1 ? '' : 's'} waiting for review` : ''}
      </p>
      {accents.length > 0 ? (
        <p className="text-xs text-muted">
          Accents with an approved clip: {accents.map(([label, count]) => `${label} ×${count}`).join(' · ')}
        </p>
      ) : null}
      {voices.note ? <p className="text-xs text-muted">{voices.note}</p> : null}
    </div>
  );
}

/* ───────────────────────── Content packs, Writing sets, exposure ───────────────────────── */

const REVIEW_LABEL: Record<string, string> = {
  pending: 'Pending',
  author_checked: 'Author checked',
  passed: 'Passed',
  owner_approved: 'Owner approved',
  not_applicable: 'Not applicable',
};

function reviewLabel(value: string): string {
  return REVIEW_LABEL[value] ?? value.replace(/_/g, ' ');
}

function reviewVariant(value: string): 'success' | 'warning' | 'slate' {
  if (value === 'passed' || value === 'owner_approved') return 'success';
  if (value === 'not_applicable') return 'slate';
  return 'warning';
}

const PACK_COUNT_LABELS: ReadonlyArray<readonly [string, string]> = [
  ['LS', 'Language Systems items'],
  ['RD', 'Reading items'],
  ['RD_stimuli', 'Reading texts'],
  ['LSN', 'Listening items'],
  ['LSN_stimuli', 'Listening clips'],
  ['WRT', 'Writing tasks'],
  ['SPK', 'Speaking tasks'],
];

function packCountsText(counts: Record<string, number>): string {
  return PACK_COUNT_LABELS.filter(([key]) => (counts[key] ?? 0) > 0)
    .map(([key, label]) => `${counts[key]} ${label}`)
    .join(' · ');
}

/**
 * New questions and Writing task sets live in packs, apart from the approved pilot bank. Each pack is checked
 * as a whole when the server starts; one problem skips the whole pack and the reasons are shown here, while
 * the pilot bank keeps serving. Switching a pack off stops NEW attempts receiving its content.
 */
function ContentPacksBlock({ packs, onChanged }: { packs: PlacementPack[]; onChanged?: () => void }) {
  const [busyId, setBusyId] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  if (packs.length === 0) {
    return <p className="text-xs text-muted">Content packs: none listed.</p>;
  }

  const toggle = async (pack: PlacementPack) => {
    setBusyId(pack.packId);
    setError(null);
    try {
      await setPlacementPackEnabled(pack.packId, !pack.enabled);
      onChanged?.();
    } catch (err) {
      setError(readErrorMessage(err, 'Could not change the content pack.'));
    } finally {
      setBusyId(null);
    }
  };

  return (
    <section aria-label="Content packs" className="space-y-2">
      <div className="flex items-center gap-2">
        <p className="text-xs font-semibold uppercase tracking-wide text-muted">Content packs</p>
        <InfoTip label="About content packs" className="h-7 w-7">
          New questions and Writing task sets are kept apart from the approved pilot bank. A pack is checked as a
          whole when the server starts; if anything is wrong the whole pack is skipped, the reasons are shown here and
          the pilot bank keeps serving. Switching a pack off stops NEW attempts from receiving its content; an
          attempt already in progress keeps the content it started with. Every pack is pilot content until an expert
          signs it off.
        </InfoTip>
      </div>
      {error ? (
        <p role="alert" className="text-xs text-danger-strong">
          {error}
        </p>
      ) : null}
      <ul className="space-y-2">
        {packs.map((pack) => {
          const loaded = pack.status === 'loaded';
          return (
            <li key={pack.packId} className="space-y-1.5 rounded-lg border border-border p-3">
              <div className="flex flex-wrap items-center gap-2">
                <p className="text-sm font-medium text-navy">{pack.title || pack.packId}</p>
                <Badge variant={loaded ? 'success' : 'danger'}>{loaded ? 'Loaded' : 'Skipped'}</Badge>
                {loaded ? <Badge variant={pack.enabled ? 'success' : 'warning'}>{pack.enabled ? 'On' : 'Switched off'}</Badge> : null}
                <span className="font-mono text-xs text-muted">{pack.packId}</span>
              </div>
              {pack.purpose ? <p className="text-xs text-muted">{pack.purpose}</p> : null}
              {packCountsText(pack.counts) ? <p className="text-xs text-muted">{packCountsText(pack.counts)}</p> : null}
              <p className="text-xs text-muted">
                {pack.author ? `Authored by ${pack.author}` : 'Author not recorded'}
                {pack.authored ? ` on ${pack.authored}` : ''}
              </p>
              <div className="flex flex-wrap items-center gap-1.5 text-xs text-muted">
                <span>Review:</span>
                <Badge variant={reviewVariant(pack.review.keyRationale)}>Keys and rationale · {reviewLabel(pack.review.keyRationale)}</Badge>
                <Badge variant={reviewVariant(pack.review.biasCultural)}>Bias and culture · {reviewLabel(pack.review.biasCultural)}</Badge>
                <Badge variant={reviewVariant(pack.review.audioQc)}>Audio QC · {reviewLabel(pack.review.audioQc)}</Badge>
                <Badge variant={reviewVariant(pack.review.expertSignoff)}>Expert sign-off · {reviewLabel(pack.review.expertSignoff)}</Badge>
              </div>
              {pack.review.notes ? <p className="text-xs text-muted">{pack.review.notes}</p> : null}
              {pack.problems.length > 0 ? (
                <ul className="list-disc space-y-0.5 pl-5 text-xs text-danger-strong">
                  {pack.problems.map((problem, index) => (
                    <li key={`${pack.packId}-problem-${index}`}>{problem}</li>
                  ))}
                </ul>
              ) : null}
              {loaded ? (
                <Button
                  variant="outline"
                  size="xs"
                  disabled={busyId === pack.packId}
                  onClick={() => void toggle(pack)}
                >
                  {busyId === pack.packId ? 'Saving…' : pack.enabled ? 'Switch off for new attempts' : 'Switch on for new attempts'}
                </Button>
              ) : null}
            </li>
          );
        })}
      </ul>
    </section>
  );
}

function WritingFormsBlock({ forms }: { forms: PlacementWritingForms[] }) {
  if (forms.length === 0) return null;
  return (
    <div className="space-y-1">
      <p className="text-xs font-medium text-muted">Writing task sets per route (a retest is served a set it has not met)</p>
      <ul className="grid gap-x-6 gap-y-0.5 text-xs text-muted sm:grid-cols-2 lg:grid-cols-3">
        {forms.map((row) => (
          <li key={row.route}>
            <span className="font-medium text-navy">{row.route}</span>:{' '}
            {row.sets.length === 0
              ? 'no set'
              : row.sets.map((set) => `set ${set.form} (${set.tasks} tasks${set.packId ? `, pack ${set.packId}` : ''})`).join(' · ')}
          </li>
        ))}
      </ul>
    </div>
  );
}

function SpeakingFormsBlock({ forms }: { forms: PlacementSpeakingForms[] }) {
  if (forms.length === 0) return null;
  return (
    <div className="space-y-1">
      <p className="text-xs font-medium text-muted">
        Speaking task sets per route (a retest is asked a set it has not met; a set is offered once every heard prompt has
        an approved clip)
      </p>
      <ul className="grid gap-x-6 gap-y-0.5 text-xs text-muted sm:grid-cols-2 lg:grid-cols-3">
        {forms.map((row) => (
          <li key={row.route}>
            <span className="font-medium text-navy">{row.route}</span>:{' '}
            {row.sets.length === 0
              ? 'no set'
              : row.sets
                  .map(
                    (set) =>
                      `set ${set.form} (${set.tasks} tasks${set.packId ? `, pack ${set.packId}` : ''}${
                        set.waitingForAudio > 0 ? `, ${set.waitingForAudio} waiting for audio` : ''
                      })`,
                  )
                  .join(' · ')}
          </li>
        ))}
      </ul>
    </div>
  );
}

function ExposureBlock({ exposure }: { exposure: PlacementExposure | null }) {
  if (!exposure) return null;
  return (
    <div className="space-y-1">
      <div className="flex flex-wrap items-center gap-2">
        <p className="text-xs font-medium text-muted">Item exposure (attempts in the last 60 days)</p>
        {exposure.hot.length > 0 ? (
          <Badge variant="warning">{exposure.hot.length} hot</Badge>
        ) : (
          <Badge variant="slate">No hot items</Badge>
        )}
      </div>
      <p className="text-xs text-muted">
        {exposure.sessions} attempts counted · {exposure.items} items · {exposure.neverServed} never served
        {exposure.refreshedAt ? ` · refreshed ${new Date(exposure.refreshedAt).toLocaleString()}` : ' · not refreshed yet'}.
        Selection already serves the least exposed item first. An item met by {percent(exposure.hotShare)} or more of
        the attempts (once {exposure.hotMinSessions} attempts back the figure) is hot: its band needs more parallel
        items.
      </p>
      {exposure.top.length > 0 && exposure.sessions > 0 ? (
        <ul className="text-xs text-muted">
          {exposure.top.slice(0, 5).map((item) => (
            <li key={item.itemId}>
              <span className="font-mono text-navy">{item.itemId}</span> · {item.band} · met in {item.count} attempts (
              {percent(item.share)})
              {item.packId ? ` · pack ${item.packId}` : ''}
            </li>
          ))}
        </ul>
      ) : null}
    </div>
  );
}

/* ───────────────────────── Question bank audit ───────────────────────── */

const KEY_AUDIT_REASON_LABEL: Record<string, string> = {
  no_key: 'No recorded key',
  key_not_in_options: 'Recorded key is not one of the options',
  duplicate_options: 'Two options read the same',
  option_count_out_of_range: 'Fewer than 3 or more than 5 options',
  key_much_longer: 'Key is much longer than the other options',
  hedge_cue: 'Key is the only cautious option',
  absolute_cue: 'Key is the only option without an extreme word',
  form_inconsistent: 'Options differ in capital letter or full stop',
};

function keyAuditReason(code: string): string {
  return KEY_AUDIT_REASON_LABEL[code] ?? code.replace(/_/g, ' ');
}

function auditCount(value: number, variant: CellVariant): ReactNode {
  return <Badge variant={value > 0 ? variant : 'slate'}>{value}</Badge>;
}

function auditPositionCell(slots: PlacementKeyAuditSlots, minItems: number): ReactNode {
  if (slots.keyed === 0) return 'Not measured';
  return (
    <>
      <span className="text-navy">{percent(slots.maxShare)}</span> in position {slots.maxSlot}
      <span className="block">fair {percent(slots.expectedShare)}</span>
      {slots.flagged ? (
        <Badge variant="warning">Over limit</Badge>
      ) : slots.keyed < minItems ? (
        <span className="block">few items</span>
      ) : null}
    </>
  );
}

function auditWordsCell(words: PlacementKeyAuditWords): ReactNode {
  if (words.keysConsidered === 0) return 'Not measured';
  return (
    <>
      <span className="text-navy">{percent(words.keyRate)}</span> / {percent(words.distractorRate)}
      <span className="block">{words.keysConsidered} keys read</span>
    </>
  );
}

function KeyAuditTable({
  title,
  rowHeader,
  rows,
  slotMinItems,
}: {
  title: string;
  rowHeader: string;
  rows: ReadonlyArray<{ key: string; label: string; summary: PlacementKeyAuditSummary }>;
  slotMinItems: number;
}) {
  return (
    <div className="overflow-x-auto">
      <p className="mb-1 text-xs font-medium text-muted">{title}</p>
      <table className="w-full min-w-[880px] border-collapse text-sm">
        <caption className="sr-only">{title}</caption>
        <thead>
          <tr className="border-b border-border text-left text-xs text-muted">
            <th scope="col" className="py-1.5 pr-3 font-medium">{rowHeader}</th>
            <th scope="col" className="px-2 py-1.5 text-center font-medium">Items</th>
            <th scope="col" className="px-2 py-1.5 font-medium">Key position</th>
            <th scope="col" className="px-2 py-1.5 font-medium">Key is the longest</th>
            <th scope="col" className="px-2 py-1.5 font-medium">Key near average length</th>
            <th scope="col" className="px-2 py-1.5 font-medium">Cautious words, key / wrong</th>
            <th scope="col" className="px-2 py-1.5 font-medium">Extreme words, key / wrong</th>
            <th scope="col" className="px-2 py-1.5 font-medium">Missing</th>
            <th scope="col" className="px-2 py-1.5 font-medium">Problems</th>
          </tr>
        </thead>
        <tbody>
          {rows.map(({ key, label, summary }) => (
            <tr key={key} className="border-b border-border align-top last:border-0">
              <th scope="row" className="py-1.5 pr-3 text-left font-medium text-navy">{label}</th>
              <td className="px-2 py-1.5 text-center font-medium text-navy">{summary.items}</td>
              <td className="px-2 py-1.5 text-xs text-muted">{auditPositionCell(summary.keySlots, slotMinItems)}</td>
              <td className="px-2 py-1.5 text-xs text-muted">
                {summary.keyLength.measured === 0 ? (
                  'Not measured'
                ) : (
                  <>
                    <span className="text-navy">{percent(summary.keyLength.longestRate)}</span>
                    <span className="block">fair {percent(summary.keyLength.longestExpectedRate)}</span>
                    {summary.keyLength.muchLonger > 0 ? (
                      <span className="block">{summary.keyLength.muchLonger} much longer</span>
                    ) : null}
                  </>
                )}
              </td>
              <td className="px-2 py-1.5 text-xs text-muted">
                {summary.keyLength.measured === 0 ? 'Not measured' : percent(summary.keyLength.nearMeanRate)}
              </td>
              <td className="px-2 py-1.5 text-xs text-muted">{auditWordsCell(summary.hedge)}</td>
              <td className="px-2 py-1.5 text-xs text-muted">{auditWordsCell(summary.absolute)}</td>
              <td className="px-2 py-1.5 text-xs text-muted">
                <span className="block">Rationale {auditCount(summary.missingRationale, 'warning')}</span>
                <span className="block">Tag {auditCount(summary.missingTag, 'warning')}</span>
              </td>
              <td className="px-2 py-1.5 text-xs text-muted">
                <span className="block">Broken {auditCount(summary.structuralProblems, 'danger')}</span>
                <span className="block">Form {auditCount(summary.formInconsistent, 'warning')}</span>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/**
 * The question bank audit (specification Q-01 / Q-02): where the correct answers sit, how often the key is the
 * longest or the only cautious or extreme-worded option, and which items break the bank's own rules. A screen of
 * the text computed by the server from the loaded bank; not an expert review and not a calibration.
 */
function KeyAuditBlock({ audit }: { audit: PlacementKeyAudit | null }) {
  if (!audit) {
    return <p className="text-xs text-muted">Question bank audit: not available from this server.</p>;
  }
  const { thresholds, scope } = audit;
  const moduleRows = audit.modules
    .filter((entry) => entry.summary.items > 0)
    .map((entry) => ({ key: entry.module, label: moduleLabel(entry.module), summary: entry.summary }));
  const reasons = Object.entries(audit.byReason).sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]));

  return (
    <section aria-label="Question bank audit" className="space-y-3">
      <div className="flex flex-wrap items-center gap-2">
        <p className="text-xs font-semibold uppercase tracking-wide text-muted">Question bank audit</p>
        <Badge variant={audit.flaggedTotal > 0 ? 'warning' : 'success'}>{audit.flaggedTotal} flagged</Badge>
        <InfoTip label="About the question bank audit" className="h-7 w-7">
          A screen of the question text, computed on the server each time this report loads. It reads the pilot bank and
          every content pack that is switched on. It checks where the correct answers sit, how often the correct answer is
          the longest option or the only one with a cautious or an extreme word, and whether each item follows the bank&apos;s
          own rules (3 to 5 different options, a recorded key, a rationale, a sub-skill tag). &quot;Fair&quot; is what a
          random spread would give. Options are shuffled for every candidate, so a position pattern in the stored order does
          not reach a candidate. Limits: position over {percent(thresholds.slotShare)} with at least {thresholds.slotMinItems} items;
          key within {percent(thresholds.lengthTolerance)} of the average length counts as similar; a key at least{' '}
          {Math.round((thresholds.muchLongerRatio - 1) * 100)}% longer than the other options is flagged; options under{' '}
          {thresholds.minOptionWords} words are not read for word cues. All editable under Admin &gt; Settings &gt; All
          backend tunables &gt; Placement. Nothing here changes what is served.
        </InfoTip>
      </div>
      <p className="text-xs text-muted">
        {scope.items} items audited: {scope.pilotItems} pilot
        {scope.packItems > 0 ? `, ${scope.packItems} from ${scope.packs.join(', ')}` : ''}.
        {audit.flaggedItems.length < audit.flaggedTotal
          ? ` The ${audit.flaggedItems.length} most flagged of ${audit.flaggedTotal} are listed.`
          : ''}
      </p>

      {moduleRows.length > 0 ? (
        <KeyAuditTable
          title="Answer cues and item checks by module (stored option order)"
          rowHeader="Module"
          rows={moduleRows}
          slotMinItems={thresholds.slotMinItems}
        />
      ) : null}

      {audit.modules
        .filter((entry) => entry.bands.length > 0)
        .map((entry) => (
          <details key={entry.module} className="rounded-lg border border-border p-3">
            <summary className="cursor-pointer text-xs font-medium text-navy">
              {moduleLabel(entry.module)} by CEFR band
            </summary>
            <div className="mt-2">
              <KeyAuditTable
                title={`${moduleLabel(entry.module)} answer cues and item checks by band`}
                rowHeader="Band"
                rows={entry.bands.map((band) => ({ key: band.band ?? 'all', label: band.band ?? 'All', summary: band }))}
                slotMinItems={thresholds.slotMinItems}
              />
            </div>
          </details>
        ))}

      {reasons.length > 0 ? (
        <p className="text-xs text-muted">
          Flags by reason:{' '}
          {reasons.map(([code, count]) => `${keyAuditReason(code)} ×${count}`).join(' · ')}
        </p>
      ) : null}

      <FindingSection
        title="Most flagged items"
        items={audit.flaggedItems}
        renderItem={(flag) => (
          <>
            <span className="font-mono text-navy">{flag.itemId}</span> · {flag.band}
            {flag.packId ? ` · pack ${flag.packId}` : ''}: {flag.reasons.map(keyAuditReason).join('; ')}
          </>
        )}
      />

      <div className="space-y-1">
        <p className="text-xs font-medium text-muted">What this audit cannot tell you</p>
        <ul className="list-disc space-y-0.5 pl-5 text-xs text-muted">
          {audit.limitations.map((line, index) => (
            <li key={index}>{line}</li>
          ))}
        </ul>
      </div>
    </section>
  );
}

/** Everything below the headline band table: matrices, findings, packs, Writing and Speaking sets, exposure and the voice gap. */
export function InventoryDetails({
  inventory,
  onChanged,
}: {
  inventory: PlacementInventory;
  /** Called after an admin switches a content pack, so the page reloads the inventory. */
  onChanged?: () => void;
}) {
  const lsHasData = Object.keys(inventory.lsConstructs).length > 0;
  return (
    <div className="space-y-4">
      <SubskillMatrix inventory={inventory} moduleKey="RD" />
      <SubskillMatrix inventory={inventory} moduleKey="LSN" />
      {lsHasData ? (
        <LanguageSystemsSplit inventory={inventory} />
      ) : (
        <TaskTypeMatrix inventory={inventory} moduleKey="LS" />
      )}
      <TaskTypeMatrix inventory={inventory} moduleKey="RD" />
      <TaskTypeMatrix inventory={inventory} moduleKey="LSN" />
      <Findings inventory={inventory} />
      <ContentPacksBlock packs={inventory.packs} onChanged={onChanged} />
      <WritingFormsBlock forms={inventory.writingForms} />
      <SpeakingFormsBlock forms={inventory.speakingForms} />
      <ExposureBlock exposure={inventory.exposure} />
      <KeyAuditBlock audit={inventory.keyAudit} />
      <ListeningVoicesBlock voices={inventory.listeningVoices} />
    </div>
  );
}

/* ───────────────────────── CSV export ───────────────────────── */

// The first six columns are the original layout; the rest carry the closure-brief sections.
const CSV_HEADER = [
  'section',
  'module_or_route',
  'band_or_task_type',
  'total',
  'active',
  'inactive',
  'sub_key',
  'task_type',
  'share',
  'note',
];

type CsvRow = Array<string | number>;

function csvCell(value: string | number): string {
  const text = String(value);
  return /[",\r\n]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text;
}

function csvRow(
  section: string,
  moduleOrRoute: string,
  bandOrType: string,
  values: {
    total?: number;
    active?: number;
    inactive?: number;
    subKey?: string | null;
    taskType?: string | null;
    share?: number;
    note?: string;
  } = {},
): CsvRow {
  return [
    section,
    moduleOrRoute,
    bandOrType,
    values.total ?? '',
    values.active ?? '',
    values.inactive ?? '',
    values.subKey ?? '',
    values.taskType ?? '',
    values.share ?? '',
    values.note ?? '',
  ];
}

/** Every section of the inventory as flat rows. For Speaking / Writing the band column of a finding holds the route. */
export function buildInventoryCsvRows(inventory: PlacementInventory): CsvRow[] {
  const rows: CsvRow[] = [[...CSV_HEADER]];

  for (const cell of inventory.objective) {
    rows.push(csvRow('objective', cell.module, cell.band, { total: cell.total, active: cell.active, inactive: cell.inactive }));
  }
  for (const task of inventory.speaking) {
    rows.push(csvRow('speaking', task.route, task.taskType, { total: task.total, active: task.active, inactive: task.total - task.active }));
  }
  for (const task of inventory.writing) {
    rows.push(csvRow('writing', task.route, task.taskType, { total: task.total, active: task.active, inactive: task.total - task.active }));
  }

  for (const [module, byBand] of Object.entries(inventory.subskillMatrix)) {
    for (const [band, cell] of Object.entries(byBand)) {
      for (const [subskill, count] of Object.entries(cell)) {
        rows.push(csvRow('subskill_matrix', module, band, { active: count, subKey: subskill }));
      }
    }
  }
  for (const [band, cell] of Object.entries(inventory.lsConstructs)) {
    for (const [construct, count] of Object.entries(cell)) {
      rows.push(csvRow('ls_constructs', 'LS', band, { active: count, subKey: construct }));
    }
  }
  for (const [module, byBand] of Object.entries(inventory.taskTypeMatrix)) {
    for (const [band, cell] of Object.entries(byBand)) {
      for (const [taskType, count] of Object.entries(cell)) {
        rows.push(csvRow('task_type_matrix', module, band, { active: count, taskType }));
      }
    }
  }

  for (const thin of inventory.thinCells) {
    rows.push(csvRow('thin_cell', thin.module, thin.band, { active: thin.count, subKey: thin.subskill, note: thin.reason }));
  }
  for (const empty of inventory.emptyCells) {
    rows.push(
      csvRow('empty_cell', empty.module, empty.band, {
        active: 0,
        subKey: empty.subskill,
        taskType: empty.taskType,
        note: isProductive(empty.module) ? 'band column holds the route' : '',
      }),
    );
  }
  for (const duplicate of inventory.duplicatedConstructs) {
    const bands = Object.entries(duplicate.bands)
      .map(([band, count]) => `${band}:${count}`)
      .join(' ');
    rows.push(
      csvRow('duplicated_construct', duplicate.module, '', {
        total: duplicate.count,
        subKey: duplicate.value,
        note: `${duplicate.kind}; bands ${bands}`,
      }),
    );
  }
  for (const topic of inventory.repeatedTopics) {
    rows.push(
      csvRow('repeated_topic', topic.module, topic.unit, {
        total: topic.total,
        active: topic.count,
        subKey: topic.topicFamily,
        share: topic.share,
      }),
    );
  }
  for (const gap of inventory.parallelForms) {
    rows.push(
      csvRow('parallel_form', gap.module, gap.route ?? gap.band ?? '', {
        active: gap.count,
        taskType: gap.taskType,
        note: `forms ${gap.forms} of ${gap.required}; ${gap.reason}`,
      }),
    );
  }
  for (const domain of inventory.overRepresented) {
    rows.push(
      csvRow('over_represented', domain.module, domain.unit, {
        total: domain.total,
        active: domain.count,
        subKey: domain.domain,
        share: domain.share,
      }),
    );
  }
  for (const pack of inventory.packs) {
    rows.push(
      csvRow('content_pack', pack.packId, pack.status, {
        active: pack.enabled ? 1 : 0,
        note: [packCountsText(pack.counts), ...pack.problems].filter(Boolean).join(' | '),
      }),
    );
  }
  if (inventory.listeningVoices) {
    const voices = inventory.listeningVoices;
    for (const [configuration, count] of Object.entries(voices.speakerConfigurations)) {
      rows.push(
        csvRow('listening_voices', 'LSN', configuration, {
          active: count,
          note: voices.accentTracked ? '' : 'accent not tracked',
        }),
      );
    }
  }

  return rows;
}

export function downloadInventoryCsv(inventory: PlacementInventory) {
  const rows = buildInventoryCsvRows(inventory);
  const blob = new Blob([rows.map((row) => row.map(csvCell).join(',')).join('\n')], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = `placement-inventory-${new Date().toISOString().slice(0, 10)}.csv`;
  link.click();
  URL.revokeObjectURL(url);
}
