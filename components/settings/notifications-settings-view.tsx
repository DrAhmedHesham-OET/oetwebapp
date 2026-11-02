'use client';

import { useEffect, useState, useSyncExternalStore } from 'react';
import Link from 'next/link';
import {
  ArrowLeft,
  Bell,
  CalendarClock,
  ClipboardCheck,
  Flame,
  Lock,
  Mail,
  Megaphone,
  MoonStar,
  RotateCcw,
  ShieldCheck,
  Smartphone,
  type LucideIcon,
} from 'lucide-react';
import { useNotificationCenter } from '@/contexts/notification-center-context';
import { LearnerPageHero, LearnerSurfaceSectionHeader } from '@/components/domain';
import { SaveStatus, type SettingsSaveState } from '@/components/settings/save-status';
import { InlineAlert } from '@/components/ui/alert';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { EmptyState } from '@/components/ui/empty-error';
import { Skeleton } from '@/components/ui/skeleton';
import { Switch } from '@/components/ui/switch';
import { getAppRuntimeKind, type AppRuntimeKind } from '@/lib/runtime-signals';
import type {
  NotificationEventPreferencePayload,
  NotificationGroupKey,
  NotificationGroupPatch,
  NotificationGroupPreference,
  NotificationPreferencePatchRequest,
} from '@/lib/types/notifications';
import { cn } from '@/lib/utils';

type ChannelKey = 'inApp' | 'email' | 'push';

const GROUP_ICONS: Record<NotificationGroupKey, LucideIcon> = {
  essential: ShieldCheck,
  results: ClipboardCheck,
  classes: CalendarClock,
  motivation: Flame,
  offers: Megaphone,
};

const CHANNEL_LABELS: Record<ChannelKey, string> = {
  inApp: 'In-app',
  email: 'Email',
  push: 'Push',
};

const subscribeNever = () => () => {};
const serverRuntimeKind = (): AppRuntimeKind => 'web';

function ChannelChip({
  label,
  groupLabel,
  on,
  disabled,
  onToggle,
}: {
  label: string;
  groupLabel: string;
  on: boolean;
  disabled: boolean;
  onToggle: () => void;
}) {
  return (
    <button
      type="button"
      aria-pressed={on}
      aria-label={`${groupLabel}: ${label}`}
      disabled={disabled}
      onClick={onToggle}
      className={cn(
        'pressable inline-flex min-h-11 items-center gap-1.5 rounded-full border px-4 text-sm font-semibold',
        'focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2',
        'disabled:cursor-not-allowed disabled:opacity-60',
        on ? 'border-primary/30 bg-primary/10 text-primary' : 'border-border bg-background-light text-muted',
      )}
    >
      <span className={cn('h-2 w-2 rounded-full', on ? 'bg-primary' : 'bg-border-hover')} aria-hidden="true" />
      {label}
      <span className="sr-only">{on ? ' is on' : ' is off'}</span>
    </button>
  );
}

/** Settings > Notifications: five plain-English groups, honest channel states, no raw event names. */
export function NotificationsSettingsView() {
  const {
    preferences,
    isPreferencesLoading,
    preferencesError,
    pushSupported,
    pushPublicKeyConfigured,
    pushPermission,
    pushEnabled,
    isUpdatingPush,
    updatePreferences,
    subscribeToPush,
    unsubscribeFromPush,
    ensureSettingsLoaded,
  } = useNotificationCenter();
  const runtimeKind = useSyncExternalStore(subscribeNever, getAppRuntimeKind, serverRuntimeKind);

  // Preferences and the push configuration load on first use, not at app start.
  useEffect(() => {
    ensureSettingsLoaded();
  }, [ensureSettingsLoaded]);

  const [saveState, setSaveState] = useState<SettingsSaveState>('idle');
  const [saveError, setSaveError] = useState<string | null>(null);
  const [confirmReset, setConfirmReset] = useState(false);
  const busy = saveState === 'saving';

  const groups = preferences?.groups ?? null;

  const save = async (payload: NotificationPreferencePatchRequest) => {
    setSaveState('saving');
    setSaveError(null);
    try {
      await updatePreferences(payload);
      setSaveState('saved');
    } catch (error) {
      setSaveError(error instanceof Error ? error.message : 'Could not save your notification choices.');
      setSaveState('error');
    }
  };

  const toggleChannel = (group: NotificationGroupPreference, channel: ChannelKey) => {
    const next = !group[channel].enabled;
    const patch: NotificationGroupPatch =
      channel === 'inApp' ? { inAppEnabled: next } : channel === 'email' ? { emailEnabled: next } : { pushEnabled: next };
    const groupPreferences: NonNullable<NotificationPreferencePatchRequest['groupPreferences']> = {};
    groupPreferences[group.key] = patch;
    void save({ groupPreferences });
  };

  // Every stored per-event choice is cleared, so each group falls back to the recommended defaults. Protected events are untouched.
  const resetToRecommended = async () => {
    if (!preferences) return;
    const cleared: NotificationEventPreferencePayload = { inAppEnabled: null, emailEnabled: null, pushEnabled: null, emailMode: null };
    const eventPreferences = Object.fromEntries(Object.keys(preferences.eventPreferences).map((key) => [key, cleared]));
    setConfirmReset(false);
    await save({
      globalInAppEnabled: true,
      globalEmailEnabled: true,
      globalPushEnabled: true,
      eventPreferences,
    });
  };

  // ── Honest channel state ──────────────────────────────────────────────────────
  const isWebBrowser = runtimeKind === 'web';
  const browserPushUsable = isWebBrowser && pushSupported && pushPublicKeyConfigured && pushPermission !== 'denied';
  let browserPushNote: string | null = null;
  if (!isWebBrowser) {
    browserPushNote = runtimeKind === 'capacitor-native'
      ? 'Phone push notifications are not available yet. Your alerts arrive in your notification centre and by email.'
      : 'Push notifications are not available in this app. Your alerts arrive in your notification centre and by email.';
  } else if (!pushSupported) {
    browserPushNote = 'This browser or device cannot receive push notifications. Your alerts still arrive in your notification centre and by email.';
  } else if (pushPermission === 'denied') {
    browserPushNote = 'Notifications are blocked for this site in your browser settings. Allow them there if you want browser alerts, then return to this page.';
  } else if (!pushPublicKeyConfigured) {
    browserPushNote = 'Browser push is not available right now. Your alerts still arrive in your notification centre and by email.';
  }

  const hero = (
    <LearnerPageHero
      eyebrow="Preferences"
      icon={Bell}
      title="Notifications"
      description="Choose which updates you want, and where. Your choices are saved to your account and apply on every device."
      aside={(
        <Button asChild variant="outline" size="sm">
          <Link href="/settings">
            <ArrowLeft className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
            Back to Settings
          </Link>
        </Button>
      )}
    />
  );

  if (isPreferencesLoading && !preferences) {
    return (
      <>
        {hero}
        <div className="space-y-3">
          {[0, 1, 2, 3, 4].map((item) => <Skeleton key={item} className="h-36 rounded-2xl" />)}
        </div>
      </>
    );
  }

  if (!preferences || !groups) {
    return (
      <>
        {hero}
        {preferencesError ? <InlineAlert variant="error">{preferencesError}</InlineAlert> : null}
        <EmptyState
          icon={<Bell className="h-8 w-8" />}
          title="Notification preferences are not available for this account yet."
        />
      </>
    );
  }

  return (
    <>
      {hero}

      {preferencesError ? <InlineAlert variant="error">{preferencesError}</InlineAlert> : null}

      {/* ── What you receive ─────────────────────────────────────────────────── */}
      <section className="space-y-3">
        <LearnerSurfaceSectionHeader
          icon={Bell}
          title="What you receive"
          description="Switch In-app, Email or Push on or off for each kind of update."
        />
        <div className="space-y-3">
          {groups.map((group) => {
            const GroupIcon = GROUP_ICONS[group.key] ?? Bell;
            const customised = !group.locked && (group.inApp.customised || group.email.customised || group.push.customised);
            return (
              <Card key={group.key} className="space-y-4">
                <div className="flex items-start gap-3">
                  <span className="flex h-11 w-11 shrink-0 items-center justify-center rounded-xl bg-lavender text-primary">
                    <GroupIcon className="h-5 w-5" aria-hidden="true" />
                  </span>
                  <div className="min-w-0 flex-1">
                    <div className="flex flex-wrap items-center gap-2">
                      <h3 className="text-base font-semibold text-navy">{group.label}</h3>
                      {group.locked ? (
                        <Badge variant="muted"><Lock className="me-1 inline h-3 w-3" aria-hidden="true" />Always on</Badge>
                      ) : null}
                      {customised ? <Badge variant="info">Customised</Badge> : null}
                    </div>
                    <p className="mt-0.5 text-sm text-muted">{group.description}</p>
                    <p className="mt-1 text-sm italic text-muted">For example: &ldquo;{group.example}&rdquo;</p>
                  </div>
                </div>

                {group.locked ? (
                  <p className="rounded-xl bg-background-light px-3.5 py-3 text-sm text-muted">
                    Delivered in your notification centre and by email whenever they apply to you.
                    {group.note ? ` ${group.note}` : ''}
                  </p>
                ) : (
                  <div>
                    <div role="group" aria-label={`${group.label} channels`} className="flex flex-wrap gap-2">
                      <ChannelChip label={CHANNEL_LABELS.inApp} groupLabel={group.label} on={group.inApp.enabled} disabled={busy} onToggle={() => toggleChannel(group, 'inApp')} />
                      <ChannelChip label={CHANNEL_LABELS.email} groupLabel={group.label} on={group.email.enabled} disabled={busy} onToggle={() => toggleChannel(group, 'email')} />
                      {browserPushUsable ? (
                        <ChannelChip label={CHANNEL_LABELS.push} groupLabel={group.label} on={group.push.enabled} disabled={busy} onToggle={() => toggleChannel(group, 'push')} />
                      ) : null}
                    </div>
                    {group.note ? <p className="mt-2 text-xs text-muted">{group.note}</p> : null}
                    {!group.defaultEnabled ? <p className="mt-2 text-xs text-muted">Off until you switch it on.</p> : null}
                  </div>
                )}
              </Card>
            );
          })}
        </div>
        <SaveStatus state={saveState} error={saveError} savedLabel="Your notification choices are saved" />
      </section>

      {/* ── Where you receive them ───────────────────────────────────────────── */}
      <section className="space-y-3">
        <LearnerSurfaceSectionHeader icon={Smartphone} title="Where you receive them" description="The channels available to you on this device." />
        <Card className="divide-y divide-border p-0">
          <div className="flex items-start gap-3 p-4">
            <Bell className="mt-0.5 h-5 w-5 shrink-0 text-primary" aria-hidden="true" />
            <div className="min-w-0">
              <p className="text-sm font-semibold text-navy">Notification centre</p>
              <p className="mt-0.5 text-sm text-muted">The bell in the app always keeps your essential account notices.</p>
            </div>
          </div>
          <div className="flex items-start gap-3 p-4">
            <Mail className="mt-0.5 h-5 w-5 shrink-0 text-primary" aria-hidden="true" />
            <div className="min-w-0">
              <p className="text-sm font-semibold text-navy">Email</p>
              <p className="mt-0.5 text-sm text-muted">
                Receipts, security and access emails are always sent. Optional emails follow the choices above, and
                offers are only emailed if you switch them on.
              </p>
            </div>
          </div>
          <div className="flex items-start justify-between gap-3 p-4">
            <div className="flex min-w-0 items-start gap-3">
              <Smartphone className="mt-0.5 h-5 w-5 shrink-0 text-primary" aria-hidden="true" />
              <div className="min-w-0">
                <p className="text-sm font-semibold text-navy">{isWebBrowser ? 'Browser push on this device' : 'Push notifications'}</p>
                {browserPushNote ? (
                  <p className="mt-0.5 text-sm text-muted">{browserPushNote}</p>
                ) : (
                  <p className="mt-0.5 text-sm text-muted">
                    {pushEnabled
                      ? 'Browser alerts are on for this device.'
                      : 'Turn this on to get browser alerts on this device. Your browser will ask for permission.'}
                  </p>
                )}
              </div>
            </div>
            {browserPushUsable ? (
              <Switch
                checked={pushEnabled}
                disabled={isUpdatingPush}
                label="Browser push on this device"
                onChange={() => {
                  setSaveError(null);
                  const action = pushEnabled ? unsubscribeFromPush() : subscribeToPush();
                  Promise.resolve(action).catch((error: unknown) => {
                    setSaveError(error instanceof Error ? error.message : 'Could not update browser alerts.');
                    setSaveState('error');
                  });
                }}
              />
            ) : (
              <Badge variant="muted" className="shrink-0">Not available</Badge>
            )}
          </div>
        </Card>
      </section>

      {/* ── Quiet hours and time zone ────────────────────────────────────────── */}
      <section className="space-y-3">
        <LearnerSurfaceSectionHeader icon={MoonStar} title="Quiet hours & time zone" />
        <Card className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
          <p className="text-sm text-muted">
            {preferences.quietHoursEnabled && preferences.quietHoursStartLocalTime && preferences.quietHoursEndLocalTime
              ? `Quiet hours are on, from ${preferences.quietHoursStartLocalTime} to ${preferences.quietHoursEndLocalTime} in your time zone.`
              : 'Quiet hours are off. Set a time window when optional push alerts should wait.'}
          </p>
          <Button asChild variant="outline" className="shrink-0">
            <Link href="/settings/time-zone">Time zone &amp; quiet hours</Link>
          </Button>
        </Card>
      </section>

      {/* ── Reset ────────────────────────────────────────────────────────────── */}
      <section className="flex flex-col gap-2 sm:items-start">
        {confirmReset ? (
          <div className="flex flex-wrap items-center gap-2 rounded-xl border border-border bg-surface p-3">
            <p className="text-sm text-navy">Reset all your notification choices to the recommended settings?</p>
            <Button type="button" size="sm" disabled={busy} onClick={() => { void resetToRecommended(); }}>Yes, reset</Button>
            <Button type="button" size="sm" variant="outline" onClick={() => setConfirmReset(false)}>Cancel</Button>
          </div>
        ) : (
          <Button type="button" variant="outline" size="sm" disabled={busy} onClick={() => setConfirmReset(true)} className="text-primary">
            <RotateCcw className="h-4 w-4" aria-hidden="true" />
            Reset to recommended settings
          </Button>
        )}
      </section>
    </>
  );
}
