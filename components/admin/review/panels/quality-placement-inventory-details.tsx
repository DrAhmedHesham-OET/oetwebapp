'use client';

import { useState, type ReactNode } from 'react';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import type { PlacementInventory, PlacementListeningVoices } from '@/lib/api/admin-placement';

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
              </span>{' '}
              — no operational item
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
              </span>{' '}
              — {thin.count} · {thin.reason}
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
              </span>{' '}
              — {gap.forms} of {gap.required} forms ({gap.count} {isProductive(gap.module) ? 'tasks' : 'items'}) ·{' '}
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
              {duplicate.kind === 'evidence_focus' ? 'evidence focus' : duplicate.kind || 'construct'}) —{' '}
              {duplicate.count} items{bandsText(duplicate.bands) ? ` · ${bandsText(duplicate.bands)}` : ''}
            </>
          )}
        />
        <FindingSection
          title="Repeated topic families"
          items={inventory.repeatedTopics}
          renderItem={(topic) => (
            <>
              <span className="font-medium text-navy">{topic.topicFamily}</span> — {topic.count} of {topic.total}{' '}
              {topic.unit} ({percent(topic.share)})
            </>
          )}
        />
        <FindingSection
          title="Over-represented domains"
          items={inventory.overRepresented}
          renderItem={(domain) => (
            <>
              <span className="font-medium text-navy">{domain.domain}</span> — {domain.count} of {domain.total}{' '}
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
      </p>
      {voices.note ? <p className="text-xs text-muted">{voices.note}</p> : null}
    </div>
  );
}

/** Everything below the headline band table: matrices, findings and the voice gap. */
export function InventoryDetails({ inventory }: { inventory: PlacementInventory }) {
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
