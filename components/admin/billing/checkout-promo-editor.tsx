'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import { Plus, Save, Trash2 } from 'lucide-react';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { Input } from '@/components/ui/form-controls';
import { InlineAlert } from '@/components/ui/alert';
import { Switch } from '@/components/ui/switch';
import { PromoCodeCopyButton } from '@/components/checkout/promo-code-copy-button';
import { fetchAdminCheckoutPromo, saveAdminCheckoutPromo, type AdminCheckoutPromo, type AdminCheckoutPromoCampaign } from '@/lib/api';

interface Draft {
  enabled: boolean;
  featuredId: string | null;
  campaigns: AdminCheckoutPromoCampaign[];
}

const toDraft = (data: AdminCheckoutPromo): Draft => ({
  enabled: data.enabled,
  featuredId: data.featuredId,
  campaigns: data.campaigns.map(({ id, name, code, label }) => ({ id, name, code, label })),
});

const newId = () => `promo-${Math.random().toString(36).slice(2, 10)}`;

/** Plain status of the campaign's discount code (Billing > Coupons), so a typo or an ended code is visible at a glance. */
function codeStatus(status: string): { text: string; variant: 'success' | 'info' | 'danger' | 'warning' } {
  if (status === 'active') return { text: 'Discount code is live', variant: 'success' };
  if (status === 'scheduled') return { text: 'Discount code starts later', variant: 'info' };
  if (status === 'not_found') return { text: 'No such discount code', variant: 'danger' };
  return { text: `Discount code is ${status}`, variant: 'warning' };
}

export function CheckoutPromoEditor({ canWrite = true }: { canWrite?: boolean }) {
  const [data, setData] = useState<AdminCheckoutPromo | null>(null);
  const [draft, setDraft] = useState<Draft>({ enabled: false, featuredId: null, campaigns: [] });
  const [status, setStatus] = useState<'loading' | 'ready' | 'error'>('loading');
  const [loadError, setLoadError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [feedback, setFeedback] = useState<{ tone: 'success' | 'warning' | 'error'; message: string } | null>(null);

  useEffect(() => {
    let cancelled = false;
    fetchAdminCheckoutPromo()
      .then((response) => {
        if (cancelled) return;
        setData(response);
        setDraft(toDraft(response));
        setStatus('ready');
      })
      .catch((error) => {
        if (cancelled) return;
        setLoadError(error instanceof Error ? error.message : 'Failed to load the checkout promo box.');
        setStatus('error');
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const dirty = useMemo(() => (data ? JSON.stringify(draft) !== JSON.stringify(toDraft(data)) : false), [data, draft]);
  const featured = draft.campaigns.find((c) => c.id === draft.featuredId) ?? null;
  const problem = draft.campaigns.some((c) => !c.code.trim())
    ? 'Every campaign needs a promo code.'
    : draft.enabled && !featured
      ? 'Choose which campaign is featured, or switch the promo box off.'
      : null;

  const update = useCallback((id: string, patch: Partial<AdminCheckoutPromoCampaign>) => {
    setDraft((d) => ({ ...d, campaigns: d.campaigns.map((c) => (c.id === id ? { ...c, ...patch } : c)) }));
  }, []);

  const addCampaign = useCallback(() => {
    const id = newId();
    setDraft((d) => ({
      ...d,
      featuredId: d.featuredId ?? id, // the first campaign becomes the featured one
      campaigns: [...d.campaigns, { id, name: '', code: '', label: '' }],
    }));
  }, []);

  const removeCampaign = useCallback((id: string) => {
    setDraft((d) => ({
      ...d,
      featuredId: d.featuredId === id ? null : d.featuredId,
      campaigns: d.campaigns.filter((c) => c.id !== id),
    }));
  }, []);

  const save = useCallback(async () => {
    setSaving(true);
    setFeedback(null);
    try {
      const saved = await saveAdminCheckoutPromo(draft);
      setData(saved);
      setDraft(toDraft(saved));
      setFeedback(
        saved.enabled && !saved.live
          ? { tone: 'warning', message: `Saved, but candidates do not see the box yet: ${saved.hiddenReason ?? 'it is hidden.'}` }
          : { tone: 'success', message: 'Saved. The checkout page shows the change the next time a candidate opens it. No developer needed.' },
      );
    } catch (error) {
      setFeedback({ tone: 'error', message: error instanceof Error ? error.message : 'Failed to save the checkout promo box.' });
    } finally {
      setSaving(false);
    }
  }, [draft]);

  if (status === 'loading') return <p className="text-sm text-muted">Loading checkout promo box…</p>;
  if (status === 'error' || !data) {
    return (
      <InlineAlert variant="error" title="Couldn’t load the checkout promo box">
        {loadError ?? 'An unexpected error occurred.'}
      </InlineAlert>
    );
  }

  return (
    <div className="space-y-4" data-testid="checkout-promo-editor">
      <Card className="space-y-4 p-5">
        <div className="flex flex-wrap items-start justify-between gap-3">
          <div className="max-w-2xl">
            <h3 className="text-base font-semibold text-navy">Checkout promo box</h3>
            <p className="mt-1 text-sm text-muted">
              The box next to the “Coupon code” field on the checkout page. Candidates tap it to copy the code. Add your campaigns
              below, tick which ONE is featured, and save. Changes appear on the checkout page by themselves.
            </p>
          </div>
          <Button variant="primary" onClick={() => void save()} disabled={!canWrite || saving || !dirty || problem !== null} data-testid="checkout-promo-save">
            <Save className="mr-1 h-4 w-4" /> {saving ? 'Saving…' : dirty ? 'Save changes' : 'Saved'}
          </Button>
        </div>

        <div className="flex items-center gap-3">
          <Switch
            id="checkout-promo-enabled"
            checked={draft.enabled}
            onChange={() => setDraft((d) => ({ ...d, enabled: !d.enabled }))}
            disabled={!canWrite}
            label="Show the promo box on the checkout page"
          />
          <label htmlFor="checkout-promo-enabled" className="text-sm font-medium text-navy">
            Show the promo box on the checkout page {draft.enabled ? '(on)' : '(off)'}
          </label>
        </div>

        {!canWrite ? (
          <InlineAlert variant="info" title="Read-only access">Saving needs Billing catalog write permission.</InlineAlert>
        ) : null}
        {feedback ? (
          <InlineAlert variant={feedback.tone} title={feedback.tone === 'error' ? 'Error' : feedback.tone === 'warning' ? 'Check this' : 'Saved'}>
            {feedback.message}
          </InlineAlert>
        ) : null}
        {problem ? <p role="alert" className="text-sm text-danger-strong">{problem}</p> : null}

        <div className="grid gap-3 md:grid-cols-2">
          <div className="rounded-lg border border-border bg-background-light p-3">
            <p className="text-xs font-semibold uppercase tracking-wide text-muted">Live on the checkout page right now</p>
            <div className="mt-2 text-sm">
              {data.live ? (
                <span data-testid="checkout-promo-live">
                  <span className="font-mono font-semibold">{data.live.code}</span>
                  {data.live.label ? <span className="text-muted"> · {data.live.label}</span> : null}
                </span>
              ) : (
                <span className="text-muted" data-testid="checkout-promo-hidden">Hidden. {data.hiddenReason ?? ''}</span>
              )}
            </div>
          </div>
          <div className="rounded-lg border border-border bg-background-light p-3">
            <p className="text-xs font-semibold uppercase tracking-wide text-muted">Preview of what you have typed (not saved yet)</p>
            <div className="mt-2">
              {draft.enabled && featured?.code.trim() ? (
                <PromoCodeCopyButton key={featured.code} code={featured.code.trim()} label={featured.label.trim()} onFill={() => {}} />
              ) : (
                <span className="text-sm text-muted">No box will be shown.</span>
              )}
            </div>
          </div>
        </div>
      </Card>

      {draft.campaigns.map((campaign, index) => {
        const server = data.campaigns.find((c) => c.id === campaign.id);
        const chip = server && server.code === campaign.code ? codeStatus(server.couponStatus) : null;
        return (
          <Card key={campaign.id} className="space-y-3 p-5" data-testid="checkout-promo-campaign">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <label className="flex cursor-pointer items-center gap-2 text-sm font-semibold text-navy">
                <input
                  type="radio"
                  name="checkout-promo-featured"
                  checked={draft.featuredId === campaign.id}
                  onChange={() => setDraft((d) => ({ ...d, featuredId: campaign.id }))}
                  disabled={!canWrite}
                  className="h-4 w-4 accent-primary"
                />
                Featured at checkout (campaign {index + 1})
              </label>
              <div className="flex items-center gap-2">
                {chip ? <Badge variant={chip.variant}>{chip.text}</Badge> : <Badge variant="muted">Save to check the discount code</Badge>}
                <Button variant="ghost" onClick={() => removeCampaign(campaign.id)} disabled={!canWrite} aria-label={`Delete campaign ${campaign.name || campaign.code || index + 1}`}>
                  <Trash2 className="mr-1 h-4 w-4" /> Delete
                </Button>
              </div>
            </div>
            <div className="grid gap-4 md:grid-cols-2">
              <Input
                id={`promo-code-${campaign.id}`}
                label="Promo code"
                hint="Copied exactly as typed, e.g. BLACK15. It must exist in Billing > Coupons. No spaces."
                value={campaign.code}
                maxLength={64}
                onChange={(e) => update(campaign.id, { code: e.target.value.replace(/\s/g, '') })}
                disabled={!canWrite}
              />
              <Input
                id={`promo-name-${campaign.id}`}
                label="Campaign name (only you see this)"
                hint="e.g. Black Friday 2026"
                value={campaign.name}
                maxLength={80}
                onChange={(e) => update(campaign.id, { name: e.target.value })}
                disabled={!canWrite}
              />
              <div className="md:col-span-2">
                <Input
                  id={`promo-label-${campaign.id}`}
                  label="Text shown in the box (optional)"
                  hint="Candidates read this above the code, e.g. “Black Friday: 15% off”. Leave blank to show only the code."
                  value={campaign.label}
                  maxLength={120}
                  onChange={(e) => update(campaign.id, { label: e.target.value })}
                  disabled={!canWrite}
                />
              </div>
            </div>
          </Card>
        );
      })}

      <Button variant="outline" onClick={addCampaign} disabled={!canWrite || draft.campaigns.length >= 20} data-testid="checkout-promo-add">
        <Plus className="mr-1 h-4 w-4" /> Add campaign
      </Button>
    </div>
  );
}
