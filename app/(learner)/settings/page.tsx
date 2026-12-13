'use client';

import { useContext, useEffect, useState } from 'react';
import Link from 'next/link';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { MotionSection } from '@/components/ui/motion-primitives';
import {
  Accessibility,
  Bell,
  Calendar,
  ChevronRight,
  Clock,
  CreditCard,
  Laptop,
  Settings as SettingsIcon,
  Shield,
  Snowflake,
  Target,
  Trash2,
  User,
  Vibrate,
  Volume2,
  Wifi,
} from 'lucide-react';
import { Capacitor } from '@capacitor/core';
import { isHapticsEnabled, setHapticsEnabled } from '@/lib/mobile/haptics';
import { AuthContext } from '@/contexts/auth-context';
import { analytics } from '@/lib/analytics';
import { fetchSettingsData, fetchUserProfile, updateSettingsSection } from '@/lib/api';
import { queryKeys } from '@/lib/query/hooks';
import { InlineAlert } from '@/components/ui/alert';
import { Card } from '@/components/ui/card';
import { Switch } from '@/components/ui/switch';
import { SaveStatus, type SettingsSaveState } from '@/components/settings/save-status';
import { cn } from '@/lib/utils';
import { LearnerPageHero, LearnerSurfaceSectionHeader } from '@/components/domain';

type SettingType = 'link' | 'toggle';

interface SettingItem {
  id: string;
  title: string;
  description: string;
  icon: React.ElementType;
  type: SettingType;
  /** Where a link row goes. */
  href?: string;
}

interface SettingGroup {
  title: string;
  items: SettingItem[];
}

// Candidate settings navigation (owner handover 2 Nov 2026, section 01). A subscription freeze pauses paid access only, so
// every row below stays available and editable while a subscription is frozen.
const settingsGroups: SettingGroup[] = [
  {
    title: 'Account',
    items: [
      { id: 'profile', title: 'My Profile', description: 'Your name, email, profession and profile photo', icon: User, type: 'link', href: '/settings/profile' },
      { id: 'privacy', title: 'Privacy & Active Sessions', description: 'Your data, recordings, and the devices signed in to your account', icon: Shield, type: 'link', href: '/settings/privacy' },
    ],
  },
  {
    title: 'Subscriptions',
    items: [
      { id: 'subscriptions', title: 'My Subscriptions & Packages', description: 'Every purchase, expiry date and credit balance in one place', icon: CreditCard, type: 'link', href: '/settings/subscriptions' },
      { id: 'freeze', title: 'Freeze / Resume My Subscriptions', description: 'Pause your paid access once, and resume it whenever you like', icon: Snowflake, type: 'link', href: '/settings/subscriptions#freeze' },
    ],
  },
  {
    title: 'Study',
    items: [
      { id: 'study', title: 'Exam Date & Study Preferences', description: 'Your test date, weekly study hours and target country', icon: Calendar, type: 'link', href: '/settings/study' },
      { id: 'exam-format', title: 'Computer / Paper selection', description: 'Choose the OET format you are preparing for', icon: Laptop, type: 'link', href: '/settings/study#exam-format' },
      { id: 'goals', title: 'Goals', description: 'Set your target scores and milestones', icon: Target, type: 'link', href: '/settings/goals' },
    ],
  },
  {
    title: 'Preferences',
    items: [
      { id: 'notifications', title: 'Notifications', description: 'Choose which updates you get, and where', icon: Bell, type: 'link', href: '/settings/notifications' },
      { id: 'time-zone', title: 'Time Zone & Quiet Hours', description: 'See every session in your own time, and set quiet hours', icon: Clock, type: 'link', href: '/settings/time-zone' },
    ],
  },
  {
    title: 'Accessibility',
    items: [
      { id: 'accessibility', title: 'Accessibility', description: 'Text size, contrast, reduced motion and keyboard hints', icon: Accessibility, type: 'link', href: '/settings/accessibility' },
      { id: 'audio', title: 'Audio Preferences', description: 'Playback speed and listening defaults', icon: Volume2, type: 'link', href: '/settings/audio' },
      { id: 'low-bandwidth', title: 'Performance options', description: 'Low-bandwidth mode reduces data use on slower connections', icon: Wifi, type: 'toggle' },
      { id: 'vibration', title: 'Vibration', description: 'A light vibration when you tap buttons and finish activities (this device only)', icon: Vibrate, type: 'toggle' },
    ],
  },
  {
    title: 'Danger Zone',
    items: [
      { id: 'danger-zone', title: 'Delete Account', description: 'Permanently delete your account and all associated data', icon: Trash2, type: 'link', href: '/settings/danger-zone' },
    ],
  },
];

export default function Settings() {
  const authContext = useContext(AuthContext);
  const queryClient = useQueryClient();
  const queryUserId = authContext?.user?.userId ?? 'current';
  const queriesEnabled = authContext ? !authContext.loading && authContext.isAuthenticated : true;
  const settingsQuery = useQuery({
    queryKey: queryKeys.settings.home(queryUserId),
    queryFn: fetchSettingsData,
    staleTime: 60_000,
    enabled: queriesEnabled,
  });
  const profileQuery = useQuery({
    queryKey: queryKeys.profile.self(queryUserId),
    queryFn: fetchUserProfile,
    staleTime: 60_000,
    enabled: queriesEnabled,
  });
  const [toggleOverride, setToggleOverride] = useState<{ userId: string; value: boolean } | null>(null);
  const [saveState, setSaveState] = useState<SettingsSaveState>('idle');
  const [saveError, setSaveError] = useState<string | null>(null);
  const [savingId, setSavingId] = useState<string | null>(null);
  const settingsMutation = useMutation({
    mutationFn: ({ lowBandwidthMode }: { userId: string; lowBandwidthMode: boolean }) =>
      updateSettingsSection('audio', { lowBandwidthMode }),
    onSuccess: async (_, { userId, lowBandwidthMode }) => {
      queryClient.setQueryData(
        queryKeys.settings.home(userId),
        (current: Awaited<ReturnType<typeof fetchSettingsData>> | undefined) => current
          ? { ...current, audio: { ...current.audio, lowBandwidthMode } }
          : current,
      );
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.settings.home(userId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.settings.section(userId, 'audio') }),
      ]);
      setToggleOverride(null);
    },
  });
  const serverLowBandwidth = Boolean(settingsQuery.data?.audio?.lowBandwidthMode ?? false);
  const lowBandwidthEnabled = toggleOverride?.userId === queryUserId
    ? toggleOverride.value
    : serverLowBandwidth;
  // Vibration only exists in the phone apps and is stored on the device, not the account.
  const [isNativeApp, setIsNativeApp] = useState(false);
  const [vibrationOn, setVibrationOn] = useState(true);
  useEffect(() => {
    setIsNativeApp(Capacitor.isNativePlatform());
    setVibrationOn(isHapticsEnabled());
  }, []);
  const toggles: Record<string, boolean> = { 'low-bandwidth': lowBandwidthEnabled, vibration: vibrationOn };
  const profileName = profileQuery.data?.displayName ?? '';
  const profileEmail = profileQuery.data?.email ?? '';
  const loading = queriesEnabled && (settingsQuery.isPending || profileQuery.isPending);
  const queryError = settingsQuery.error ?? profileQuery.error;
  const loadError = queryError instanceof Error ? queryError.message : queryError ? 'Failed to load settings.' : null;

  useEffect(() => {
    analytics.track('content_view', { page: 'settings' });
  }, []);

  const handleToggle = async (id: string) => {
    const nextValue = !toggles[id];
    if (id === 'vibration') {
      setHapticsEnabled(nextValue);
      setVibrationOn(nextValue);
      setSaveError(null);
      setSaveState('saved');
      analytics.track('content_view', { page: 'settings', setting: id, value: String(nextValue) });
      return;
    }
    setToggleOverride({ userId: queryUserId, value: nextValue });
    setSavingId(id);
    setSaveState('saving');
    setSaveError(null);
    try {
      if (id === 'low-bandwidth') {
        await settingsMutation.mutateAsync({ userId: queryUserId, lowBandwidthMode: nextValue });
      }
      setSaveState('saved');
      analytics.track('content_view', { page: 'settings', setting: id, value: String(nextValue) });
    } catch (err) {
      // The switch goes back to what is really saved, and the failure is announced.
      setToggleOverride({ userId: queryUserId, value: !nextValue });
      setSaveError(err instanceof Error ? err.message : 'Could not save this setting. Please try again.');
      setSaveState('error');
    } finally {
      setSavingId(null);
    }
  };

  return (
    <>
      <LearnerPageHero
        eyebrow="Control Center"
        icon={SettingsIcon}
        accent="primary"
        title="Adjust account and study settings without hunting for them"
        description="Subscriptions, study choices, notifications, time zone and accessibility all live here. Settings stay available even while a subscription is frozen."
        highlights={[
          { icon: User, label: 'Profile', value: loading ? 'Loading...' : profileName || 'Learner' },
          { icon: Bell, label: 'Account email', value: loading ? 'Loading...' : profileEmail || 'No email available' },
          { icon: Wifi, label: 'Low-bandwidth mode', value: toggles['low-bandwidth'] ? 'On' : 'Off' },
        ]}
      />

      {loadError ? <InlineAlert variant="error">{loadError}</InlineAlert> : null}

      {settingsGroups.map((group, groupIndex) => (
        <MotionSection key={group.title} delayIndex={groupIndex} className="space-y-3">
          <LearnerSurfaceSectionHeader title={group.title} />
          <Card padding="none" className="divide-y divide-border overflow-hidden">
            {group.items.filter((item) => item.id !== 'vibration' || isNativeApp).map((item) => {
              const Icon = item.icon;
              const isDanger = item.id === 'danger-zone';
              const rowClass = 'group flex min-h-16 items-center gap-4 px-4 py-4 transition-colors duration-200 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary sm:px-5';
              const body = (
                <>
                  <div className={cn('flex h-11 w-11 shrink-0 items-center justify-center rounded-xl', isDanger ? 'bg-danger/10 text-danger-strong' : 'bg-lavender text-primary')}>
                    <Icon className="h-5 w-5" aria-hidden="true" />
                  </div>
                  <div className="min-w-0 flex-1">
                    <h3 className={cn('text-base font-semibold', isDanger ? 'text-danger-strong' : 'text-navy')}>{item.title}</h3>
                    <p className={cn('mt-0.5 text-sm', isDanger ? 'text-danger-strong/80' : 'text-muted')}>{item.description}</p>
                  </div>
                </>
              );

              if (item.type === 'link' && item.href) {
                return (
                  <Link
                    key={item.id}
                    href={item.href}
                    onClick={() => analytics.track('content_view', { page: 'settings', setting: item.id, action: 'open' })}
                    className={cn(rowClass, isDanger ? 'hover:bg-danger/5' : 'hover:bg-background-light')}
                  >
                    {body}
                    <ChevronRight
                      className={cn(
                        'h-5 w-5 shrink-0 transition-transform duration-200 group-hover:translate-x-0.5 rtl:rotate-180 rtl:group-hover:-translate-x-0.5',
                        isDanger ? 'text-danger-strong' : 'text-muted group-hover:text-primary',
                      )}
                      aria-hidden="true"
                    />
                  </Link>
                );
              }

              return (
                <div key={item.id} role="group" className={rowClass}>
                  {body}
                  <Switch
                    checked={Boolean(toggles[item.id])}
                    onChange={() => { void handleToggle(item.id); }}
                    disabled={savingId === item.id}
                    label={`Toggle ${item.title}`}
                  />
                </div>
              );
            })}
          </Card>
          {group.title === 'Accessibility' ? <SaveStatus state={saveState} error={saveError} savedLabel="Setting saved" /> : null}
        </MotionSection>
      ))}
    </>
  );
}
