'use client';

import { useEffect, useState } from 'react';

import { Button, buttonVariants } from '@/components/admin/ui/button';
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from '@/components/admin/ui/alert-dialog';
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/admin/ui/dialog';
import { Input } from '@/components/admin/ui/input';
import { Label } from '@/components/admin/ui/label';
import { InlineAlert } from '@/components/ui/alert';
import {
  activateFreePracticeCampaign,
  createFreePracticeCampaign,
  previewFreePracticeActivation,
  previewFreePracticePolicy,
  updateFreePracticePolicy,
  type FreePracticeActivationPreview,
  type FreePracticeAudienceChoice,
  type FreePracticeCampaignDetail,
  type FreePracticeCampaignSummary,
  type FreePracticeCohort,
  type FreePracticeOverview,
  type FreePracticePeriod,
  type FreePracticePeriodChoice,
  type FreePracticePolicyPreview,
} from '@/lib/api/admin-free-practice';
import {
  AUDIENCE_CHOICES,
  PERIOD_CHOICES,
  audienceLabel,
  cohortLabel,
  errorMessage,
  formatBoth,
  localInputToIso,
  periodChoiceOf,
  periodLabel,
} from './format';

// ── Window length (day / week / month) ────────────────────────────────────────

function PeriodPicker({
  value,
  onChange,
  name,
  disabled,
}: {
  value: FreePracticePeriodChoice;
  onChange: (next: FreePracticePeriodChoice) => void;
  name: string;
  disabled?: boolean;
}) {
  return (
    <fieldset className="space-y-2" disabled={disabled}>
      <legend className="text-sm font-medium text-admin-fg-strong">How often does the allowance refresh?</legend>
      <div className="grid grid-cols-1 gap-2 sm:grid-cols-3">
        {PERIOD_CHOICES.map((choice) => (
          <label
            key={choice.value}
            className={`flex cursor-pointer items-start gap-2 rounded-admin-lg border p-3 text-sm ${
              value === choice.value ? 'border-admin-primary bg-admin-bg-subtle' : 'border-admin-border'
            }`}
          >
            <input type="radio" name={name} className="mt-1" checked={value === choice.value} onChange={() => onChange(choice.value)} />
            <span>
              <span className="block font-medium text-admin-fg-default">{choice.label}</span>
              <span className="block text-xs text-admin-fg-muted">{choice.help}</span>
            </span>
          </label>
        ))}
      </div>
      <p className="text-xs text-admin-fg-muted">
        Rolling, never a calendar reset: each learner&apos;s window starts at their own first use and ends on their own clock.
      </p>
    </fieldset>
  );
}

// ── Generic confirmation ──────────────────────────────────────────────────────

export function ConfirmDialog({
  open,
  title,
  body,
  actionLabel,
  destructive,
  busy,
  onCancel,
  onConfirm,
}: {
  open: boolean;
  title: string;
  body: string;
  actionLabel: string;
  destructive?: boolean;
  busy: boolean;
  onCancel: () => void;
  onConfirm: () => void;
}) {
  return (
    <AlertDialog open={open} onOpenChange={(next) => !next && !busy && onCancel()}>
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>{title}</AlertDialogTitle>
          <AlertDialogDescription>{body}</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel disabled={busy}>Cancel</AlertDialogCancel>
          <AlertDialogAction
            className={buttonVariants({ variant: destructive ? 'destructive' : 'primary' })}
            disabled={busy}
            onClick={(event) => {
              event.preventDefault();
              onConfirm();
            }}
          >
            {actionLabel}
          </AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  );
}

// ── New campaign ──────────────────────────────────────────────────────────────

export function CreateCampaignDialog({
  open,
  overview,
  onClose,
  onCreated,
}: {
  open: boolean;
  overview: FreePracticeOverview;
  onClose: () => void;
  onCreated: (detail: FreePracticeCampaignDetail) => void;
}) {
  const [name, setName] = useState('');
  const [audience, setAudience] = useState<FreePracticeAudienceChoice>('NEW_ONLY');
  const [allowance, setAllowance] = useState(String(overview.defaultAllowance));
  const [period, setPeriod] = useState<FreePracticePeriodChoice>(periodChoiceOf(overview.defaultPeriod));
  const [start, setStart] = useState('');
  const [end, setEnd] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    setName('');
    setAudience('NEW_ONLY');
    setAllowance(String(overview.defaultAllowance));
    setPeriod(periodChoiceOf(overview.defaultPeriod));
    setStart('');
    setEnd('');
    setError(null);
  }, [open, overview.defaultAllowance, overview.defaultPeriod]);

  const submit = async () => {
    setBusy(true);
    setError(null);
    try {
      const detail = await createFreePracticeCampaign({
        name,
        audienceChoice: audience,
        allowance: Number(allowance),
        period,
        scheduledStartAt: localInputToIso(start),
        scheduledEndAt: localInputToIso(end),
      });
      onCreated(detail);
    } catch (err) {
      console.error(err);
      setError(errorMessage(err, 'The campaign could not be created.'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog open={open} onOpenChange={(next) => !next && !busy && onClose()}>
      <DialogContent size="lg">
        <DialogHeader>
          <DialogTitle>New free practice campaign</DialogTitle>
          <DialogDescription>
            It is created as a draft. Nothing is sent to anyone, and no learner is covered until you review and activate it.
          </DialogDescription>
        </DialogHeader>

        <div className="space-y-4">
          {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
          <Input label="Campaign name" value={name} onChange={(event) => setName(event.target.value)} maxLength={120} required />

          <fieldset className="space-y-2">
            <legend className="text-sm font-medium text-admin-fg-strong">Who is it for?</legend>
            {AUDIENCE_CHOICES.map((choice) => (
              <label
                key={choice.value}
                className={`flex cursor-pointer items-start gap-3 rounded-admin-lg border p-3 text-sm ${
                  audience === choice.value ? 'border-admin-primary bg-admin-bg-subtle' : 'border-admin-border'
                }`}
              >
                <input
                  type="radio"
                  name="free-practice-audience"
                  className="mt-1"
                  checked={audience === choice.value}
                  onChange={() => setAudience(choice.value)}
                />
                <span>
                  <span className="block font-medium text-admin-fg-default">{choice.label}</span>
                  <span className="block text-xs text-admin-fg-muted">{choice.help}</span>
                </span>
              </label>
            ))}
            <p className="text-xs text-admin-fg-muted">The audience cannot change after activation.</p>
          </fieldset>

          <PeriodPicker value={period} onChange={setPeriod} name="free-practice-create-period" />

          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
            <Input
              label="Free practice credits per window"
              type="number"
              min={overview.allowanceMin}
              max={overview.allowanceMax}
              value={allowance}
              onChange={(event) => setAllowance(event.target.value)}
              hint={`${overview.allowanceMin} to ${overview.allowanceMax}. Listening ${overview.rateCard.listening}, Reading ${overview.rateCard.reading}, Writing letter ${overview.rateCard.writing}, Speaking card ${overview.rateCard.speakingCard} (two-card exam ${overview.rateCard.speakingExam}).`}
            />
            <Input
              label="Opens at (optional, your local time)"
              type="datetime-local"
              value={start}
              onChange={(event) => setStart(event.target.value)}
              hint="Leave blank to activate by hand. A scheduled start is also the audience cut-off."
            />
            <Input
              label="Ends at (optional, your local time)"
              type="datetime-local"
              value={end}
              onChange={(event) => setEnd(event.target.value)}
              hint="The campaign closes itself at this moment. Attempts already started carry on."
            />
          </div>
        </div>

        <DialogFooter>
          <Button variant="outline" onClick={onClose} disabled={busy}>
            Cancel
          </Button>
          <Button onClick={() => void submit()} loading={busy} disabled={name.trim().length < 3}>
            Create draft
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

// ── Review before activation ──────────────────────────────────────────────────

export function ActivationDialog({
  open,
  campaign,
  onClose,
  onActivated,
}: {
  open: boolean;
  campaign: FreePracticeCampaignSummary;
  onClose: () => void;
  onActivated: (detail: FreePracticeCampaignDetail) => void;
}) {
  const canSchedule = campaign.scheduledStartAt !== null && new Date(campaign.scheduledStartAt).getTime() > Date.now();
  const [startNow, setStartNow] = useState(true);
  const [preview, setPreview] = useState<FreePracticeActivationPreview | null>(null);
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    // A campaign that is already scheduled can only be activated now from here; a draft with a future start defaults to scheduling.
    setStartNow(!canSchedule || campaign.state === 'scheduled');
  }, [open, canSchedule, campaign.state]);

  useEffect(() => {
    if (!open) return;
    let cancelled = false;
    setLoading(true);
    setError(null);
    setPreview(null);
    previewFreePracticeActivation(campaign.id, startNow)
      .then((result) => {
        if (!cancelled) setPreview(result);
      })
      .catch((err) => {
        console.error(err);
        if (!cancelled) setError(errorMessage(err, 'The activation could not be previewed.'));
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [open, campaign.id, startNow]);

  const confirm = async () => {
    if (!preview) return;
    setBusy(true);
    setError(null);
    try {
      onActivated(await activateFreePracticeCampaign(campaign.id, preview.audienceChoice, startNow));
    } catch (err) {
      console.error(err);
      setError(errorMessage(err, 'The campaign could not be activated.'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog open={open} onOpenChange={(next) => !next && !busy && onClose()}>
      <DialogContent size="lg">
        <DialogHeader>
          <DialogTitle>Review before activation</DialogTitle>
          <DialogDescription>
            {campaign.name}. Check who it covers and when, then confirm. No email or notification is sent.
          </DialogDescription>
        </DialogHeader>

        <div className="space-y-4">
          {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

          <fieldset className="flex flex-wrap gap-4 text-sm">
            <legend className="sr-only">When</legend>
            <label className="flex items-center gap-2">
              <input type="radio" name="free-practice-when" checked={startNow} onChange={() => setStartNow(true)} />
              Activate now
            </label>
            <label className={`flex items-center gap-2 ${canSchedule ? '' : 'opacity-50'}`}>
              <input
                type="radio"
                name="free-practice-when"
                checked={!startNow}
                disabled={!canSchedule}
                onChange={() => setStartNow(false)}
              />
              Schedule for {campaign.scheduledStartAt ? formatBoth(campaign.scheduledStartAt) : 'a future start (set one first)'}
            </label>
          </fieldset>

          {loading ? <p className="text-sm text-admin-fg-muted">Preparing the preview...</p> : null}
          {preview ? (
            <div className="space-y-3 rounded-admin-lg border border-admin-border p-4 text-sm">
              <dl className="grid grid-cols-1 gap-x-6 gap-y-2 sm:grid-cols-2">
                <div>
                  <dt className="text-xs text-admin-fg-muted">Audience</dt>
                  <dd className="font-medium text-admin-fg-default">{audienceLabel(preview.audienceChoice)}</dd>
                </div>
                <div>
                  <dt className="text-xs text-admin-fg-muted">Activation time (the audience cut-off)</dt>
                  <dd className="font-medium text-admin-fg-default">{formatBoth(preview.activationTime)}</dd>
                </div>
                <div>
                  <dt className="text-xs text-admin-fg-muted">Existing learner accounts covered</dt>
                  <dd className="font-medium tabular-nums text-admin-fg-default">{preview.existingLearnersCovered}</dd>
                </div>
                <div>
                  <dt className="text-xs text-admin-fg-muted">New sign-ups qualify</dt>
                  <dd className="font-medium text-admin-fg-default">{preview.newSignupsQualify ? 'Yes' : 'No'}</dd>
                </div>
                <div>
                  <dt className="text-xs text-admin-fg-muted">Free practice credits per window</dt>
                  <dd className="font-medium tabular-nums text-admin-fg-default">
                    {preview.allowance} per {periodLabel(preview.period, preview.windowHours)}
                  </dd>
                </div>
                <div>
                  <dt className="text-xs text-admin-fg-muted">Costs (read-only)</dt>
                  <dd className="font-medium text-admin-fg-default">
                    Listening {preview.costs.listening} / Reading {preview.costs.reading} / Writing {preview.costs.writing} / Speaking{' '}
                    {preview.costs.speakingCard}
                  </dd>
                </div>
              </dl>
              <p className="text-admin-fg-muted">{preview.audienceExplanation}</p>
              <p className="font-medium text-admin-fg-default">{preview.immediateEffect}</p>
              <ul className="list-disc space-y-1 ps-5 text-xs text-admin-fg-muted">
                {preview.notes.map((note) => (
                  <li key={note}>{note}</li>
                ))}
              </ul>
              {preview.conflict ? <InlineAlert variant="warning">{preview.conflict}</InlineAlert> : null}
            </div>
          ) : null}
        </div>

        <DialogFooter>
          <Button variant="outline" onClick={onClose} disabled={busy}>
            Cancel
          </Button>
          <Button onClick={() => void confirm()} loading={busy} disabled={!preview || !preview.canActivate}>
            {startNow ? 'Activate now' : 'Schedule'}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

// ── Allowance / window edit ───────────────────────────────────────────────────

/** What the policy dialog starts from: the cohort's own newest policy, or (for a cohort with none yet) the default it falls back to. */
export interface PolicyDialogBase {
  allowance: number;
  period: FreePracticePeriod;
  windowHours: number;
  /** False for a cohort that has no policy of its own: saving creates one. */
  hasOwnPolicy: boolean;
}

export function PolicyDialog({
  open,
  campaign,
  overview,
  cohort,
  base,
  onClose,
  onSaved,
}: {
  open: boolean;
  campaign: FreePracticeCampaignSummary;
  overview: FreePracticeOverview;
  cohort: FreePracticeCohort;
  base: PolicyDialogBase;
  onClose: () => void;
  onSaved: (detail: FreePracticeCampaignDetail) => void;
}) {
  const [allowance, setAllowance] = useState(String(base.allowance));
  const [period, setPeriod] = useState<FreePracticePeriodChoice>(periodChoiceOf(base.period, base.windowHours));
  const [reason, setReason] = useState('');
  const [preview, setPreview] = useState<FreePracticePolicyPreview | null>(null);
  const [previewedFor, setPreviewedFor] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    setAllowance(String(base.allowance));
    setPeriod(periodChoiceOf(base.period, base.windowHours));
    setReason('');
    setPreview(null);
    setPreviewedFor(null);
    setError(null);
  }, [open, cohort, base.allowance, base.period, base.windowHours]);

  const key = `${cohort}|${allowance}|${period}`;
  const nowLabel = `${base.allowance} per ${periodLabel(base.period, base.windowHours)}`;
  const isDefault = cohort === 'BOTH';

  const runPreview = async () => {
    setLoading(true);
    setError(null);
    try {
      setPreview(await previewFreePracticePolicy(campaign.id, Number(allowance), period, cohort));
      setPreviewedFor(key);
    } catch (err) {
      console.error(err);
      setPreview(null);
      setPreviewedFor(null);
      setError(errorMessage(err, 'The change could not be previewed.'));
    } finally {
      setLoading(false);
    }
  };

  const save = async () => {
    setBusy(true);
    setError(null);
    try {
      onSaved(await updateFreePracticePolicy(campaign.id, Number(allowance), period, cohort, reason.trim() || null));
    } catch (err) {
      console.error(err);
      setError(errorMessage(err, 'The policy could not be saved.'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog open={open} onOpenChange={(next) => !next && !busy && onClose()}>
      <DialogContent size="lg">
        <DialogHeader>
          <DialogTitle>
            {isDefault ? 'Edit the default allowance' : `${base.hasOwnPolicy ? 'Edit' : 'Set'} the allowance for ${cohortLabel(cohort).toLowerCase()}`}
          </DialogTitle>
          <DialogDescription>
            {isDefault
              ? 'The allowance every learner without a cohort policy of their own gets. '
              : `Only ${cohortLabel(cohort).toLowerCase()} use this allowance; everyone else keeps theirs. `}
            Saved as a new, immutable policy version. It applies to NEW windows only: no window already open is re-priced or revoked, and
            the campaign is never switched off.
          </DialogDescription>
        </DialogHeader>

        <div className="space-y-4">
          {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
          {!isDefault && !base.hasOwnPolicy ? (
            <InlineAlert variant="info">
              {cohortLabel(cohort)} currently use the campaign default ({nowLabel}). Saving creates their own allowance beside it.
            </InlineAlert>
          ) : null}

          <PeriodPicker value={period} onChange={setPeriod} name="free-practice-policy-period" />

          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
            <Input
              label="Free practice credits per window"
              type="number"
              min={overview.allowanceMin}
              max={overview.allowanceMax}
              value={allowance}
              onChange={(event) => setAllowance(event.target.value)}
              hint={`Now ${nowLabel}. Valid ${overview.allowanceMin} to ${overview.allowanceMax}.`}
            />
            <div className="flex flex-col gap-1.5">
              <Label htmlFor="free-practice-policy-reason">Reason (kept in the audit trail)</Label>
              <Input id="free-practice-policy-reason" value={reason} onChange={(event) => setReason(event.target.value)} maxLength={400} />
            </div>
          </div>

          <div className="flex flex-wrap items-center gap-3">
            <Button variant="outline" onClick={() => void runPreview()} loading={loading}>
              Preview the effect
            </Button>
            <span className="text-xs text-admin-fg-muted">
              Costs are read-only: Listening {overview.rateCard.listening}, Reading {overview.rateCard.reading}, Writing letter{' '}
              {overview.rateCard.writing}, Speaking card {overview.rateCard.speakingCard}.
            </span>
          </div>

          {preview ? (
            <div className="space-y-2 rounded-admin-lg border border-admin-border p-4 text-sm">
              <p className="font-medium text-admin-fg-default">
                {cohortLabel(preview.cohort)}: version {preview.currentVersion}: {preview.currentAllowance} per{' '}
                {periodLabel(preview.currentPeriod, preview.currentWindowHours)} {'->'} new version: {preview.newAllowance} per{' '}
                {periodLabel(preview.newPeriod, preview.newWindowHours)}
              </p>
              <p className="text-admin-fg-muted">Effective {formatBoth(preview.effectiveFrom)}.</p>
              <p className="text-admin-fg-muted">{preview.treatment}</p>
              {!preview.changed ? <InlineAlert variant="warning">These values are already the current policy.</InlineAlert> : null}
              {preview.warnings.map((warning) => (
                <InlineAlert key={warning} variant="warning">
                  {warning}
                </InlineAlert>
              ))}
            </div>
          ) : null}
        </div>

        <DialogFooter>
          <Button variant="outline" onClick={onClose} disabled={busy}>
            Cancel
          </Button>
          <Button onClick={() => void save()} loading={busy} disabled={!preview || !preview.changed || previewedFor !== key}>
            Save new version
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
