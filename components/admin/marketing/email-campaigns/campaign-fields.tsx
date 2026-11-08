'use client';

import { useMemo, useRef, useState } from 'react';
import { Trash2, Upload } from 'lucide-react';

import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { Input } from '@/components/admin/ui/input';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { Textarea } from '@/components/admin/ui/textarea';
import { toast } from '@/components/ui/toaster';
import {
  removeEmailCampaignImage,
  uploadEmailCampaignImage,
  type EmailCampaignCouponOption,
  type EmailCampaignDestinationKind,
  type EmailCampaignDestinations,
  type EmailCampaignView,
} from '@/lib/api/admin-email-campaigns';
import { MarkupTextarea } from './markup-textarea';
import { RadioCard } from './radio-card';
import { AUDIENCE_OPTIONS, SEGMENT_HELP, errorMessage, type CampaignForm } from './shared';
import { usePosterDataUrl } from './use-poster-data-url';

const MAX_BODY_LENGTH = 20000;
const POSTER_TYPES = ['image/jpeg', 'image/png', 'image/webp'];

const DESTINATION_OPTIONS: ReadonlyArray<{ value: EmailCampaignDestinationKind; title: string; help: string }> = [
  { value: 'none', title: 'No button', help: 'The email has no call-to-action button.' },
  { value: 'packages', title: 'Subscription & Packages', help: 'Opens the real Subscription & Packages page of the Web App.' },
  { value: 'app_page', title: 'A page in the app', help: 'Pick one page from the approved list.' },
  { value: 'custom_url', title: 'A web address (https)', help: 'Any public https address that passes the safety checks.' },
];

function PosterField({
  campaign,
  altText,
  onAltTextChange,
  maxKb,
  disabled,
  onPosterChanged,
}: {
  campaign: EmailCampaignView | null;
  altText: string;
  onAltTextChange: (value: string) => void;
  maxKb: number;
  disabled: boolean;
  onPosterChanged: (view: EmailCampaignView, removed: boolean) => void;
}) {
  const inputRef = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState<'upload' | 'remove' | null>(null);
  const [error, setError] = useState<string | null>(null);
  const imageUrl = campaign?.imageUrl ?? null;
  const { dataUrl, failed } = usePosterDataUrl(imageUrl);

  const upload = async (file: File | undefined) => {
    if (!file || !campaign) return;
    setError(null);
    if (!POSTER_TYPES.includes(file.type)) {
      setError('Upload a JPG, PNG or WEBP image.');
      return;
    }
    if (file.size > maxKb * 1024) {
      setError(`That poster is larger than ${maxKb.toLocaleString('en-GB')} KB. Use a smaller JPG, PNG or WEBP.`);
      return;
    }
    setBusy('upload');
    try {
      const view = await uploadEmailCampaignImage(campaign.id, file);
      onPosterChanged(view, false);
      toast.success('Poster uploaded. The content changed, so send a new test email.', { id: `email-campaign-poster-${campaign.id}` });
    } catch (err) {
      setError(errorMessage(err, 'The poster could not be uploaded.'));
    } finally {
      setBusy(null);
      if (inputRef.current) inputRef.current.value = '';
    }
  };

  const remove = async () => {
    if (!campaign) return;
    setError(null);
    setBusy('remove');
    try {
      const view = await removeEmailCampaignImage(campaign.id);
      onPosterChanged(view, true);
      toast.success('Poster removed.', { id: `email-campaign-poster-${campaign.id}` });
    } catch (err) {
      setError(errorMessage(err, 'The poster could not be removed.'));
    } finally {
      setBusy(null);
    }
  };

  if (!campaign) {
    return (
      <p className="text-sm text-admin-fg-muted">
        Save the campaign once to add a poster. The poster is optional: without one the email simply has no picture.
      </p>
    );
  }

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center gap-2">
        <input
          ref={inputRef}
          type="file"
          accept="image/jpeg,image/png,image/webp"
          className="sr-only"
          tabIndex={-1}
          aria-label="Poster image file"
          disabled={disabled || busy !== null}
          onChange={(event) => void upload(event.target.files?.[0])}
        />
        <Button
          type="button"
          variant="secondary"
          size="sm"
          disabled={disabled}
          loading={busy === 'upload'}
          loadingText="Uploading..."
          startIcon={<Upload className="h-3.5 w-3.5" />}
          onClick={() => inputRef.current?.click()}
        >
          {imageUrl ? 'Replace poster' : 'Upload poster'}
        </Button>
        {imageUrl ? (
          <Button
            type="button"
            variant="ghost"
            size="sm"
            disabled={disabled}
            loading={busy === 'remove'}
            loadingText="Removing..."
            startIcon={<Trash2 className="h-3.5 w-3.5" />}
            onClick={() => void remove()}
          >
            Remove poster
          </Button>
        ) : null}
        <span className="text-xs text-admin-fg-muted">
          JPG, PNG or WEBP, up to {maxKb.toLocaleString('en-GB')} KB. JPG or PNG shows everywhere (some Outlook versions do not show WEBP).
        </span>
      </div>

      {error ? (
        <p role="alert" className="text-sm text-[var(--admin-danger)]">
          {error}
        </p>
      ) : null}

      {imageUrl ? (
        <div className="space-y-3">
          {dataUrl ? (
            // eslint-disable-next-line @next/next/no-img-element
            <img
              src={dataUrl}
              alt={altText || 'Campaign poster'}
              className="max-h-56 w-auto max-w-full rounded-admin border border-admin-border object-contain"
            />
          ) : failed ? (
            <p className="text-xs text-admin-fg-muted">The poster is saved but could not be shown here. It will still appear in the email.</p>
          ) : (
            <p className="text-xs text-admin-fg-muted" role="status">
              Loading the poster...
            </p>
          )}
          <Input
            label="Poster description (alt text)"
            hint="Shown to people whose email hides images and read aloud by screen readers. Describe the poster in a short sentence."
            value={altText}
            maxLength={300}
            disabled={disabled}
            onChange={(event) => onAltTextChange(event.target.value)}
          />
        </div>
      ) : null}
    </div>
  );
}

/**
 * Every editable part of one campaign: wording, poster, optional code, button and audience. Nothing here knows about a season or an
 * offer: it is all data on the campaign. The page above owns the state and the Save button.
 */
export function CampaignFields({
  form,
  onChange,
  campaign,
  coupons,
  destinations,
  maxImageKb,
  disabled,
  onPosterChanged,
}: {
  form: CampaignForm;
  onChange: (patch: Partial<CampaignForm>) => void;
  campaign: EmailCampaignView | null;
  coupons: EmailCampaignCouponOption[];
  destinations: EmailCampaignDestinations | null;
  maxImageKb: number;
  disabled: boolean;
  onPosterChanged: (view: EmailCampaignView, removed: boolean) => void;
}) {
  const [pageQuery, setPageQuery] = useState('');

  const couponOptions = useMemo(() => {
    const options = [{ value: '', label: 'No coupon' }];
    for (const coupon of coupons) {
      options.push({
        value: coupon.id,
        label: `${coupon.code} - ${coupon.offer} (${coupon.effectiveStatus}, ${coupon.applies})`,
      });
    }
    // A code that is no longer live is not in the list, but it must stay visible while it is still chosen.
    if (form.couponId && !coupons.some((coupon) => coupon.id === form.couponId)) {
      options.push({ value: form.couponId, label: `${campaign?.couponCode ?? form.couponId} (no longer live - choose another)` });
    }
    return options;
  }, [coupons, form.couponId, campaign?.couponCode]);

  const pageOptions = useMemo(() => {
    const pages = destinations?.pages ?? [];
    const needle = pageQuery.trim().toLowerCase();
    const matching = needle ? pages.filter((page) => `${page.title} ${page.path} ${page.group}`.toLowerCase().includes(needle)) : pages;
    const shown = matching.slice(0, 200);
    const chosen = pages.find((page) => page.id === form.destinationValue);
    if (chosen && !shown.some((page) => page.id === chosen.id)) shown.unshift(chosen);
    return shown.map((page) => ({ value: page.id, label: `${page.title} - ${page.path}` }));
  }, [destinations, pageQuery, form.destinationValue]);

  const hasCoupon = form.couponId.length > 0;
  const couponNeedsAppDestination = hasCoupon && form.destinationKind !== 'packages' && form.destinationKind !== 'app_page';

  return (
    <div className="space-y-5">
      <Card>
        <CardHeader>
          <CardTitle>Message</CardTitle>
        </CardHeader>
        <CardContent className="space-y-4">
          <Input
            label="Campaign name"
            hint="For you only. It is never shown to the people who get the email."
            required
            maxLength={200}
            value={form.name}
            disabled={disabled}
            onChange={(event) => onChange({ name: event.target.value })}
          />
          <Input
            label="Subject"
            hint={`${form.subject.length} characters. Under 78 is safest: longer subjects are cut off in many inboxes.`}
            maxLength={300}
            value={form.subject}
            disabled={disabled}
            onChange={(event) => onChange({ subject: event.target.value })}
          />
          <Input
            label="Preheader (optional)"
            hint="The grey preview line shown after the subject in the inbox."
            maxLength={300}
            value={form.preheader}
            disabled={disabled}
            onChange={(event) => onChange({ preheader: event.target.value })}
          />
          <Input
            label="Headline (optional)"
            hint="A large line above the message. Leave blank for none."
            maxLength={200}
            value={form.headline}
            disabled={disabled}
            onChange={(event) => onChange({ headline: event.target.value })}
          />
          <MarkupTextarea
            label="Message"
            value={form.body}
            maxLength={MAX_BODY_LENGTH}
            disabled={disabled}
            onChange={(body) => onChange({ body })}
          />
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Poster (optional)</CardTitle>
        </CardHeader>
        <CardContent>
          <PosterField
            campaign={campaign}
            altText={form.imageAltText}
            onAltTextChange={(imageAltText) => onChange({ imageAltText })}
            maxKb={maxImageKb}
            disabled={disabled}
            onPosterChanged={onPosterChanged}
          />
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Discount code and button</CardTitle>
        </CardHeader>
        <CardContent className="space-y-4">
          <NativeSelect
            label="Discount code (optional)"
            hint="Only live or scheduled codes from Marketing > Discount codes. The code is shown in the email and handed to checkout when the person clicks the button."
            value={form.couponId}
            options={couponOptions}
            disabled={disabled}
            onChange={(event) => onChange({ couponId: event.target.value })}
          />
          {hasCoupon ? (
            <Input
              label="Terms line (optional)"
              hint="Shown under the code, for example the dates or products it applies to."
              maxLength={500}
              value={form.termsText}
              disabled={disabled}
              onChange={(event) => onChange({ termsText: event.target.value })}
            />
          ) : null}

          <Input
            label="Button label"
            hint="For example Choose your package. Leave blank, with No button below, for an email without a button."
            maxLength={80}
            value={form.ctaLabel}
            disabled={disabled}
            onChange={(event) => onChange({ ctaLabel: event.target.value })}
          />

          <fieldset className="space-y-2" disabled={disabled}>
            <legend className="mb-1.5 text-sm font-medium text-admin-fg-strong">Button goes to</legend>
            <div className="grid gap-2 sm:grid-cols-2">
              {DESTINATION_OPTIONS.map((option) => (
                <RadioCard
                  key={option.value}
                  name="email-campaign-destination"
                  value={option.value}
                  checked={form.destinationKind === option.value}
                  onSelect={(value) => onChange({ destinationKind: value as EmailCampaignDestinationKind })}
                  title={option.title}
                  help={option.help}
                  disabled={disabled}
                />
              ))}
            </div>
          </fieldset>

          {form.destinationKind === 'app_page' ? (
            <div className="space-y-2">
              <Input
                label="Search the page list"
                type="search"
                placeholder="Type part of a page name or address"
                value={pageQuery}
                disabled={disabled}
                onChange={(event) => setPageQuery(event.target.value)}
              />
              <NativeSelect
                label="Page in the app"
                placeholder="Choose a page"
                value={form.destinationValue}
                options={pageOptions}
                disabled={disabled || !destinations}
                onChange={(event) => onChange({ destinationValue: event.target.value })}
                hint={destinations ? `${destinations.pages.length.toLocaleString('en-GB')} approved pages.` : 'Loading the approved pages...'}
              />
            </div>
          ) : null}

          {form.destinationKind === 'custom_url' ? (
            <Input
              label="Web address"
              type="url"
              placeholder="https://"
              hint="Must be a public https address. The send review checks that it opens."
              maxLength={1000}
              value={form.destinationValue}
              disabled={disabled}
              onChange={(event) => onChange({ destinationValue: event.target.value })}
            />
          ) : null}

          {couponNeedsAppDestination ? (
            <p role="status" className="text-sm text-[var(--admin-warning)]">
              A code can only be carried to checkout when the button opens Subscription &amp; Packages or a page in the app.
            </p>
          ) : null}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Audience</CardTitle>
        </CardHeader>
        <CardContent className="space-y-4">
          <fieldset className="space-y-2" disabled={disabled}>
            <legend className="mb-1.5 text-sm font-medium text-admin-fg-strong">Who may receive this campaign</legend>
            <div className="grid gap-2 sm:grid-cols-2">
              {AUDIENCE_OPTIONS.map((option) => (
                <RadioCard
                  key={option.value}
                  name="email-campaign-audience"
                  value={option.value}
                  checked={form.audienceMode === option.value}
                  onSelect={(value) => onChange({ audienceMode: value as CampaignForm['audienceMode'] })}
                  title={option.title}
                  help={option.help}
                  disabled={disabled}
                />
              ))}
            </div>
            <p className="text-xs text-admin-fg-muted">
              This is a legal choice, not only a targeting one. People who unsubscribed or were suppressed are always left out, and the count is
              checked again for every send.
            </p>
          </fieldset>

          <details className="rounded-admin border border-admin-border p-3">
            <summary className="cursor-pointer text-sm font-medium text-admin-fg-strong">Advanced: narrow the audience (optional)</summary>
            <div className="mt-3">
              <Textarea
                label="Segment filter"
                rows={3}
                className="font-mono text-[13px]"
                placeholder='{"professions": ["nursing"]}'
                value={form.segmentJson}
                disabled={disabled}
                onChange={(event) => onChange({ segmentJson: event.target.value })}
                hint={SEGMENT_HELP}
              />
            </div>
          </details>

          <label className="flex cursor-pointer items-start gap-2.5 text-sm">
            <input
              type="checkbox"
              className="mt-0.5 h-4 w-4 shrink-0 accent-[var(--admin-primary)]"
              checked={form.isTemplate}
              disabled={disabled}
              onChange={(event) => onChange({ isTemplate: event.target.checked })}
            />
            <span>
              <span className="block font-medium text-admin-fg-strong">Save as template</span>
              <span className="block text-xs text-admin-fg-muted">
                Shows it in the Templates view so you can duplicate it for the next campaign. Duplicating a template makes a normal draft.
              </span>
            </span>
          </label>
        </CardContent>
      </Card>
    </div>
  );
}
