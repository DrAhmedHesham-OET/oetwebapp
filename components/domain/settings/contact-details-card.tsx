'use client';

import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { Input, Select } from '@/components/ui/form-controls';
import { useAuth } from '@/contexts/auth-context';
import { apiRequest } from '@/lib/api/client';
import { isPaperEligibleProfession } from '@/lib/billing/exam-format';
import { readErrorMessage } from '@/lib/read-error-message';

interface ContactDetails {
  mobileNumber: string | null;
  mobileCountryIso: string | null;
  examBookingStatus: string | null;
  examDate: string | null;
  examFormat: string | null;
  marketingEmailOptIn: boolean;
  marketingWhatsAppOptIn: boolean;
}

const BOOKING_OPTIONS = [
  { value: 'booked', label: 'Yes, I have booked my exam' },
  { value: 'not_booked', label: 'Not booked yet' },
  { value: 'not_sure', label: 'Not sure yet' },
];

const FORMAT_OPTIONS = [
  { value: 'computer', label: 'Computer-Based' },
  { value: 'paper', label: 'Paper-Based' },
  { value: 'home', label: 'OET@Home' },
];

/** Where a candidate corrects their mobile and exam booking, and turns each kind of marketing message on or off, at any time. */
export function ContactDetailsCard() {
  const queryClient = useQueryClient();
  const { user } = useAuth();
  // Paper-Based is Medicine and Nursing only (product rule 5 Dec 2026): for any other profession it is not listed, never shown disabled.
  // A Paper value saved earlier is shown as "not chosen" and is only ever sent again when the candidate picks a format themselves.
  const paperOffered = isPaperEligibleProfession(user?.activeProfessionId);
  const formatOptions = paperOffered ? FORMAT_OPTIONS : FORMAT_OPTIONS.filter((option) => option.value !== 'paper');
  const formField = (raw: string | null | undefined) => {
    const value = raw === 'unsure' ? '' : raw ?? '';
    return value === 'paper' && !paperOffered ? '' : value;
  };
  const query = useQuery({
    queryKey: ['me', 'contact-details'],
    queryFn: () => apiRequest<ContactDetails>('/v1/me/contact-details'),
  });

  const [mobile, setMobile] = useState('');
  const [booking, setBooking] = useState('');
  const [examDate, setExamDate] = useState('');
  const [examFormat, setExamFormat] = useState('');
  const [marketingEmail, setMarketingEmail] = useState(false);
  const [marketingWhatsApp, setMarketingWhatsApp] = useState(false);

  useEffect(() => {
    const current = query.data;
    if (!current) return;
    // eslint-disable-next-line react-hooks/set-state-in-effect -- the form starts from the server's values once they arrive
    setMobile(current.mobileNumber ?? '');
    setBooking(current.examBookingStatus ?? '');
    setExamDate(current.examDate ?? '');
    setExamFormat(formField(current.examFormat));
    setMarketingEmail(current.marketingEmailOptIn);
    setMarketingWhatsApp(current.marketingWhatsAppOptIn);
    // eslint-disable-next-line react-hooks/exhaustive-deps -- formField only depends on paperOffered
  }, [query.data, paperOffered]);

  // Only a field the candidate changed is sent, so a past exam date or an old-format number cannot block saving something else.
  const data = query.data;
  const mobileChanged = mobile.trim() !== (data?.mobileNumber ?? '').trim();
  const bookingChanged = booking !== (data?.examBookingStatus ?? '')
    || examDate !== (data?.examDate ?? '')
    || examFormat !== formField(data?.examFormat);

  const save = useMutation({
    mutationFn: () =>
      apiRequest('/v1/me/contact-details', {
        method: 'PUT',
        body: JSON.stringify({
          mobileNumber: mobileChanged ? mobile.trim() : null,
          mobileCountryIso: data?.mobileCountryIso ?? null,
          examBookingStatus: bookingChanged && booking ? booking : null,
          examDate: bookingChanged && booking === 'booked' ? examDate || null : null,
          examFormat: bookingChanged && booking === 'booked' ? examFormat || null : null,
          marketingEmailOptIn: marketingEmail,
          marketingWhatsAppOptIn: marketingWhatsApp,
        }),
      }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['me', 'contact-details'] }),
  });

  if (query.isLoading || query.isError) return null;

  return (
    <Card className="space-y-4 p-5">
      <div>
        <h2 className="text-lg font-bold text-navy">Contact and exam details</h2>
        <p className="text-sm text-muted">Keep these up to date. Marketing messages are optional and separate from service contact.</p>
      </div>

      <Input
        label="Mobile number"
        hint="Include the country code, for example +447911123456."
        value={mobile}
        inputMode="tel"
        autoComplete="tel"
        onChange={(event) => setMobile(event.target.value)}
      />

      <Select
        label="Have you booked your OET exam?"
        placeholder="Choose an answer"
        options={BOOKING_OPTIONS}
        value={booking}
        onChange={(event) => setBooking(event.target.value)}
      />

      {booking === 'booked' ? (
        <div className="grid gap-4 sm:grid-cols-2">
          <Input
            label="When is your exam?"
            type="date"
            required
            min={new Date().toISOString().slice(0, 10)}
            value={examDate}
            onChange={(event) => setExamDate(event.target.value)}
          />
          <Select
            label="Exam Format"
            placeholder="Choose a format"
            options={formatOptions}
            value={examFormat}
            onChange={(event) => setExamFormat(event.target.value)}
          />
        </div>
      ) : null}

      <fieldset className="space-y-2">
        <legend className="text-sm font-semibold text-navy">Updates from Dr Hesham (optional)</legend>
        <label className="flex items-center gap-2 text-sm text-navy" htmlFor="contactMarketingEmail">
          <input id="contactMarketingEmail" type="checkbox" checked={marketingEmail} onChange={(event) => setMarketingEmail(event.target.checked)} />
          Receive OET tips by email
        </label>
        <label className="flex items-center gap-2 text-sm text-navy" htmlFor="contactMarketingWhatsApp">
          <input id="contactMarketingWhatsApp" type="checkbox" checked={marketingWhatsApp} onChange={(event) => setMarketingWhatsApp(event.target.checked)} />
          Receive OET offers on WhatsApp
        </label>
      </fieldset>

      {save.isError ? <InlineAlert variant="error">{readErrorMessage(save.error, 'We could not save your details. Please try again.')}</InlineAlert> : null}
      {save.isSuccess ? <InlineAlert variant="success">Your details are saved.</InlineAlert> : null}

      <Button variant="primary" onClick={() => save.mutate()} disabled={save.isPending}>
        {save.isPending ? 'Saving…' : 'Save details'}
      </Button>
    </Card>
  );
}
