'use client';

import { useEffect, useMemo, useState } from 'react';
import { Button } from '@/components/admin/ui/button';
import { InlineAlert } from '@/components/ui/alert';
import { Input } from '@/components/ui/form-controls';
import { Modal } from '@/components/ui/modal';
import {
  downloadCandidateExport,
  saveCandidateView,
  type CandidateColumn,
  type CandidateExportRequest,
  type CandidateFilter,
  type CandidateView,
} from '@/lib/api/admin-candidates';
import { readErrorMessage } from '@/lib/read-error-message';

const DEFAULT_COLUMNS = ['first_name', 'last_name', 'email', 'mobile', 'phone_country', 'profession', 'booking_status', 'exam_date', 'exam_format', 'registered_at', 'account_status', 'current_package'];

type Purpose = NonNullable<CandidateExportRequest['purpose']>;

/** Scope, columns, format, download: three steps with no developer involved. The current page's filters stay as they were. */
export function CandidateExportWizard({
  open,
  onClose,
  columns,
  filter,
  filteredCount,
  totalCount,
  selectedIds,
  viewName,
  initialColumns,
  canExportOperational,
  views,
  onViewsChanged,
  onDone,
}: {
  open: boolean;
  onClose: () => void;
  columns: CandidateColumn[];
  filter: CandidateFilter;
  filteredCount: number;
  totalCount: number | null;
  selectedIds: string[];
  viewName: string | null;
  initialColumns: string[] | null;
  canExportOperational: boolean;
  views: CandidateView[];
  onViewsChanged: () => void;
  onDone: (message: string) => void;
}) {
  const [scope, setScope] = useState<CandidateExportRequest['scope']>('filtered');
  const [purpose, setPurpose] = useState<Purpose>(canExportOperational ? 'operational' : 'marketing_email');
  const [picked, setPicked] = useState<string[]>(DEFAULT_COLUMNS);
  const [format, setFormat] = useState<'xlsx' | 'csv'>('xlsx');
  const [presetName, setPresetName] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    // eslint-disable-next-line react-hooks/set-state-in-effect -- each opening starts from the page's current selection and view
    setError(null);
    setScope(selectedIds.length > 0 ? 'selected' : 'filtered');
    if (initialColumns?.length) setPicked(initialColumns);
  }, [initialColumns, open, selectedIds.length]);

  const available = useMemo(
    () => (purpose === 'operational' ? columns : columns.filter((column) => column.marketingSafe)),
    [columns, purpose],
  );
  const groups = useMemo(() => {
    const byGroup = new Map<string, CandidateColumn[]>();
    for (const column of available) byGroup.set(column.group, [...(byGroup.get(column.group) ?? []), column]);
    return [...byGroup.entries()];
  }, [available]);
  const availableKeys = useMemo(() => new Set(available.map((column) => column.key)), [available]);
  const selectedColumns = picked.filter((key) => availableKeys.has(key));

  const rowCount = scope === 'all' ? totalCount : scope === 'selected' ? selectedIds.length : filteredCount;

  const toggle = (key: string) =>
    setPicked((current) => (current.includes(key) ? current.filter((item) => item !== key) : [...current, key]));

  const move = (key: string, delta: number) =>
    setPicked((current) => {
      const index = current.indexOf(key);
      const target = index + delta;
      if (index < 0 || target < 0 || target >= current.length) return current;
      const next = [...current];
      [next[index], next[target]] = [next[target], next[index]];
      return next;
    });

  const download = async () => {
    setBusy(true);
    setError(null);
    try {
      const result = await downloadCandidateExport({
        scope,
        filter,
        selectedIds: scope === 'selected' ? selectedIds : undefined,
        columns: selectedColumns,
        format,
        viewName,
        purpose,
      });
      onDone(`Downloaded ${result.rows.toLocaleString()} ${result.rows === 1 ? 'candidate' : 'candidates'} as ${result.fileName}.`);
      onClose();
    } catch (downloadError) {
      setError(readErrorMessage(downloadError, 'The export could not be created. Please try again.'));
    } finally {
      setBusy(false);
    }
  };

  const savePreset = async () => {
    const name = presetName.trim();
    if (!name) return;
    setError(null);
    try {
      await saveCandidateView(name, filter, selectedColumns);
      setPresetName('');
      onViewsChanged();
    } catch (saveError) {
      setError(readErrorMessage(saveError, 'The preset could not be saved.'));
    }
  };

  return (
    <Modal open={open} onClose={onClose} title="Export Candidates" size="lg">
      <div className="space-y-5">
        <p className="text-sm text-admin-fg-muted">Choose exactly which users and fields to include.</p>

        <section className="space-y-2">
          <h3 className="text-sm font-semibold text-admin-fg-strong">1 - Export scope</h3>
          <div className="grid gap-2 sm:grid-cols-3" role="radiogroup" aria-label="Export scope">
            {([
              ['all', 'All users', totalCount],
              ['filtered', 'Filtered results', filteredCount],
              ['selected', 'Selected rows', selectedIds.length],
            ] as const).map(([value, label, count]) => (
              <label key={value} className="flex cursor-pointer items-center gap-2 rounded-md border border-admin-border p-3 text-sm">
                <input type="radio" name="exportScope" checked={scope === value} onChange={() => setScope(value)} disabled={value === 'selected' && selectedIds.length === 0} />
                <span>
                  {label}
                  {count !== null ? <span className="block text-xs text-admin-fg-muted">{count.toLocaleString()} rows</span> : null}
                </span>
              </label>
            ))}
          </div>
        </section>

        <section className="space-y-2">
          <h3 className="text-sm font-semibold text-admin-fg-strong">Purpose</h3>
          <div className="flex flex-wrap gap-4 text-sm" role="radiogroup" aria-label="Export purpose">
            {canExportOperational ? (
              <label className="flex items-center gap-2">
                <input type="radio" name="exportPurpose" checked={purpose === 'operational'} onChange={() => setPurpose('operational')} />
                Operational
              </label>
            ) : null}
            <label className="flex items-center gap-2">
              <input type="radio" name="exportPurpose" checked={purpose === 'marketing_email'} onChange={() => setPurpose('marketing_email')} />
              Email marketing (consented only)
            </label>
            <label className="flex items-center gap-2">
              <input type="radio" name="exportPurpose" checked={purpose === 'marketing_whatsapp'} onChange={() => setPurpose('marketing_whatsapp')} />
              WhatsApp marketing (consented only)
            </label>
          </div>
          {purpose === 'operational' ? (
            <p className="text-xs text-admin-fg-muted">Appearing in an operational export is not marketing permission. Use the consent columns or a marketing export for campaigns.</p>
          ) : (
            <p className="text-xs text-admin-fg-muted">Holds only contacts with current consent for this channel. Opted-out and suppressed contacts are always left out, so the file can be smaller than the rows shown.</p>
          )}
        </section>

        <section className="space-y-2">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <h3 className="text-sm font-semibold text-admin-fg-strong">2 - Select columns</h3>
            <div className="flex gap-2">
              <Button variant="outline" size="sm" onClick={() => setPicked(available.map((column) => column.key))}>Select all</Button>
              <Button variant="outline" size="sm" onClick={() => setPicked([])}>Clear all</Button>
            </div>
          </div>
          <div className="flex flex-wrap gap-2">
            {views.filter((view) => view.columns.length > 0).map((view) => (
              <Button key={view.id} variant="outline" size="sm" onClick={() => setPicked(view.columns)}>{view.name}</Button>
            ))}
          </div>
          <div className="max-h-72 space-y-4 overflow-y-auto rounded-md border border-admin-border p-3">
            {groups.map(([group, items]) => (
              <fieldset key={group}>
                <legend className="mb-1 text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">{group}</legend>
                <div className="grid gap-1 sm:grid-cols-2">
                  {items.map((column) => (
                    <label key={column.key} className="flex items-center gap-2 text-sm">
                      <input type="checkbox" checked={picked.includes(column.key)} onChange={() => toggle(column.key)} />
                      {column.label}
                    </label>
                  ))}
                </div>
              </fieldset>
            ))}
          </div>
          {selectedColumns.length > 1 ? (
            <details className="text-sm">
              <summary className="cursor-pointer text-admin-fg-muted">Arrange column order</summary>
              <ol className="mt-2 space-y-1">
                {selectedColumns.map((key) => (
                  <li key={key} className="flex items-center justify-between gap-2">
                    <span>{columns.find((column) => column.key === key)?.label ?? key}</span>
                    <span className="flex gap-1">
                      <Button variant="outline" size="sm" aria-label="Move up" onClick={() => move(key, -1)}>Up</Button>
                      <Button variant="outline" size="sm" aria-label="Move down" onClick={() => move(key, 1)}>Down</Button>
                    </span>
                  </li>
                ))}
              </ol>
            </details>
          ) : null}
          <div className="flex flex-wrap items-end gap-2">
            <div className="min-w-[14rem] flex-1">
              <Input label="Save preset" placeholder="Contact Database" value={presetName} onChange={(event) => setPresetName(event.target.value)} />
            </div>
            <Button variant="outline" onClick={savePreset} disabled={!presetName.trim() || selectedColumns.length === 0}>Save preset</Button>
          </div>
        </section>

        <section className="space-y-2">
          <h3 className="text-sm font-semibold text-admin-fg-strong">3 - File format</h3>
          <div className="flex gap-4 text-sm" role="radiogroup" aria-label="File format">
            <label className="flex items-center gap-2">
              <input type="radio" name="exportFormat" checked={format === 'xlsx'} onChange={() => setFormat('xlsx')} />
              Excel (.xlsx)
            </label>
            <label className="flex items-center gap-2">
              <input type="radio" name="exportFormat" checked={format === 'csv'} onChange={() => setFormat('csv')} />
              CSV (.csv)
            </label>
          </div>
          {format === 'csv' ? <p className="text-xs text-admin-fg-muted">The file keeps every + sign. Excel strips it when it opens a CSV directly, so use the .xlsx file to read phone numbers in Excel.</p> : null}
        </section>

        {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

        <div className="flex flex-wrap items-center justify-between gap-3 border-t border-admin-border pt-4">
          <p className="text-sm text-admin-fg-muted">
            Rows exported: {rowCount === null ? 'all accounts' : rowCount.toLocaleString()}
            {purpose !== 'operational' ? ' before consent is applied' : ''}
          </p>
          <div className="flex gap-2">
            <Button variant="outline" onClick={onClose}>Cancel</Button>
            <Button onClick={download} disabled={busy || selectedColumns.length === 0}>
              {busy ? 'Preparing…' : 'Download Export'}
            </Button>
          </div>
        </div>
      </div>
    </Modal>
  );
}
