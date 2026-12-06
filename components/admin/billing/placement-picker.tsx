'use client';

// Placement choice in the create-package dialogs (owner brief 5 Dec 2026): one or more storefront sections and a
// position in each. Saved with the package as a LIVE display setting; it never touches price, status or access.
// The same setting is edited later in Admin > Pricing > Storefront > Placement.

import { Plus, X } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Input, Select } from '@/components/ui/form-controls';
import type { PackagePlacement } from '@/lib/catalog-presentation';
import { WEBSITE_SECTIONS, type WebsiteSectionKey } from '@/lib/catalog-website-packages';

/** Highest position the server accepts; a blank position field means "last". */
export const PLACEMENT_LAST_POSITION = 9999;

export function PlacementPicker({
  value,
  onChange,
  disabled = false,
}: {
  value: PackagePlacement[];
  onChange: (next: PackagePlacement[]) => void;
  disabled?: boolean;
}) {
  const used = new Set<WebsiteSectionKey>(value.map((placement) => placement.section));
  const nextFree = WEBSITE_SECTIONS.find((section) => !used.has(section.key));
  const update = (index: number, patch: Partial<PackagePlacement>) =>
    onChange(value.map((placement, i) => (i === index ? { ...placement, ...patch } : placement)));

  return (
    <fieldset className="space-y-3 rounded-2xl border border-border p-4" disabled={disabled}>
      <legend className="px-1 text-sm font-semibold text-navy">Where it appears on the storefront</legend>
      <p className="text-xs leading-5 text-muted">
        Optional. Pick one or more sections and a position in each (blank = last). It changes only where the package is listed, never its
        price, access or billing, and you can change it later in Pricing &gt; Storefront &gt; Placement. A draft package stays hidden
        until it is published.
      </p>
      {value.map((placement, index) => (
        <div key={placement.section} className="grid gap-3 sm:grid-cols-[1fr_140px_auto] sm:items-end">
          <Select
            label="Section"
            value={placement.section}
            onChange={(event) => update(index, { section: event.target.value as WebsiteSectionKey })}
            options={WEBSITE_SECTIONS.filter((section) => section.key === placement.section || !used.has(section.key)).map((section) => ({
              value: section.key,
              label: section.title,
            }))}
          />
          <Input
            label="Position"
            inputMode="numeric"
            placeholder="Last"
            value={placement.order >= PLACEMENT_LAST_POSITION ? '' : String(placement.order)}
            onChange={(event) => {
              const digits = event.target.value.replace(/\D/g, '');
              update(index, { order: digits === '' ? PLACEMENT_LAST_POSITION : Math.min(Math.max(Number(digits), 1), PLACEMENT_LAST_POSITION) });
            }}
          />
          <Button
            type="button"
            variant="ghost"
            size="sm"
            aria-label={`Remove section ${index + 1}`}
            onClick={() => onChange(value.filter((_, i) => i !== index))}
          >
            <X className="h-4 w-4" aria-hidden="true" />
          </Button>
        </div>
      ))}
      <Button
        type="button"
        variant="ghost"
        size="sm"
        disabled={!nextFree}
        onClick={() => nextFree && onChange([...value, { section: nextFree.key, order: PLACEMENT_LAST_POSITION }])}
      >
        <Plus className="h-4 w-4" aria-hidden="true" /> Add a section
      </Button>
    </fieldset>
  );
}
