'use client';

import { useEffect, useMemo, useState, type ReactNode } from 'react';
import { Send } from 'lucide-react';

import { Button } from '@/components/admin/ui/button';
import { Input } from '@/components/admin/ui/input';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { InlineAlert } from '@/components/ui/alert';
import { Modal } from '@/components/ui/modal';
import { toast } from '@/components/ui/toaster';
import {
  createEmailCampaignRound,
  planEmailCampaignRound,
  type EmailCampaignPlan,
  type EmailCampaignPlanRequest,
  type EmailCampaignResendScope,
  type EmailCampaignRoundMode,
  type EmailCampaignRoundView,
} from '@/lib/api/admin-email-campaigns';
import { LONDON_TIME_ZONE, londonLocalToUtc, zoneAbbreviation } from '@/lib/domain/local-time';
import { cn } from '@/lib/utils';
import { IssueList } from './preview-pane';
import { RadioCard } from './radio-card';
import { describeRound, errorCode, errorMessage, formatLondon, formatNumber, newRequestKey, roundStateLabel } from './shared';

type NextPick = 'next100' | 'next200' | 'next300' | 'custom' | 'all';

const NEXT_OPTIONS: ReadonlyArray<{ value: NextPick; title: string; help: string }> = [
  { value: 'next100', title: 'Next 100', help: 'The next 100 people not yet reached.' },
  { value: 'next200', title: 'Next 200', help: 'The next 200 people not yet reached.' },
  { value: 'next300', title: 'Next 300', help: 'The next 300 people not yet reached.' },
  { value: 'custom', title: 'Custom number', help: 'Type exactly how many.' },
  { value: 'all', title: 'All remaining', help: 'Everyone not yet reached, up to the safety ceiling.' },
];

const RESEND_OPTIONS: ReadonlyArray<{ value: EmailCampaignResendScope; title: string; help: string }> = [
  { value: 'round', title: 'One earlier round', help: 'Everyone in the round you choose.' },
  { value: 'all', title: 'Everyone previously sent', help: 'Every person this campaign has already reached.' },
  { value: 'failed', title: 'The failed ones only', help: 'People whose send failed and who never received it.' },
];

function peopleLabel(count: number): string {
  return `${formatNumber(count)} ${count === 1 ? 'person' : 'people'}`;
}

function parseWhole(text: string): number | null {
  const trimmed = text.trim();
  if (!/^\d+$/.test(trimmed)) return null;
  const value = Number(trimmed);
  return Number.isSafeInteger(value) && value > 0 ? value : null;
}

function Fact({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className="min-w-0">
      <dt className="text-xs text-admin-fg-muted">{label}</dt>
      <dd className="text-sm font-medium text-admin-fg-strong">{children}</dd>
    </div>
  );
}

function Confirmation({
  checked,
  onChange,
  disabled,
  children,
}: {
  checked: boolean;
  onChange: (value: boolean) => void;
  disabled: boolean;
  children: ReactNode;
}) {
  return (
    <label className={cn('flex items-start gap-2.5 text-sm', disabled ? 'cursor-not-allowed opacity-60' : 'cursor-pointer')}>
      <input
        type="checkbox"
        className="mt-0.5 h-4 w-4 shrink-0 accent-[var(--admin-primary)]"
        checked={checked}
        disabled={disabled}
        onChange={(event) => onChange(event.target.checked)}
      />
      <span>{children}</span>
    </label>
  );
}

/**
 * The inside of the review: choose who, see the server's exact answer, confirm, send. It is mounted fresh every time the dialog
 * opens, so the idempotency key is one per opening and a stale choice never survives a close.
 */
function ReviewBody({
  campaignId,
  rounds,
  canSend,
  onClose,
  onSent,
}: {
  campaignId: string;
  rounds: EmailCampaignRoundView[];
  canSend: boolean;
  onClose: () => void;
  onSent: (round: EmailCampaignRoundView) => void;
}) {
  const [mode, setMode] = useState<EmailCampaignRoundMode>('next');
  const [pick, setPick] = useState<NextPick>('next100');
  const [customSize, setCustomSize] = useState('');
  const [resendScope, setResendScope] = useState<EmailCampaignResendScope>('round');
  const [resendRoundId, setResendRoundId] = useState('');
  const [scheduleOn, setScheduleOn] = useState(false);
  const [scheduleAt, setScheduleAt] = useState('');

  const [planState, setPlanState] = useState<{ signature: string; plan: EmailCampaignPlan } | null>(null);
  const [planError, setPlanError] = useState<{ signature: string; message: string } | null>(null);
  const [refreshTick, setRefreshTick] = useState(0);

  const [confirmTestSeen, setConfirmTestSeen] = useState(false);
  const [confirmNoExtraCost, setConfirmNoExtraCost] = useState(false);
  const [confirmRepeat, setConfirmRepeat] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);

  // One key for this opening of the dialog. A double click, a lost response or a retry of the same confirmation sends the same key,
  // so the server can only ever create one round for it (it returns that round instead). Reopening the dialog makes a new key.
  const [requestKey] = useState(() => newRequestKey());

  const schedule = useMemo(() => {
    if (!scheduleOn) return { iso: null as string | null, error: null as string | null };
    if (!scheduleAt) return { iso: null, error: 'Pick the date and time to send.' };
    const [date, time] = scheduleAt.split('T');
    const utc = date && time ? londonLocalToUtc(date, time.slice(0, 5)) : null;
    if (!utc) return { iso: null, error: 'That date and time does not exist in the UK (the clocks go forward that hour). Pick a different time.' };
    return { iso: utc.toISOString(), error: null };
  }, [scheduleOn, scheduleAt]);

  const requestedSize = pick === 'next100' ? 100 : pick === 'next200' ? 200 : pick === 'next300' ? 300 : pick === 'custom' ? parseWhole(customSize) : null;

  const planRequest = useMemo<EmailCampaignPlanRequest | null>(() => {
    if (scheduleOn && !schedule.iso) return null;
    const scheduledAt = scheduleOn ? schedule.iso : null;
    if (mode === 'resend') {
      if (resendScope === 'round' && !resendRoundId) return null;
      return { mode: 'resend', resendScope, resendOfRoundId: resendScope === 'round' ? resendRoundId : null, scheduledAt };
    }
    if (pick === 'all') return { mode: 'next', all: true, scheduledAt };
    if (!requestedSize) return null;
    return { mode: 'next', size: requestedSize, scheduledAt };
  }, [mode, pick, requestedSize, resendScope, resendRoundId, scheduleOn, schedule.iso]);

  const signature = planRequest ? JSON.stringify(planRequest) : '';

  // Ask the server for the exact answer whenever the choice changes (debounced, so typing a number never spams it).
  useEffect(() => {
    if (!signature) return;
    const request = JSON.parse(signature) as EmailCampaignPlanRequest;
    let cancelled = false;
    const timer = setTimeout(async () => {
      try {
        const result = await planEmailCampaignRound(campaignId, request);
        if (!cancelled) setPlanState({ signature, plan: result });
      } catch (err) {
        if (!cancelled) setPlanError({ signature, message: errorMessage(err, 'The send could not be worked out.') });
      }
    }, 350);
    return () => {
      cancelled = true;
      clearTimeout(timer);
      // Whatever was shown belonged to the old choice (or the old moment): never leave it on screen as if it were current.
      setPlanState(null);
      setPlanError(null);
    };
  }, [campaignId, signature, refreshTick]);

  const plan = planState && planState.signature === signature ? planState.plan : null;
  const planFailure = planError && planError.signature === signature ? planError.message : null;
  const planLoading = signature !== '' && !plan && !planFailure;

  const blocking = plan ? plan.issues.filter((issue) => issue.blocking) : [];
  const firstBlocking = blocking[0];
  const isResend = mode === 'resend';
  const confirmed = confirmTestSeen && confirmNoExtraCost && (!isResend || confirmRepeat);
  const scheduled = scheduleOn && Boolean(schedule.iso);
  const canSubmit = canSend && plan !== null && plan.canSend && blocking.length === 0 && plan.cohort > 0 && plan.capacityOk && confirmed && !submitting;

  const submit = async () => {
    if (!plan || !planRequest || !canSubmit) return;
    setSubmitting(true);
    setSubmitError(null);
    try {
      const round = await createEmailCampaignRound(campaignId, {
        requestKey,
        mode: planRequest.mode,
        size: planRequest.size ?? null,
        all: planRequest.all ?? null,
        resendScope: planRequest.resendScope ?? null,
        resendOfRoundId: planRequest.resendOfRoundId ?? null,
        scheduledAt: planRequest.scheduledAt ?? null,
        expectedCount: plan.cohort,
        contentVersion: plan.contentVersion,
        confirmTestSeen,
        confirmNoExtraCost,
        confirmRepeat: isResend ? confirmRepeat : false,
      });
      toast.success(
        round.state === 'scheduled'
          ? `Round ${round.number} scheduled for ${peopleLabel(round.intendedCount)}.`
          : `Round ${round.number} approved for ${peopleLabel(round.intendedCount)}. Sending has started.`,
        { id: `email-round-created-${round.id}` },
      );
      onSent(round);
    } catch (err) {
      setSubmitError(errorMessage(err, 'The send could not be started.'));
      const code = errorCode(err);
      if (code === 'audience_changed' || code === 'content_changed' || code === 'send_blocked') {
        // What was reviewed is no longer true: show the new numbers and ask for the confirmations again.
        setConfirmTestSeen(false);
        setConfirmNoExtraCost(false);
        setConfirmRepeat(false);
        setRefreshTick((tick) => tick + 1);
      }
    } finally {
      setSubmitting(false);
    }
  };

  const scheduleHint = schedule.iso
    ? `Europe/London (${zoneAbbreviation(schedule.iso, LONDON_TIME_ZONE)}) = ${schedule.iso} UTC`
    : 'UK time. Leave this off to start sending right away.';

  const roundChoices = rounds.filter((round) => round.intendedCount > 0);

  return (
    <div className="space-y-5" data-testid="email-campaign-review">
      <section className="space-y-3" aria-labelledby="ecr-who">
        <h3 id="ecr-who" className="text-sm font-semibold text-admin-fg-strong">
          1. Who gets this round
        </h3>
        <div className="grid gap-2 sm:grid-cols-2">
          <RadioCard
            name="ecr-mode"
            value="next"
            checked={mode === 'next'}
            onSelect={() => setMode('next')}
            title="New people"
            help="People this campaign has not reached yet. Nobody is emailed twice."
            disabled={submitting}
          />
          <RadioCard
            name="ecr-mode"
            value="resend"
            checked={mode === 'resend'}
            onSelect={() => setMode('resend')}
            title="Send again (repeat)"
            help="Deliberately repeat the campaign to people who already received it."
            disabled={submitting}
          />
        </div>

        {mode === 'next' ? (
          <fieldset className="space-y-2" disabled={submitting}>
            <legend className="sr-only">How many new people</legend>
            <div className="grid gap-2 sm:grid-cols-3">
              {NEXT_OPTIONS.map((option) => (
                <RadioCard
                  key={option.value}
                  name="ecr-next"
                  value={option.value}
                  checked={pick === option.value}
                  onSelect={(value) => setPick(value as NextPick)}
                  title={option.title}
                  help={option.help}
                  disabled={submitting}
                />
              ))}
            </div>
            {pick === 'custom' ? (
              <Input
                label="How many people"
                type="number"
                inputMode="numeric"
                min={1}
                step={1}
                value={customSize}
                placeholder="For example 150"
                error={customSize.trim() !== '' && requestedSize === null ? 'Enter a whole number of 1 or more.' : undefined}
                onChange={(event) => setCustomSize(event.target.value)}
              />
            ) : null}
          </fieldset>
        ) : (
          <fieldset className="space-y-2" disabled={submitting}>
            <legend className="sr-only">Who to send again to</legend>
            <div className="grid gap-2 sm:grid-cols-3">
              {RESEND_OPTIONS.map((option) => (
                <RadioCard
                  key={option.value}
                  name="ecr-resend"
                  value={option.value}
                  checked={resendScope === option.value}
                  onSelect={(value) => setResendScope(value as EmailCampaignResendScope)}
                  title={option.title}
                  help={option.help}
                  disabled={submitting}
                />
              ))}
            </div>
            {resendScope === 'round' ? (
              <NativeSelect
                label="Which earlier round"
                placeholder={roundChoices.length === 0 ? 'No earlier round yet' : 'Choose a round'}
                value={resendRoundId}
                options={roundChoices.map((round) => ({
                  value: round.id,
                  label: `Round ${round.number}: ${describeRound(round)}, ${peopleLabel(round.intendedCount)} (${roundStateLabel(round.state)})`,
                }))}
                onChange={(event) => setResendRoundId(event.target.value)}
              />
            ) : null}
          </fieldset>
        )}
      </section>

      <section className="space-y-2" aria-labelledby="ecr-when">
        <h3 id="ecr-when" className="text-sm font-semibold text-admin-fg-strong">
          2. When
        </h3>
        <Confirmation checked={scheduleOn} onChange={setScheduleOn} disabled={submitting}>
          Schedule for a later time instead of sending now
        </Confirmation>
        {scheduleOn ? (
          <Input
            label="Schedule for (UK time)"
            type="datetime-local"
            value={scheduleAt}
            hint={scheduleHint}
            error={schedule.error ?? undefined}
            disabled={submitting}
            onChange={(event) => setScheduleAt(event.target.value)}
          />
        ) : null}
      </section>

      <section className="space-y-3" aria-labelledby="ecr-review">
        <h3 id="ecr-review" className="text-sm font-semibold text-admin-fg-strong">
          3. What the server worked out
        </h3>

        {!planRequest ? (
          <p className="text-sm text-admin-fg-muted">
            {schedule.error ??
              (isResend && resendScope === 'round'
                ? 'Choose which earlier round to send again.'
                : pick === 'custom'
                  ? 'Enter how many people to send to.'
                  : 'Choose who to send to.')}
          </p>
        ) : null}

        {planLoading ? (
          <p role="status" className="text-sm text-admin-fg-muted">
            Working out exactly who this reaches...
          </p>
        ) : null}

        {planFailure ? (
          <InlineAlert
            variant="error"
            title="This send could not be worked out"
            action={
              <Button type="button" size="sm" variant="secondary" onClick={() => setRefreshTick((tick) => tick + 1)}>
                Try again
              </Button>
            }
          >
            {planFailure}
          </InlineAlert>
        ) : null}

        {plan ? (
          <div className="space-y-3">
            <p className="text-lg font-bold text-admin-fg-strong" data-testid="email-campaign-cohort">
              This round reaches exactly {peopleLabel(plan.cohort)}
              {scheduled && plan.scheduledAt ? <span className="block text-sm font-medium text-admin-fg-muted">Scheduled for {formatLondon(plan.scheduledAt)}</span> : null}
            </p>

            {isResend && plan.cohort > 0 ? (
              <InlineAlert variant="warning" title="Repeat send">
                These people already received this campaign. They will get it again.
              </InlineAlert>
            ) : null}

            {!isResend && requestedSize !== null && pick !== 'all' && plan.cohort < requestedSize ? (
              <p className="text-sm text-[var(--admin-warning)]">
                You asked for {formatNumber(requestedSize)} but only {formatNumber(plan.cohort)} can be reached.
              </p>
            ) : null}

            {firstBlocking ? (
              <InlineAlert variant="error" title="This send is blocked">
                {firstBlocking.message}
              </InlineAlert>
            ) : null}

            {!plan.capacityOk ? (
              <InlineAlert variant="error" title="Provider allowance">
                {plan.costStatement}
              </InlineAlert>
            ) : null}

            <dl className="grid grid-cols-2 gap-3 rounded-admin border border-admin-border p-3 sm:grid-cols-3">
              <Fact label="Can be emailed now">{formatNumber(plan.counts.eligible)}</Fact>
              <Fact label="Of those, ticked the marketing box">{formatNumber(plan.counts.optedInEligible)}</Fact>
              <Fact label="Still to reach (never targeted)">{formatNumber(plan.counts.remaining)}</Fact>
              <Fact label="Already targeted by this campaign">{formatNumber(plan.counts.previouslyTargeted)}</Fact>
              <Fact label="Previously sent (ledger)">{formatNumber(plan.previouslySent)}</Fact>
              <Fact label="Content version">{plan.contentVersion}</Fact>
              <Fact label="People in this round">{formatNumber(plan.cohort)}</Fact>
              <Fact label="From">
                {plan.senderName ? `${plan.senderName} ` : ''}&lt;{plan.senderAddress || 'not set'}&gt;
              </Fact>
              <Fact label="Replies go to">{plan.replyTo || 'not set'}</Fact>
            </dl>

            <div className="space-y-1">
              <p className="text-xs text-admin-fg-muted">Sample of who is in this round (masked)</p>
              {plan.sample.length === 0 ? (
                <p className="text-sm text-admin-fg-muted">Nobody.</p>
              ) : (
                <ul className="flex flex-wrap gap-1.5">
                  {plan.sample.map((address) => (
                    <li key={address} className="rounded-admin border border-admin-border bg-admin-bg-subtle px-2 py-0.5 font-mono text-xs">
                      {address}
                    </li>
                  ))}
                </ul>
              )}
            </div>

            <div className="space-y-1 rounded-admin border border-admin-border p-3">
              <p className="text-xs text-admin-fg-muted">Provider allowance and cost</p>
              <p className={cn('text-sm', plan.capacityOk ? 'text-admin-fg-default' : 'font-medium text-[var(--admin-danger)]')}>{plan.costStatement}</p>
              <p className="text-xs text-admin-fg-muted">
                {plan.capacity.provider}: {formatNumber(plan.capacity.available)} usable now ({formatNumber(plan.capacity.entered)} entered
                {plan.capacity.asOf ? ` as of ${plan.capacity.asOf}` : ''}, {formatNumber(plan.capacity.sentSince)} sent since, {formatNumber(plan.capacity.queued)}{' '}
                queued, {formatNumber(plan.capacity.reserve)} kept back for sign-in codes).
              </p>
            </div>

            <div className="space-y-1.5">
              <p className="text-xs font-semibold text-admin-fg-muted">All checks</p>
              <IssueList issues={plan.issues} />
            </div>
          </div>
        ) : null}
      </section>

      <section className="space-y-2.5 border-t border-admin-border pt-4" aria-labelledby="ecr-confirm">
        <h3 id="ecr-confirm" className="text-sm font-semibold text-admin-fg-strong">
          4. Confirm
        </h3>
        <Confirmation checked={confirmTestSeen} onChange={setConfirmTestSeen} disabled={submitting || !canSend}>
          I opened the received test email and it looks right (no unexpected provider branding).
        </Confirmation>
        <Confirmation checked={confirmNoExtraCost} onChange={setConfirmNoExtraCost} disabled={submitting || !canSend}>
          I confirm this send needs no paid add-on or upgrade.
        </Confirmation>
        {isResend ? (
          <Confirmation checked={confirmRepeat} onChange={setConfirmRepeat} disabled={submitting || !canSend}>
            These people already received this campaign. I want to repeat it.
          </Confirmation>
        ) : null}
        {!canSend ? <p className="text-xs text-[var(--admin-warning)]">Approving a send needs the system administrator permission.</p> : null}
      </section>

      {submitError ? (
        <InlineAlert variant="error" title="The send did not start">
          {submitError}
        </InlineAlert>
      ) : null}

      <div className="flex flex-wrap items-center justify-end gap-2 border-t border-admin-border pt-4">
        <Button type="button" variant="outline" onClick={onClose} disabled={submitting}>
          Cancel
        </Button>
        <Button
          type="button"
          variant="primary"
          startIcon={<Send className="h-4 w-4" />}
          loading={submitting}
          loadingText="Approving..."
          disabled={!canSubmit}
          onClick={() => void submit()}
        >
          {plan ? `${scheduled ? 'Schedule for' : 'Send to'} ${peopleLabel(plan.cohort)}` : 'Send'}
        </Button>
      </div>
    </div>
  );
}

/**
 * Review &amp; send: the one place a real send is approved. The server works out the exact people, the allowance and the cost; the
 * owner confirms them; the button names the exact count. Nothing here decides who is eligible.
 */
export function ReviewSendDialog({
  open,
  campaignId,
  rounds,
  canSend,
  onClose,
  onSent,
}: {
  open: boolean;
  campaignId: string;
  rounds: EmailCampaignRoundView[];
  canSend: boolean;
  onClose: () => void;
  onSent: (round: EmailCampaignRoundView) => void;
}) {
  return (
    <Modal open={open} onClose={onClose} title="Review and send" size="lg">
      <ReviewBody campaignId={campaignId} rounds={rounds} canSend={canSend} onClose={onClose} onSent={onSent} />
    </Modal>
  );
}
