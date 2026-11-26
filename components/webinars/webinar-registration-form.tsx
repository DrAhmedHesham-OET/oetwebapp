'use client';

import { useEffect, useMemo, useRef, useState, type FormEvent } from 'react';
import { CalendarPlus, CheckCircle2, MailCheck } from 'lucide-react';
import { useAuth } from '@/contexts/auth-context';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Checkbox, Input, Select } from '@/components/ui/form-controls';
import { isApiError } from '@/lib/api/client';
import {
  registerForWebinar,
  resendWebinarInvitation,
  type WebinarFormConfig,
  type WebinarRegisterResult,
} from '@/lib/api/webinars';

type Fields = 'firstName' | 'lastName' | 'email' | 'phone' | 'profession' | 'country' | 'privacyAccepted';

const EMAIL_PATTERN = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
const PHONE_PATTERN = /^\+?[0-9][0-9 ()-]{5,23}$/;

function splitName(displayName: string | null | undefined): [string, string] {
  const parts = (displayName ?? '').trim().split(/\s+/).filter(Boolean);
  if (parts.length === 0) return ['', ''];
  return [parts[0], parts.slice(1).join(' ')];
}

/** Campaign attribution from the address (utm_source / source / ref), otherwise "website". */
function readSource(): { source: string; sourceCampaign?: string } {
  if (typeof window === 'undefined') return { source: 'website' };
  const params = new URLSearchParams(window.location.search);
  const source = params.get('utm_source') ?? params.get('source') ?? params.get('ref') ?? 'website';
  const campaign = params.get('utm_campaign') ?? undefined;
  return { source: source.slice(0, 120), sourceCampaign: campaign?.slice(0, 200) };
}

export function WebinarRegistrationForm({ slug, form, calendarUrl, title }: {
  slug: string;
  form: WebinarFormConfig;
  calendarUrl: string;
  title: string;
}) {
  const { user } = useAuth();
  const [first, last] = useMemo(() => splitName(user?.displayName), [user?.displayName]);
  const [values, setValues] = useState({
    firstName: first,
    lastName: last,
    email: user?.email ?? '',
    phone: '',
    profession: '',
    country: '',
    marketingConsent: false,
    privacyAccepted: false,
    website: '',
  });
  const [errors, setErrors] = useState<Partial<Record<Fields, string>>>({});
  const [formError, setFormError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);
  const [result, setResult] = useState<WebinarRegisterResult | null>(null);
  const [resendState, setResendState] = useState<{ busy: boolean; message: string | null }>({ busy: false, message: null });
  const resultRef = useRef<HTMLDivElement>(null);

  // The session loads after the first paint: prefill a signed-in visitor's details once, without overwriting typing.
  useEffect(() => {
    if (!user) return;
    setValues((current) => ({
      ...current,
      firstName: current.firstName || first,
      lastName: current.lastName || last,
      email: current.email || user.email || '',
    }));
  }, [user, first, last]);

  const set = <K extends keyof typeof values>(key: K, value: (typeof values)[K]) => {
    setValues((current) => ({ ...current, [key]: value }));
    if (key in errors) setErrors((current) => ({ ...current, [key as Fields]: undefined }));
  };

  function validate(): Partial<Record<Fields, string>> {
    const next: Partial<Record<Fields, string>> = {};
    if (!values.firstName.trim()) next.firstName = 'Enter your first name.';
    if (!values.lastName.trim()) next.lastName = 'Enter your last name.';
    if (!EMAIL_PATTERN.test(values.email.trim())) next.email = 'Enter a valid email address, for example name@example.com.';
    if (form.phoneField === 'required' && !values.phone.trim()) next.phone = 'Enter your WhatsApp / mobile number.';
    if (values.phone.trim() && !PHONE_PATTERN.test(values.phone.trim())) next.phone = 'Include the country code, for example +44 7700 900123.';
    if (form.professionField === 'required' && !values.profession) next.profession = 'Choose your profession.';
    if (form.countryField === 'required' && !values.country.trim()) next.country = 'Enter your country.';
    if (!values.privacyAccepted) next.privacyAccepted = 'Please confirm you have read the privacy notice.';
    return next;
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    setFormError(null);
    const found = validate();
    setErrors(found);
    if (Object.keys(found).length > 0) {
      const firstField = Object.keys(found)[0];
      document.getElementById(`webinar-${firstField}`)?.focus();
      return;
    }

    setSubmitting(true);
    try {
      const response = await registerForWebinar(slug, {
        firstName: values.firstName.trim(),
        lastName: values.lastName.trim(),
        email: values.email.trim(),
        phone: form.phoneField === 'hidden' ? undefined : values.phone.trim() || undefined,
        profession: form.professionField === 'hidden' ? undefined : values.profession || undefined,
        country: form.countryField === 'hidden' ? undefined : values.country.trim() || undefined,
        marketingConsent: values.marketingConsent,
        privacyAccepted: values.privacyAccepted,
        formToken: form.formToken,
        website: values.website,
        ...readSource(),
      });
      setResult(response);
      requestAnimationFrame(() => resultRef.current?.focus());
    } catch (error) {
      if (isApiError(error)) {
        const fieldErrors: Partial<Record<Fields, string>> = {};
        for (const item of error.fieldErrors) fieldErrors[item.field as Fields] = item.message;
        setErrors(fieldErrors);
        setFormError(error.userMessage || error.message);
      } else {
        setFormError('We could not register you just now. Please check your connection and try again.');
      }
    } finally {
      setSubmitting(false);
    }
  }

  async function resend() {
    setResendState({ busy: true, message: null });
    try {
      const response = await resendWebinarInvitation(slug, values.email.trim(), form.formToken, values.website);
      setResendState({ busy: false, message: response.message });
    } catch (error) {
      setResendState({ busy: false, message: isApiError(error) ? error.userMessage || error.message : 'Please try again in a few minutes.' });
    }
  }

  if (result) {
    const confirmed = result.registrationStatus === 'confirmed';
    const variant = result.outcome === 'already_registered' ? 'info' : confirmed ? 'success' : 'warning';
    return (
      <div ref={resultRef} tabIndex={-1} className="space-y-4 outline-none" aria-live="polite">
        <InlineAlert variant={variant} title={result.outcome === 'already_registered' ? 'You are already registered' : confirmed ? 'Registration confirmed' : 'Registration received'} live="polite">
          {/* The message holds the visitor's email address: a long one must wrap on a phone. */}
          <span className="[overflow-wrap:anywhere]">{result.message}</span>
        </InlineAlert>
        <div className="rounded-2xl border border-border bg-background-light p-4 text-sm text-navy">
          <p className="flex items-start gap-2 font-semibold">
            {confirmed ? <CheckCircle2 className="mt-0.5 h-4 w-4 text-success" aria-hidden="true" /> : <MailCheck className="mt-0.5 h-4 w-4 text-info" aria-hidden="true" />}
            <span>{result.title}</span>
          </p>
          <p className="mt-1 text-muted">{result.whenText}</p>
          <p className="mt-2 text-muted">Check your email (and the spam or promotions folder). Your joining link is personal: please do not share it.</p>
        </div>
        <div className="flex flex-wrap gap-2">
          <Button asChild variant="outline" size="sm">
            <a href={calendarUrl}><CalendarPlus className="me-1.5 h-4 w-4" aria-hidden="true" />Add to calendar</a>
          </Button>
          {result.canResend ? (
            <Button variant="ghost" size="sm" onClick={resend} loading={resendState.busy} disabled={resendState.busy}>
              Send my invitation again
            </Button>
          ) : null}
        </div>
        {resendState.message ? <p className="text-sm text-muted" role="status">{resendState.message}</p> : null}
      </div>
    );
  }

  const professionOptions = form.professions.map((p) => ({ value: p, label: p }));
  return (
    <form onSubmit={submit} noValidate className="space-y-4" aria-label={`Register for ${title}`}>
      {user?.isEmailVerified ? (
        <p className="text-xs text-muted">Signed in as {user.email}. Register with this address and the webinar also appears in your account.</p>
      ) : null}
      {formError ? <InlineAlert variant="error">{formError}</InlineAlert> : null}
      <div className="grid gap-4 sm:grid-cols-2">
        <Input id="webinar-firstName" label="First name" autoComplete="given-name" required value={values.firstName}
          onChange={(e) => set('firstName', e.target.value)} error={errors.firstName} maxLength={100} />
        <Input id="webinar-lastName" label="Last name" autoComplete="family-name" required value={values.lastName}
          onChange={(e) => set('lastName', e.target.value)} error={errors.lastName} maxLength={100} />
      </div>
      <Input id="webinar-email" type="email" label="Email" autoComplete="email" inputMode="email" required value={values.email}
        onChange={(e) => set('email', e.target.value)} error={errors.email} maxLength={256} hint="Your confirmation and personal Zoom link go to this address." />
      {form.phoneField !== 'hidden' ? (
        <Input id="webinar-phone" type="tel" label={`WhatsApp / mobile${form.phoneField === 'optional' ? ' (optional)' : ''}`} autoComplete="tel"
          inputMode="tel" value={values.phone} onChange={(e) => set('phone', e.target.value)} error={errors.phone} maxLength={40}
          placeholder="+44 7700 900123" hint="Include your country code." />
      ) : null}
      {form.professionField !== 'hidden' ? (
        <Select id="webinar-profession" label={`Profession${form.professionField === 'optional' ? ' (optional)' : ''}`} options={professionOptions}
          placeholder="Choose your profession" value={values.profession} onChange={(e) => set('profession', e.target.value)} error={errors.profession} />
      ) : null}
      {form.countryField !== 'hidden' ? (
        <Input id="webinar-country" label={`Country${form.countryField === 'optional' ? ' (optional)' : ''}`} autoComplete="country-name"
          value={values.country} onChange={(e) => set('country', e.target.value)} error={errors.country} maxLength={80} />
      ) : null}

      {/* Spam trap: hidden from people and screen readers; bots fill every field. */}
      <div aria-hidden="true" className="absolute -left-[9999px] h-px w-px overflow-hidden">
        <label htmlFor="webinar-website">Leave this field empty</label>
        <input id="webinar-website" name="website" type="text" tabIndex={-1} autoComplete="off" value={values.website}
          onChange={(e) => set('website', e.target.value)} />
      </div>

      <Checkbox id="webinar-marketingConsent" label={form.marketingConsentLabel} checked={values.marketingConsent}
        onChange={(e) => set('marketingConsent', e.target.checked)} />
      <div className="space-y-1.5">
        <Checkbox id="webinar-privacyAccepted" label="I have read the privacy notice below and agree to my details being used to register me for this webinar."
          checked={values.privacyAccepted} onChange={(e) => set('privacyAccepted', e.target.checked)} aria-invalid={!!errors.privacyAccepted}
          aria-describedby="webinar-privacy-notice" />
        {errors.privacyAccepted ? <p className="text-xs text-danger-strong">{errors.privacyAccepted}</p> : null}
        <p id="webinar-privacy-notice" className="text-xs leading-5 text-muted">
          {form.privacyNotice}{' '}
          <a href={form.privacyPolicyUrl} target="_blank" rel="noopener noreferrer" className="font-semibold text-primary underline">Privacy policy</a>
        </p>
      </div>
      <Button type="submit" fullWidth loading={submitting} disabled={submitting}>
        Register for Free
      </Button>
    </form>
  );
}
