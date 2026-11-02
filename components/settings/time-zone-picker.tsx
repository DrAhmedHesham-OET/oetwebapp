'use client';

import { useId, useMemo, useState } from 'react';
import { Search } from 'lucide-react';
import { describeTimeZone, isValidTimeZone, listTimeZones } from '@/lib/domain/local-time';
import { cn } from '@/lib/utils';

interface TimeZonePickerProps {
  /** The selected IANA zone, for example Africa/Cairo. */
  value: string;
  onChange: (timeZone: string) => void;
  disabled?: boolean;
  className?: string;
  /** Visible label above the search box. */
  label?: string;
}

const MAX_VISIBLE = 80;

/**
 * Searchable list of every IANA time zone the device knows (not a short fixed list with fixed offsets). The offset beside each
 * zone is worked out for today, so UK summer time (BST) and every other region's daylight saving are right.
 */
export function TimeZonePicker({ value, onChange, disabled = false, className, label = 'Time zone' }: TimeZonePickerProps) {
  const id = useId();
  const [query, setQuery] = useState('');
  const zones = useMemo(() => listTimeZones(), []);

  const options = useMemo(() => {
    const now = new Date();
    const needle = query.trim().toLowerCase().replace(/\s+/g, '_');
    // Searching by offset ("UTC+02", "GMT") needs the label of every zone; a name search does not, which keeps typing fast.
    const searchesOffset = /utc|gmt|bst|[+\-]\d/i.test(query);
    const matches = needle
      ? zones.filter((zone) => zone.toLowerCase().includes(needle)
        || (searchesOffset && describeTimeZone(zone, now).toLowerCase().includes(query.trim().toLowerCase())))
      : zones;
    const shown = matches.slice(0, MAX_VISIBLE);
    // The current choice stays selectable even when the search filters it out.
    if (value && isValidTimeZone(value) && !shown.includes(value)) shown.unshift(value);
    return {
      total: matches.length,
      items: shown.map((zone) => ({ value: zone, label: describeTimeZone(zone, now) })),
    };
  }, [query, value, zones]);

  return (
    <div className={cn('space-y-2', className)}>
      <label htmlFor={`${id}-search`} className="block text-sm font-semibold text-navy">{label}</label>
      <div className="relative">
        <Search className="pointer-events-none absolute start-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted" aria-hidden="true" />
        <input
          id={`${id}-search`}
          type="search"
          value={query}
          disabled={disabled}
          onChange={(event) => setQuery(event.target.value)}
          placeholder="Search, for example Cairo, Dubai or London"
          autoComplete="off"
          className="min-h-11 w-full rounded-xl border border-border bg-surface ps-9 pe-3 text-sm text-navy shadow-sm focus:border-primary focus:outline-none focus:ring-2 focus:ring-primary/20 disabled:cursor-not-allowed disabled:opacity-60"
        />
      </div>
      <select
        id={`${id}-select`}
        aria-label={`${label} list`}
        value={isValidTimeZone(value) ? value : ''}
        disabled={disabled}
        onChange={(event) => onChange(event.target.value)}
        className="min-h-11 w-full rounded-xl border border-border bg-surface px-3 text-sm font-medium text-navy shadow-sm focus:border-primary focus:outline-none focus:ring-2 focus:ring-primary/20 disabled:cursor-not-allowed disabled:opacity-60"
      >
        {!isValidTimeZone(value) ? <option value="" disabled>Choose a time zone</option> : null}
        {options.items.map((item) => (
          <option key={item.value} value={item.value}>{item.label}</option>
        ))}
      </select>
      {options.total > MAX_VISIBLE ? (
        <p className="text-xs text-muted">Showing {MAX_VISIBLE} of {options.total} time zones. Type to narrow the list.</p>
      ) : options.total === 0 ? (
        <p className="text-xs text-danger-strong">No time zone matches that search.</p>
      ) : null}
    </div>
  );
}
