'use client';

import { useState } from 'react';
import { Save, Send } from 'lucide-react';

import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { Input } from '@/components/admin/ui/input';
import { Textarea } from '@/components/admin/ui/textarea';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import {
  saveDiscountCode,
  type DiscountCatalogue,
  type DiscountCode,
  type DiscountMode,
  type DiscountScope,
} from '@/lib/api/admin-discount-codes';
import { cn } from '@/lib/utils';
import { LondonDateTimeField } from './london-datetime-field';
import { ProductPicker } from './product-picker';
import { MODE_OPTIONS, entryFromInstant, formatMoney, instantFromEntry, sampleOffer, type LondonEntry } from './shared';

type FieldErrors = Partial<Record<'code' | 'name' | 'value' | 'scope' | 'start' | 'end' | 'total' | 'perUser' | 'minimum', string>>;

/** Blank is "no limit" (null). Anything else must be a whole number of 1 or more, as the server requires. */
function parseLimit(raw: string): { value: number | null; valid: boolean } {
  const text = raw.trim();
  if (text === '') return { value: null, valid: true };
  const parsed = Number(text);
  return Number.isInteger(parsed) && parsed >= 1 ? { value: parsed, valid: true } : { value: null, valid: false };
}

/**
 * Create or edit one discount-code campaign: code, products (ALL or selected), exactly one discount mode, a UK-time schedule,
 * usage limits and tracking notes. A new campaign is saved as a draft or published in one step; the lifecycle of a saved campaign
 * (pause, resume, stop, duplicate, delete) lives in the page header.
 */
export function DiscountCodeForm({
  existing,
  catalogue,
  canWrite,
  onSaved,
}: {
  existing: DiscountCode | null;
  catalogue: DiscountCatalogue | null;
  canWrite: boolean;
  onSaved: (coupon: DiscountCode, created: boolean) => void;
}) {
  const [code, setCode] = useState(existing?.code ?? '');
  const [name, setName] = useState(existing?.name ?? '');
  const [purpose, setPurpose] = useState(existing?.purpose ?? '');
  const [ownerName, setOwnerName] = useState(existing?.ownerName ?? '');
  const [notes, setNotes] = useState(existing?.notes ?? '');
  const [mode, setMode] = useState<DiscountMode>(existing?.discountType ?? 'percentage');
  const [value, setValue] = useState(existing ? String(existing.discountValue) : '');
  const [scope, setScope] = useState<DiscountScope>(existing?.scopeMode ?? 'selected');
  const [planCodes, setPlanCodes] = useState<string[]>(existing?.applicablePlanCodes ?? []);
  const [addOnCodes, setAddOnCodes] = useState<string[]>(existing?.applicableAddOnCodes ?? []);
  const [start, setStart] = useState<LondonEntry>(() => entryFromInstant(existing?.startsAt, '00:00'));
  const [end, setEnd] = useState<LondonEntry>(() => entryFromInstant(existing?.endsAt, '23:59'));
  const [totalLimit, setTotalLimit] = useState(existing?.usageLimitTotal != null ? String(existing.usageLimitTotal) : '');
  const [perUserLimit, setPerUserLimit] = useState(existing?.usageLimitPerUser != null ? String(existing.usageLimitPerUser) : '');
  const [minimum, setMinimum] = useState(existing?.minimumSubtotal != null ? String(existing.minimumSubtotal) : '');
  const [errors, setErrors] = useState<FieldErrors>({});
  const [saveError, setSaveError] = useState<string | null>(null);
  const [saving, setSaving] = useState<'draft' | 'publish' | 'save' | null>(null);

  const numericValue = Number(value);
  const example = value.trim() !== '' ? sampleOffer(mode, numericValue) : null;
  const shownCode = (code.trim() || 'CODE').toUpperCase();
  const disabled = !canWrite || saving !== null;

  const submit = async (intent: 'draft' | 'publish' | 'save') => {
    const found: FieldErrors = {};
    const trimmedCode = code.trim();
    if (!trimmedCode) found.code = 'Enter a code, for example BLACK.';
    else if (/\s/.test(trimmedCode)) found.code = 'A code cannot contain spaces.';
    if (!name.trim()) found.name = 'Give the campaign a name.';

    if (value.trim() === '' || !Number.isFinite(numericValue)) {
      found.value = 'Enter the discount value.';
    } else if (Math.round(numericValue * 100) / 100 !== numericValue) {
      found.value = 'Use at most two decimal places.';
    } else if (mode === 'percentage' && (numericValue <= 0 || numericValue > 100)) {
      found.value = 'A percentage must be above 0 and no more than 100.';
    } else if (mode === 'fixed' && numericValue <= 0) {
      found.value = 'Enter an amount above GBP 0.';
    } else if (mode === 'final_price' && numericValue < 0) {
      found.value = 'The final price cannot be negative.';
    }

    if (scope === 'selected' && planCodes.length + addOnCodes.length === 0) {
      found.scope = 'Choose at least one product, or switch to All products.';
    }

    const startResult = instantFromEntry(start, 'start');
    const endResult = instantFromEntry(end, 'end');
    if (startResult.error) found.start = startResult.error;
    if (endResult.error) found.end = endResult.error;
    if (startResult.iso && endResult.iso && new Date(startResult.iso) >= new Date(endResult.iso)) {
      found.end = 'The end must be later than the start.';
    }

    const total = parseLimit(totalLimit);
    const perUser = parseLimit(perUserLimit);
    if (!total.valid) found.total = 'Use a whole number of 1 or more, or leave blank for no limit.';
    if (!perUser.valid) found.perUser = 'Use a whole number of 1 or more, or leave blank for no limit.';
    if (total.valid && perUser.valid && total.value !== null && perUser.value !== null && perUser.value > total.value) {
      found.perUser = 'Per-candidate uses cannot be more than the total.';
    }

    let minimumBasket: number | null = null;
    if (minimum.trim() !== '') {
      minimumBasket = Number(minimum);
      if (!Number.isFinite(minimumBasket) || minimumBasket < 0) found.minimum = 'Enter 0 or more, or leave blank.';
    }

    setErrors(found);
    setSaveError(null);
    if (Object.keys(found).length > 0) {
      setSaveError('Check the highlighted fields and save again.');
      return;
    }

    setSaving(intent);
    try {
      const saved = await saveDiscountCode(existing?.id ?? null, {
        code: trimmedCode,
        name,
        description: existing?.description ?? '',
        discountType: mode,
        discountValue: numericValue,
        currency: 'GBP',
        startsAt: startResult.iso,
        endsAt: endResult.iso,
        usageLimitTotal: total.value,
        usageLimitPerUser: perUser.value,
        minimumSubtotal: minimumBasket,
        // A saved campaign keeps its stored status; a new one is a draft or goes live (the server turns a future start into Scheduled).
        status: existing ? existing.status : intent === 'publish' ? 'active' : 'draft',
        scopeMode: scope,
        applicablePlanCodes: planCodes,
        applicableAddOnCodes: addOnCodes,
        notes: notes.trim() || null,
        purpose: purpose.trim() || null,
        ownerName: ownerName.trim() || null,
      });
      toast.success(existing ? `Discount code ${saved.code} saved.` : `Discount code ${saved.code} created.`, { id: `discount-save-${saved.id}` });
      onSaved(saved, !existing);
    } catch (err) {
      const message = err instanceof Error ? err.message : 'The code could not be saved.';
      setSaveError(message);
      toast.error(message, { id: 'discount-save-error' });
    } finally {
      setSaving(null);
    }
  };

  return (
    <form
      className="space-y-5"
      onSubmit={(event) => {
        event.preventDefault();
        void submit(existing ? 'save' : 'draft');
      }}
      noValidate
    >
      <Card>
        <CardHeader>
          <CardTitle>Campaign</CardTitle>
        </CardHeader>
        <CardContent className="space-y-4">
          <div className="grid gap-3 sm:grid-cols-2">
            <Input
              label="Code"
              hint="Buyers type this. Spaces are removed and capitals do not matter. It can be renamed until someone has used it."
              value={code}
              onChange={(event) => setCode(event.target.value)}
              error={errors.code}
              disabled={disabled}
              autoCapitalize="characters"
              spellCheck={false}
              required
            />
            <Input
              label="Campaign name"
              hint="For your team, for example Black Friday 2026."
              value={name}
              onChange={(event) => setName(event.target.value)}
              error={errors.name}
              disabled={disabled}
              required
            />
          </div>
          <div className="grid gap-3 sm:grid-cols-2">
            <Input
              label="Purpose"
              hint="Why this campaign exists, for example Black Friday sale for Full Courses."
              value={purpose}
              onChange={(event) => setPurpose(event.target.value)}
              disabled={disabled}
              maxLength={512}
            />
            <Input
              label="Campaign owner"
              hint={existing ? 'The person responsible for this campaign.' : 'Leave blank to use your own name.'}
              value={ownerName}
              onChange={(event) => setOwnerName(event.target.value)}
              disabled={disabled}
              maxLength={128}
            />
          </div>
          <Textarea
            label="Internal notes"
            rows={2}
            value={notes}
            onChange={(event) => setNotes(event.target.value)}
            disabled={disabled}
            maxLength={1024}
          />
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Discount</CardTitle>
        </CardHeader>
        <CardContent className="space-y-4">
          <fieldset className="space-y-2" disabled={disabled}>
            <legend className="text-sm font-medium text-admin-fg-default">Choose exactly one way to discount</legend>
            <div className="grid gap-2 sm:grid-cols-3">
              {MODE_OPTIONS.map((option) => (
                <label
                  key={option.value}
                  className={cn(
                    'flex min-h-11 cursor-pointer flex-col gap-1 rounded-[var(--admin-radius-lg)] border p-3 text-sm',
                    'focus-within:ring-2 focus-within:ring-[var(--admin-primary)]',
                    mode === option.value
                      ? 'border-[var(--admin-primary)] bg-[var(--admin-primary-tint)]'
                      : 'border-[var(--admin-border)] hover:bg-admin-bg-subtle',
                  )}
                >
                  <span className="flex items-center gap-2 font-semibold text-admin-fg-default">
                    <input
                      type="radio"
                      name="discount-mode"
                      className="h-4 w-4"
                      checked={mode === option.value}
                      onChange={() => setMode(option.value)}
                    />
                    {option.title}
                  </span>
                  <span className="text-xs text-admin-fg-muted">{option.help}</span>
                </label>
              ))}
            </div>
          </fieldset>

          <div className="grid gap-4 sm:grid-cols-2">
            <Input
              label={mode === 'percentage' ? 'Percentage off (0 to 100)' : mode === 'fixed' ? 'Amount off (GBP)' : 'Final selling price per product (GBP)'}
              type="number"
              inputMode="decimal"
              step="0.01"
              min={0}
              value={value}
              onChange={(event) => setValue(event.target.value)}
              error={errors.value}
              disabled={disabled}
              required
            />
            <div className="rounded-[var(--admin-radius-lg)] border border-dashed border-[var(--admin-border)] p-3 text-sm" aria-live="polite">
              <p className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Worked example: a GBP 100.00 product</p>
              {example ? (
                <dl className="mt-2 grid grid-cols-[1fr_auto] gap-x-4 gap-y-1 tabular-nums">
                  <dt>Original</dt>
                  <dd>{formatMoney(100)}</dd>
                  <dt>Coupon {shownCode} applied</dt>
                  <dd>-{formatMoney(example.save)}</dd>
                  <dt className="font-semibold">You pay</dt>
                  <dd className="font-semibold">{formatMoney(example.pay)}</dd>
                </dl>
              ) : (
                <p className="mt-2 text-admin-fg-muted">Enter a value to see what the buyer sees.</p>
              )}
            </div>
          </div>
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Eligible products</CardTitle>
        </CardHeader>
        <CardContent className="space-y-4">
          <fieldset className="flex flex-wrap gap-3" disabled={disabled}>
            <legend className="sr-only">Which products the code works on</legend>
            {(
              [
                { value: 'all', title: 'All products', help: 'Every course, package and add-on.' },
                { value: 'selected', title: 'Selected products only', help: 'Only the products you tick. Others are refused and keep their price.' },
              ] as const
            ).map((option) => (
              <label
                key={option.value}
                className={cn(
                  'flex min-h-11 flex-1 basis-60 cursor-pointer flex-col gap-1 rounded-[var(--admin-radius-lg)] border p-3 text-sm focus-within:ring-2 focus-within:ring-[var(--admin-primary)]',
                  scope === option.value ? 'border-[var(--admin-primary)] bg-[var(--admin-primary-tint)]' : 'border-[var(--admin-border)] hover:bg-admin-bg-subtle',
                )}
              >
                <span className="flex items-center gap-2 font-semibold text-admin-fg-default">
                  <input type="radio" name="discount-scope" className="h-4 w-4" checked={scope === option.value} onChange={() => setScope(option.value)} />
                  {option.title}
                </span>
                <span className="text-xs text-admin-fg-muted">{option.help}</span>
              </label>
            ))}
          </fieldset>
          {scope === 'selected' ? (
            <>
              <ProductPicker
                catalogue={catalogue}
                planCodes={planCodes}
                addOnCodes={addOnCodes}
                disabled={disabled}
                onChange={(plans, addOns) => {
                  setPlanCodes(plans);
                  setAddOnCodes(addOns);
                }}
              />
              {errors.scope ? <p role="alert" className="text-sm text-[var(--admin-danger)]">{errors.scope}</p> : null}
            </>
          ) : (
            <InlineAlert variant="info">The code will work on every product. Switch to Selected products to limit it, for example to Full Courses only.</InlineAlert>
          )}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Schedule (UK time)</CardTitle>
        </CardHeader>
        <CardContent className="grid gap-4 sm:grid-cols-2">
          <LondonDateTimeField label="Starts" kind="start" value={start} onChange={setStart} error={errors.start} disabled={disabled} />
          <LondonDateTimeField label="Ends" kind="end" value={end} onChange={setEnd} error={errors.end} disabled={disabled} />
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Limits</CardTitle>
        </CardHeader>
        <CardContent className="space-y-3">
          <div className="grid gap-3 sm:grid-cols-3">
            <Input
              label="Most uses in total"
              hint="Blank means no limit."
              type="number"
              inputMode="numeric"
              min={1}
              value={totalLimit}
              onChange={(event) => setTotalLimit(event.target.value)}
              error={errors.total}
              disabled={disabled}
            />
            <Input
              label="Most uses per candidate"
              hint="Blank means no limit."
              type="number"
              inputMode="numeric"
              min={1}
              value={perUserLimit}
              onChange={(event) => setPerUserLimit(event.target.value)}
              error={errors.perUser}
              disabled={disabled}
            />
            <Input
              label="Minimum basket (GBP)"
              hint="Blank means no minimum."
              type="number"
              inputMode="decimal"
              step="0.01"
              min={0}
              value={minimum}
              onChange={(event) => setMinimum(event.target.value)}
              error={errors.minimum}
              disabled={disabled}
            />
          </div>
          <p className="text-xs text-admin-fg-muted">
            One code applies at a time. It never stacks with another code or a sale, and it never lowers a price below GBP 0.
          </p>
        </CardContent>
      </Card>

      {saveError ? (
        <InlineAlert variant="error" title="Not saved">
          {saveError}
        </InlineAlert>
      ) : null}

      {canWrite ? (
        <div className="flex flex-wrap justify-end gap-2">
          {existing ? (
            <Button type="submit" loading={saving === 'save'} disabled={disabled} startIcon={<Save className="h-4 w-4" />}>
              Save changes
            </Button>
          ) : (
            <>
              <Button type="button" variant="outline" loading={saving === 'draft'} disabled={disabled} onClick={() => void submit('draft')} startIcon={<Save className="h-4 w-4" />}>
                Save as draft
              </Button>
              <Button type="button" loading={saving === 'publish'} disabled={disabled} onClick={() => void submit('publish')} startIcon={<Send className="h-4 w-4" />}>
                Save and publish
              </Button>
            </>
          )}
        </div>
      ) : (
        <InlineAlert variant="info">You can view this campaign but not change it.</InlineAlert>
      )}
    </form>
  );
}
