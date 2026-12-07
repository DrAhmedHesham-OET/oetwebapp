'use client';

import { useState } from 'react';
import { errorText } from '@/components/mock-exams/candidate-mock-ui';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Checkbox, Input } from '@/components/ui/form-controls';
import { Modal } from '@/components/ui/modal';
import { Skeleton } from '@/components/ui/skeleton';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import { isApiError } from '@/lib/api/client';
import {
  bookMockExamMentor,
  fetchMockExamSlots,
  forfeitMockExamSpeaking,
  type MockExamPolicy,
  type MockExamSitting,
  type MockExamSlot,
} from '@/lib/api/mock-exams';

const BOOKING_STATUS_TEXT: Record<string, string> = {
  completed: 'Your appointment took place.',
  no_show: 'This appointment was recorded as missed.',
  incomplete: 'This appointment could not be completed.',
  forfeited: 'You gave up this Speaking appointment.',
  cancelled_platform: 'We cancelled this appointment. Please choose a new time.',
};

/** Real Speaking Mentor appointment: slot picker, the verbatim policy, booking, reschedule and the double-confirmed forfeit. */
export function CandidateMentorBooking({
  sitting,
  policy,
  onChanged,
}: {
  sitting: MockExamSitting;
  policy: MockExamPolicy;
  onChanged: (sitting: MockExamSitting) => void;
}) {
  const { timeZone, format, formatLocale } = useLearnerTimeZone();
  const [picking, setPicking] = useState(false);
  const [slots, setSlots] = useState<MockExamSlot[] | null>(null);
  const [selected, setSelected] = useState<MockExamSlot | null>(null);
  const [accepted, setAccepted] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [forfeitOpen, setForfeitOpen] = useState(false);
  const [forfeitTicked, setForfeitTicked] = useState(false);
  const [forfeitText, setForfeitText] = useState('');

  const booking = sitting.booking;
  const confirmed = booking?.status === 'confirmed' ? booking : null;
  const speaking = sitting.sections.find((s) => s.component === 'speaking');
  const open =
    ['selected', 'in_progress', 'awaiting_speaking', 'awaiting_results'].includes(sitting.state) &&
    speaking != null &&
    !['scored', 'not_completed', 'forfeited', 'assessing'].includes(speaking.state);

  const loadSlots = async () => {
    setPicking(true);
    setSelected(null);
    setAccepted(false);
    setError(null);
    setSlots(null);
    try {
      setSlots((await fetchMockExamSlots(sitting.id)).slots);
    } catch (err) {
      setError(errorText(err, 'Appointment times could not be loaded. Please try again.'));
      setSlots([]);
    }
  };

  const book = async () => {
    if (!selected) return;
    setBusy(true);
    setError(null);
    try {
      onChanged(await bookMockExamMentor(sitting.id, selected, policy.version, timeZone, Boolean(confirmed)));
      setPicking(false);
    } catch (err) {
      setError(errorText(err, 'This appointment could not be booked. Please try again.'));
      if (isApiError(err) && err.code === 'mock_exam_slot_taken') void loadSlots();
    } finally {
      setBusy(false);
    }
  };

  const forfeit = async () => {
    setBusy(true);
    setError(null);
    try {
      onChanged(await forfeitMockExamSpeaking(sitting.id, policy.version));
      setForfeitOpen(false);
    } catch (err) {
      setError(errorText(err, 'Speaking could not be forfeited. Please try again.'));
    } finally {
      setBusy(false);
    }
  };

  const days = new Map<string, MockExamSlot[]>();
  for (const slot of slots ?? []) {
    const day = formatLocale(slot.startUtc, 'date', 'en-GB', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
    days.set(day, [...(days.get(day) ?? []), slot]);
  }

  return (
    <div className="space-y-3">
      {confirmed ? (
        <div className="rounded-2xl border border-border bg-background-light px-4 py-3 text-sm text-navy">
          <p className="font-semibold">Your Speaking appointment on Zoom</p>
          <p>
            {format(confirmed.startUtc, 'dateTimeZone')}
            {confirmed.mentor ? ` with ${confirmed.mentor}` : ''}
          </p>
          <p className="mt-1 text-xs text-muted">
            The Join button appears here 15 minutes before the start.
            {confirmed.canReschedule
              ? ` You can reschedule until ${format(confirmed.rescheduleDeadline)} (${confirmed.rescheduleCount} of ${confirmed.rescheduleLimit} reschedules used).`
              : ' Rescheduling is no longer available for this appointment.'}
          </p>
          <div className="mt-3 flex flex-wrap gap-2">
            {confirmed.joinOpen && confirmed.joinUrl ? (
              <Button asChild size="sm">
                <a href={confirmed.joinUrl} target="_blank" rel="noopener noreferrer">Join on Zoom</a>
              </Button>
            ) : null}
            {confirmed.canReschedule && open && !picking ? (
              <Button size="sm" variant="outline" onClick={() => void loadSlots()}>Reschedule</Button>
            ) : null}
          </div>
        </div>
      ) : booking && BOOKING_STATUS_TEXT[booking.status] ? (
        <p className="text-sm text-muted">{BOOKING_STATUS_TEXT[booking.status]}</p>
      ) : null}

      {open && !confirmed && !picking ? (
        <Button size="sm" onClick={() => void loadSlots()}>Choose an appointment time</Button>
      ) : null}

      {open && picking ? (
        <div className="space-y-3 rounded-2xl border border-border p-4">
          <p className="text-sm font-semibold text-navy">
            {confirmed ? 'Choose a new time' : 'Choose a time'} (times shown in {timeZone})
          </p>
          {slots === null ? (
            <Skeleton className="h-24 w-full" />
          ) : slots.length === 0 ? (
            <p className="text-sm text-muted">No appointment times are open right now. Please check again later.</p>
          ) : (
            <div className="max-h-80 space-y-3 overflow-y-auto">
              {[...days.entries()].map(([day, daySlots]) => (
                <div key={day}>
                  <p className="text-xs font-semibold uppercase tracking-wide text-muted">{day}</p>
                  <div className="mt-1 flex flex-wrap gap-2">
                    {daySlots.map((slot) => {
                      const isSelected = selected?.mentorId === slot.mentorId && selected.startUtc === slot.startUtc;
                      return (
                        <Button
                          key={`${slot.mentorId}-${slot.startUtc}`}
                          size="sm"
                          variant={isSelected ? 'primary' : 'outline'}
                          aria-pressed={isSelected}
                          onClick={() => setSelected(slot)}
                        >
                          {format(slot.startUtc, 'time')} · {slot.mentor}
                        </Button>
                      );
                    })}
                  </div>
                </div>
              ))}
            </div>
          )}
          <InlineAlert variant="warning" live="polite">{policy.warning}</InlineAlert>
          <Checkbox label="I have read and accept this policy" checked={accepted} required onChange={(event) => setAccepted(event.target.checked)} />
          <div className="flex flex-wrap gap-2">
            <Button onClick={() => void book()} loading={busy} disabled={!selected || !accepted || busy}>
              {confirmed ? 'Confirm new time' : 'Book this appointment'}
            </Button>
            <Button variant="ghost" onClick={() => setPicking(false)} disabled={busy}>Close</Button>
          </div>
        </div>
      ) : null}

      {open ? (
        <Button
          size="sm"
          variant="ghost"
          onClick={() => {
            setForfeitTicked(false);
            setForfeitText('');
            setForfeitOpen(true);
          }}
        >
          Give up Speaking
        </Button>
      ) : null}

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

      <Modal open={forfeitOpen} onClose={() => setForfeitOpen(false)} title="Give up your Speaking appointment?" size="md">
        <div className="space-y-4">
          <InlineAlert variant="warning" live="polite">{policy.warning}</InlineAlert>
          <Checkbox
            label="I understand that I lose my Speaking entitlement and that no replacement session or refund is given"
            checked={forfeitTicked}
            onChange={(event) => setForfeitTicked(event.target.checked)}
          />
          <Input label="Type FORFEIT to confirm" value={forfeitText} onChange={(event) => setForfeitText(event.target.value)} autoComplete="off" />
          {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
          <div className="flex flex-wrap justify-end gap-2">
            <Button variant="ghost" onClick={() => setForfeitOpen(false)} disabled={busy}>Keep my Speaking</Button>
            <Button variant="destructive" onClick={() => void forfeit()} loading={busy} disabled={!forfeitTicked || forfeitText.trim() !== 'FORFEIT' || busy}>
              Give up Speaking
            </Button>
          </div>
        </div>
      </Modal>
    </div>
  );
}
