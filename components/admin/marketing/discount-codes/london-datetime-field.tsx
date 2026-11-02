'use client';

import { useId } from 'react';

import { Input } from '@/components/admin/ui/input';
import { describeEntry, type LondonEntry } from './shared';

/**
 * A date and a time typed as UK (Europe/London) wall-clock time. The zone label beside the entry is GMT or BST for that exact
 * moment, and the hint shows the UTC instant it is stored as, so the admin always sees what the server will use.
 * An end time stays valid through the last second of the minute entered (23:59 means up to 23:59:59).
 */
export function LondonDateTimeField({
  label,
  kind,
  value,
  onChange,
  error,
  disabled,
}: {
  label: string;
  kind: 'start' | 'end';
  value: LondonEntry;
  onChange: (next: LondonEntry) => void;
  error?: string;
  disabled?: boolean;
}) {
  const hintId = useId();
  const described = describeEntry(value, kind);

  return (
    <fieldset className="space-y-1.5" disabled={disabled}>
      <legend className="text-sm font-medium text-admin-fg-default">{label}</legend>
      <div className="grid grid-cols-[minmax(0,1fr)_minmax(0,9rem)] gap-2">
        <Input
          type="date"
          aria-label={`${label} date`}
          aria-describedby={hintId}
          value={value.date}
          onChange={(event) => onChange({ ...value, date: event.target.value })}
          error={error}
        />
        <Input
          type="time"
          step={60}
          aria-label={`${label} time`}
          aria-describedby={hintId}
          value={value.time}
          onChange={(event) => onChange({ ...value, time: event.target.value })}
        />
      </div>
      <p id={hintId} className="text-xs text-admin-fg-muted">
        {described ? (
          <>
            <span className="font-semibold text-admin-fg-default">Europe/London ({described.zone})</span>
            {' '}
            = {described.utc} UTC
          </>
        ) : (
          'UK time (Europe/London). Leave the date empty for no ' + (kind === 'start' ? 'start (starts as soon as it is published).' : 'end date.')
        )}
      </p>
    </fieldset>
  );
}
