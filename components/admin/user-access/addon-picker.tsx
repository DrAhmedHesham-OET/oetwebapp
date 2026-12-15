'use client';

import { useState } from 'react';
import { Trash2 } from 'lucide-react';
import { Button } from '@/components/admin/ui/button';
import { Badge } from '@/components/admin/ui/badge';
import { Input, Select } from '@/components/ui/form-controls';
import type { AdminBillingAddOn } from '@/lib/types/admin';
import type { UserAccessAddOn, UserAccessSubscription } from '@/lib/user-access';

interface AddonPickerProps {
  addons: AdminBillingAddOn[];
  subscriptions: UserAccessSubscription[];
  selected: UserAccessAddOn[];
  onChange: (next: UserAccessAddOn[]) => void;
  disabled?: boolean;
}

/**
 * Add-on multiselect. New rows are local drafts (`isPending: true`) until the
 * caller persists them via `grantUserAddon` on submit/save. Attaching to a
 * course package is optional: AI, skill, and mock packs are standalone and
 * save with no main plan. A locally drafted package has no real subscription
 * id yet, so only committed packages appear in the attach list.
 */
export function AddonPicker({ addons, subscriptions, selected, onChange, disabled }: AddonPickerProps) {
  const [addonCode, setAddonCode] = useState('');
  const [subscriptionId, setSubscriptionId] = useState('');
  const [quantity, setQuantity] = useState('1');

  const committedSubscriptions = subscriptions.filter((sub) => !sub.isPending);
  const addonOptions = addons.map((addon) => ({ value: addon.code, label: addon.name }));
  const subscriptionOptions = committedSubscriptions.map((sub) => ({ value: sub.id, label: sub.planName }));

  function handleAdd() {
    if (!addonCode) return;
    const alreadySelected = selected.some(
      (addon) => addon.code === addonCode && (addon.subscriptionId ?? '') === subscriptionId,
    );
    if (alreadySelected) return;
    const qty = Math.max(1, Math.min(99, Number(quantity) || 1));
    onChange([...selected, { code: addonCode, subscriptionId: subscriptionId || undefined, quantity: qty, isPending: true }]);
    setAddonCode('');
    setSubscriptionId('');
    setQuantity('1');
  }

  function handleRemove(index: number) {
    onChange(selected.filter((_, i) => i !== index));
  }

  function addonLabel(code: string) {
    return addons.find((addon) => addon.code === code)?.name ?? code;
  }

  function subscriptionLabel(id?: string) {
    if (!id) return 'Standalone (no course package required)';
    return subscriptions.find((sub) => sub.id === id)?.planName ?? 'Standalone (no course package required)';
  }

  return (
    <div className="space-y-3">
      <div className="space-y-3 rounded-2xl border border-dashed border-border p-3">
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
          <Select
            label="Add-on"
            value={addonCode}
            onChange={(event) => setAddonCode(event.target.value)}
            options={[{ value: '', label: 'Select an add-on...' }, ...addonOptions]}
            disabled={disabled}
          />
          <Select
            label="Attach to course package (optional)"
            value={subscriptionId}
            onChange={(event) => setSubscriptionId(event.target.value)}
            options={[{ value: '', label: 'Standalone (no course package)' }, ...subscriptionOptions]}
            disabled={disabled || committedSubscriptions.length === 0}
          />
          <Input
            label="Quantity"
            type="number"
            min={1}
            max={99}
            value={quantity}
            onChange={(event) => setQuantity(event.target.value)}
            disabled={disabled}
          />
        </div>
        <p className="text-xs text-muted">
          Quick Check, Exam Prep Pro, OET Mastery, Listening/Reading/Writing/Speaking packs, and Full Mocks
          save without a course package.
        </p>
        <div className="flex justify-end">
          <Button type="button" size="sm" onClick={handleAdd} disabled={disabled || !addonCode}>
            Add add-on
          </Button>
        </div>
      </div>

      {selected.length === 0 ? (
        <p className="text-sm text-muted">No add-ons granted yet.</p>
      ) : (
        <ul className="divide-y divide-border rounded-2xl border border-border">
          {selected.map((addOn, index) => (
            <li key={`${addOn.code}-${addOn.subscriptionId ?? 'none'}-${index}`} className="flex items-center justify-between gap-3 px-3 py-2">
              <div className="min-w-0">
                <p className="flex flex-wrap items-center gap-2 truncate text-sm font-medium text-navy">
                  {addonLabel(addOn.code)}
                  {addOn.quantity && addOn.quantity > 1 ? <Badge variant="primary">x{addOn.quantity}</Badge> : null}
                  {addOn.isPending ? <Badge variant="warning">Pending</Badge> : null}
                </p>
                <p className="text-xs text-muted">{subscriptionLabel(addOn.subscriptionId)}</p>
              </div>
              <Button
                type="button"
                size="sm"
                variant="ghost"
                className="text-destructive"
                onClick={() => handleRemove(index)}
                disabled={disabled}
                aria-label={`Remove ${addonLabel(addOn.code)}`}
              >
                <Trash2 className="h-4 w-4" />
              </Button>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
