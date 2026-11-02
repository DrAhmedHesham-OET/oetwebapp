'use client';

import { useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, Clock, Globe, MoonStar } from 'lucide-react';
import { LearnerPageHero, LearnerSurfaceSectionHeader } from '@/components/domain';
import { SaveStatus, type SettingsSaveState } from '@/components/settings/save-status';
import { TimeZonePicker } from '@/components/settings/time-zone-picker';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { Skeleton } from '@/components/ui/skeleton';
import { Switch } from '@/components/ui/switch';
import { useAuth } from '@/contexts/auth-context';
import { useNotificationCenter } from '@/contexts/notification-center-context';
import { learnerTimeZoneQueryKey, useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import { updateLearnerTimeZone, type LearnerTimeZoneUpdate } from '@/lib/api/time-zone';
import {
  LONDON_TIME_ZONE,
  describeTimeZone,
  formatInTimeZone,
  londonLocalToUtc,
  utcToZonedParts,
} from '@/lib/domain/local-time';
import { queryKeys } from '@/lib/query/hooks';
import { cn } from '@/lib/utils';

const DEFAULT_QUIET_START = '22:00';
const DEFAULT_QUIET_END = '08:00';

interface QuietDraft {
  enabled: boolean;
  start: string;
  end: string;
}

function useNow(intervalMs: number): Date {
  const [now, setNow] = useState(() => new Date());
  useEffect(() => {
    const timer = setInterval(() => setNow(new Date()), intervalMs);
    return () => clearInterval(timer);
  }, [intervalMs]);
  return now;
}

const TIME_INPUT_CLASS =
  'min-h-11 w-full rounded-xl border border-border bg-surface px-3 text-sm font-medium tabular-nums text-navy shadow-sm focus:border-primary focus:outline-none focus:ring-2 focus:ring-primary/20 disabled:cursor-not-allowed disabled:opacity-60';

/** Settings > Time Zone & Quiet Hours (owner handover 2 Nov 2026, section 04). */
export function TimeZoneSettingsView() {
  const { user } = useAuth();
  const userId = user?.userId ?? '';
  const queryClient = useQueryClient();
  const { timeZone, mode, storedTimeZone, deviceTimeZone, ready } = useLearnerTimeZone();
  const { preferences, isPreferencesLoading, preferencesError, updatePreferences, ensureSettingsLoaded } = useNotificationCenter();
  const now = useNow(30_000);

  useEffect(() => {
    ensureSettingsLoaded();
  }, [ensureSettingsLoaded]);

  // ── Time zone ────────────────────────────────────────────────────────────────
  const [zoneDraft, setZoneDraft] = useState<string | null>(null);
  const [zoneState, setZoneState] = useState<SettingsSaveState>('idle');
  const [zoneError, setZoneError] = useState<string | null>(null);
  const zoneMutation = useMutation({ mutationFn: (update: LearnerTimeZoneUpdate) => updateLearnerTimeZone(update) });

  const saveZone = async (update: LearnerTimeZoneUpdate) => {
    setZoneState('saving');
    setZoneError(null);
    try {
      const state = await zoneMutation.mutateAsync(update);
      queryClient.setQueryData(learnerTimeZoneQueryKey(userId), state);
      // Study days, streaks and reminders are cut in this zone, so what depends on it is refreshed.
      void queryClient.invalidateQueries({ queryKey: queryKeys.dashboard._def });
      setZoneDraft(null);
      setZoneState('saved');
    } catch (error) {
      setZoneError(error instanceof Error ? error.message : 'Could not save your time zone.');
      setZoneState('error');
    }
  };

  const isAuto = mode === 'auto';
  const manualZone = zoneDraft ?? storedTimeZone ?? deviceTimeZone;
  const manualDirty = mode === 'manual' && zoneDraft !== null && zoneDraft !== storedTimeZone;

  const example = useMemo(() => {
    const london = utcToZonedParts(new Date(), LONDON_TIME_ZONE);
    if (!london || timeZone === LONDON_TIME_ZONE) return null;
    const at = londonLocalToUtc(london.date, '19:00');
    if (!at) return null;
    return {
      london: formatInTimeZone(at, LONDON_TIME_ZONE, 'time'),
      local: formatInTimeZone(at, timeZone, 'time'),
    };
  }, [timeZone]);

  // ── Quiet hours ──────────────────────────────────────────────────────────────
  const [quietEdit, setQuietEdit] = useState<QuietDraft | null>(null);
  const [quietState, setQuietState] = useState<SettingsSaveState>('idle');
  const [quietError, setQuietError] = useState<string | null>(null);
  const quiet: QuietDraft | null = quietEdit ?? (preferences
    ? {
        enabled: preferences.quietHoursEnabled,
        start: preferences.quietHoursStartLocalTime ?? DEFAULT_QUIET_START,
        end: preferences.quietHoursEndLocalTime ?? DEFAULT_QUIET_END,
      }
    : null);

  const changeQuiet = (patch: Partial<QuietDraft>) => {
    if (!quiet) return;
    setQuietEdit({ ...quiet, ...patch });
    setQuietState('idle');
    setQuietError(null);
  };

  const saveQuiet = async () => {
    if (!quiet) return;
    if (quiet.enabled && (!quiet.start || !quiet.end || quiet.start === quiet.end)) {
      setQuietError('Choose a start and an end time that are different.');
      setQuietState('error');
      return;
    }
    setQuietState('saving');
    setQuietError(null);
    try {
      await updatePreferences({
        quietHoursEnabled: quiet.enabled,
        quietHoursStartLocalTime: quiet.start || null,
        quietHoursEndLocalTime: quiet.end || null,
      });
      setQuietEdit(null);
      setQuietState('saved');
    } catch (error) {
      setQuietError(error instanceof Error ? error.message : 'Could not save your quiet hours.');
      setQuietState('error');
    }
  };

  const overnight = quiet ? quiet.enabled && quiet.end < quiet.start : false;

  return (
    <>
      <LearnerPageHero
        eyebrow="Preferences"
        icon={Clock}
        title="Time zone & quiet hours"
        description="See every class, reminder, booking and exam date in your own time, and choose when optional alerts stay quiet."
        aside={(
          <Button asChild variant="outline" size="sm">
            <Link href="/settings">
              <ArrowLeft className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
              Back to Settings
            </Link>
          </Button>
        )}
      />

      {/* ── Time zone ─────────────────────────────────────────────────────────── */}
      <section className="space-y-3">
        <LearnerSurfaceSectionHeader icon={Globe} title="Your time zone" description="Times are saved once and shown in the zone you choose here." />
        <Card className="space-y-5">
          {!ready ? (
            <div className="space-y-3">
              <Skeleton className="h-12 rounded-xl" />
              <Skeleton className="h-20 rounded-xl" />
            </div>
          ) : (
            <>
              <div className="flex items-start justify-between gap-4">
                <div className="min-w-0">
                  <p className="text-base font-semibold text-navy">Use my device time zone (automatic)</p>
                  <p className="mt-0.5 text-sm text-muted">
                    Follows your phone, tablet or computer, including when you travel. Your device says: {describeTimeZone(deviceTimeZone, now)}.
                  </p>
                </div>
                <Switch
                  checked={isAuto}
                  disabled={zoneState === 'saving'}
                  label="Use my device time zone (automatic)"
                  onChange={() => {
                    void saveZone(isAuto
                      ? { mode: 'manual', timeZone }
                      : { mode: 'auto', deviceTimeZone });
                  }}
                />
              </div>

              <div className="rounded-xl bg-background-light px-4 py-3">
                <p className="tile-label text-muted">Showing times in</p>
                <p className="mt-0.5 text-base font-semibold text-navy">{describeTimeZone(timeZone, now)}</p>
                <p className="mt-0.5 text-sm text-muted">Local time now: {formatInTimeZone(now, timeZone, 'dateTimeZone')}</p>
              </div>

              {!isAuto ? (
                <div className="space-y-3">
                  <TimeZonePicker
                    value={manualZone}
                    onChange={(zone) => {
                      setZoneDraft(zone);
                      setZoneState('idle');
                    }}
                    disabled={zoneState === 'saving'}
                    label="Choose your time zone"
                  />
                  <p className="text-xs text-muted">Your choice is kept permanently and is never changed by the device you use.</p>
                  <Button
                    type="button"
                    loading={zoneState === 'saving'}
                    disabled={!manualDirty}
                    onClick={() => { void saveZone({ mode: 'manual', timeZone: manualZone }); }}
                  >
                    Save time zone
                  </Button>
                </div>
              ) : null}

              {example ? (
                <p className="text-sm text-muted">
                  For example, a class scheduled for {example.london} UK time shows as {example.local} for you.
                  Instructor-created sessions keep their UK start time in the details.
                </p>
              ) : null}

              <SaveStatus state={zoneState} error={zoneError} savedLabel="Time zone saved" />
            </>
          )}
        </Card>
      </section>

      {/* ── Quiet hours ───────────────────────────────────────────────────────── */}
      <section className="space-y-3">
        <LearnerSurfaceSectionHeader icon={MoonStar} title="Quiet hours" description="Pause optional push alerts while you rest." />
        {preferencesError ? <InlineAlert variant="error">{preferencesError}</InlineAlert> : null}
        <Card className="space-y-5">
          {isPreferencesLoading && !quiet ? (
            <Skeleton className="h-32 rounded-xl" />
          ) : !quiet ? (
            <p className="text-sm text-muted">Quiet hours are not available for this account yet.</p>
          ) : (
            <>
              <div className="flex items-start justify-between gap-4">
                <div className="min-w-0">
                  <p className="text-base font-semibold text-navy">Turn on quiet hours</p>
                  <p className="mt-0.5 text-sm text-muted">Optional push alerts wait until the quiet window ends.</p>
                </div>
                <Switch
                  checked={quiet.enabled}
                  disabled={quietState === 'saving'}
                  label="Turn on quiet hours"
                  onChange={() => changeQuiet({ enabled: !quiet.enabled })}
                />
              </div>

              <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                <div>
                  <label htmlFor="quiet-start" className="mb-1.5 block text-sm font-semibold text-navy">Quiet from</label>
                  <input
                    id="quiet-start"
                    type="time"
                    value={quiet.start}
                    disabled={!quiet.enabled || quietState === 'saving'}
                    onChange={(event) => changeQuiet({ start: event.target.value })}
                    className={cn(TIME_INPUT_CLASS)}
                  />
                </div>
                <div>
                  <label htmlFor="quiet-end" className="mb-1.5 block text-sm font-semibold text-navy">Quiet until</label>
                  <input
                    id="quiet-end"
                    type="time"
                    value={quiet.end}
                    disabled={!quiet.enabled || quietState === 'saving'}
                    onChange={(event) => changeQuiet({ end: event.target.value })}
                    className={cn(TIME_INPUT_CLASS)}
                  />
                </div>
              </div>

              <p className="text-sm text-muted">
                Times are in your time zone ({describeTimeZone(timeZone, now)}).{' '}
                {overnight ? 'This window runs overnight into the next morning. ' : ''}
                Receipts and security messages, booking confirmations, and class and exam reminders are never delayed.
              </p>

              <div className="flex flex-wrap items-center gap-3">
                <Button type="button" loading={quietState === 'saving'} onClick={() => { void saveQuiet(); }}>
                  Save quiet hours
                </Button>
                <SaveStatus state={quietState} error={quietError} savedLabel="Quiet hours saved" />
              </div>
            </>
          )}
        </Card>
      </section>
    </>
  );
}
