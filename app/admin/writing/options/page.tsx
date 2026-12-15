'use client';

import { useCallback, useEffect, useState } from 'react';
import Link from 'next/link';
import { motion } from 'motion/react';
import {
  AlertTriangle,
  CheckCircle2,
  PenSquare,
  Save,
  RotateCcw,
  ToggleLeft,
  ToggleRight,
} from 'lucide-react';
import { AdminSettingsLayout, SettingsSection } from '@/components/admin/layout/admin-settings-layout';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Skeleton } from '@/components/admin/ui/skeleton';

const BREADCRUMBS = [
  { label: 'Admin', href: '/admin' },
  { label: 'Writing', href: '/admin/writing' },
  { label: 'AI Options' },
];
import {
  adminGetWritingOptions,
  adminUpdateWritingOptions,
  type AdminWritingOptions,
} from '@/lib/api';

type EditableOptions = Omit<AdminWritingOptions, 'updatedAt' | 'updatedByAdminId'>;

const DEFAULTS: EditableOptions = {
  aiGradingEnabled: true,
  aiCoachEnabled: true,
  killSwitchReason: null,
  freeTierEnabled: false,
  freeTierLimit: 0,
  freeTierWindowDays: 7,
};

function toEditable(opts: AdminWritingOptions): EditableOptions {
  const { updatedAt: _u, updatedByAdminId: _b, ...rest } = opts;
  void _u;
  void _b;
  return rest;
}

interface ToggleRowProps {
  label: string;
  description: string;
  value: boolean;
  onChange: (v: boolean) => void;
}

function ToggleRow({ label, description, value, onChange }: ToggleRowProps) {
  return (
    <div className="flex items-start justify-between gap-4 py-3">
      <div className="min-w-0">
        <div className="flex items-center gap-2">
          <span className="text-sm font-medium text-admin-fg-strong">{label}</span>
          {value ? (
            <Badge variant="success">On</Badge>
          ) : (
            <Badge variant="danger">Off</Badge>
          )}
        </div>
        <p className="mt-1 text-xs text-admin-fg-muted">{description}</p>
      </div>
      <button
        type="button"
        role="switch"
        aria-checked={value}
        aria-label={label}
        onClick={() => onChange(!value)}
        className="shrink-0"
      >
        {value ? (
          <ToggleRight className="h-7 w-7 text-admin-success" />
        ) : (
          <ToggleLeft className="h-7 w-7 text-admin-fg-muted" />
        )}
      </button>
    </div>
  );
}

export default function WritingOptionsPage() {
  const [server, setServer] = useState<AdminWritingOptions | null>(null);
  const [draft, setDraft] = useState<EditableOptions>(DEFAULTS);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [savedAt, setSavedAt] = useState<number | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const opts = await adminGetWritingOptions();
      setServer(opts);
      setDraft(toEditable(opts));
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to load Writing options');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const dirty = server ? JSON.stringify(toEditable(server)) !== JSON.stringify(draft) : false;
  // AI Grading has no switch here: its check is unreachable server-side (legacy grading fails closed first).
  // The stored aiGradingEnabled value stays in the draft and is sent back unchanged on save.
  const killSwitchActive = !draft.aiCoachEnabled;

  const handleReset = () => {
    if (server) setDraft(toEditable(server));
  };

  const handleSave = async () => {
    setSaving(true);
    setError(null);
    try {
      const payload: EditableOptions = {
        ...draft,
        // Normalise empty strings to null for nullable fields.
        killSwitchReason: draft.killSwitchReason?.trim() ? draft.killSwitchReason.trim() : null,
        freeTierLimit: Math.max(0, Math.floor(Number(draft.freeTierLimit) || 0)),
        freeTierWindowDays: Math.max(1, Math.floor(Number(draft.freeTierWindowDays) || 7)),
      };
      const saved = await adminUpdateWritingOptions(payload);
      setServer(saved);
      setDraft(toEditable(saved));
      setSavedAt(Date.now());
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to save Writing options');
    } finally {
      setSaving(false);
    }
  };

  if (loading) {
    return (
      <AdminSettingsLayout
        title="Writing AI Options"
        breadcrumbs={BREADCRUMBS}
        eyebrow="Writing"
        icon={<PenSquare className="h-5 w-5" />}
      >
        <Skeleton className="h-48 w-full" />
        <Skeleton className="h-48 w-full" />
        <Skeleton className="h-48 w-full" />
      </AdminSettingsLayout>
    );
  }

  return (
    <AdminSettingsLayout
      title="Writing AI Options"
      description="Control the legacy Writing coach-check switch and the free-tier entitlement that gates non-paying learners. The platform-wide AI kill-switch is in AI Usage. Changes apply immediately."
      breadcrumbs={BREADCRUMBS}
      eyebrow="Writing"
      icon={<PenSquare className="h-5 w-5" />}
      actions={(
        <div className="flex items-center gap-2">
          <Button
            variant="outline"
            size="sm"
            onClick={handleReset}
            disabled={!dirty || saving}
          >
            <RotateCcw className="mr-1.5 h-4 w-4" />
            Reset
          </Button>
          <Button
            variant="primary"
            size="sm"
            onClick={handleSave}
            disabled={!dirty || saving}
            loading={saving}
          >
            <Save className="mr-1.5 h-4 w-4" />
            {saving ? 'Saving…' : 'Save changes'}
          </Button>
        </div>
      )}
    >
      {error && (
        <motion.div
          initial={{ opacity: 0, y: -4 }}
          animate={{ opacity: 1, y: 0 }}
          transition={{ duration: 0.2 }}
          role="alert"
        >
          <Card surface="tinted-danger">
            <CardContent className="p-4">
              <div className="flex items-start gap-2 text-sm text-danger-strong">
                <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" />
                <span>{error}</span>
              </div>
            </CardContent>
          </Card>
        </motion.div>
      )}

      {savedAt && !error && (
        <motion.div
          key={savedAt}
          initial={{ opacity: 0, y: -4 }}
          animate={{ opacity: 1, y: 0 }}
          transition={{ duration: 0.2 }}
          role="status"
        >
          <Card surface="tinted-success">
            <CardContent className="p-4">
              <div className="flex items-center gap-2 text-sm text-success-strong">
                <CheckCircle2 className="h-4 w-4" />
                <span>Writing options saved.</span>
              </div>
            </CardContent>
          </Card>
        </motion.div>
      )}

      <SettingsSection
        title="AI Coach switch"
        description="Turning the coach off immediately stops its suggestions for every learner. Record a brief reason so future admins understand why it was turned off."
      >
        <div className="divide-y divide-admin-border">
          <ToggleRow
            label="AI Coach"
            description="Controls the legacy coach-check screen (phrase suggestions). When off, that screen returns no suggestions. The newer coach hints (V2) have their own switch in Runtime Settings > Writing Module."
            value={draft.aiCoachEnabled}
            onChange={(v) => setDraft((d) => ({ ...d, aiCoachEnabled: v }))}
          />
        </div>
        <p className="mt-3 text-xs text-admin-fg-muted">
          The platform-wide AI kill-switch and the per-feature kill list are managed in{' '}
          <Link href="/admin/ai-usage" className="font-medium text-[var(--admin-primary)] underline underline-offset-2">
            AI Usage &gt; Budget &amp; Kill-switch
          </Link>
          .
        </p>

        {killSwitchActive && (
          <motion.div
            initial={{ opacity: 0, height: 0 }}
            animate={{ opacity: 1, height: 'auto' }}
            transition={{ duration: 0.2 }}
            className="mt-3"
          >
            <label className="block">
              <span className="text-xs font-medium text-admin-fg-strong">
                Kill-switch reason
              </span>
              <textarea
                value={draft.killSwitchReason ?? ''}
                onChange={(e) =>
                  setDraft((d) => ({ ...d, killSwitchReason: e.target.value }))
                }
                placeholder="e.g. Provider incident: fall back to human review until resolved."
                rows={3}
                className="mt-1 w-full rounded-admin border border-admin-border bg-admin-bg-subtle px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-[var(--admin-primary)]"
                aria-label="Kill-switch reason"
              />
            </label>
          </motion.div>
        )}
      </SettingsSection>

      <SettingsSection
        title="Entitlement (Free Tier)"
        description="By default Writing AI is premium-only. Turn the free tier on to grant non-paying learners a quota per rolling window. A limit of 0 keeps access premium-only even when the tier is enabled."
      >
        <div className="divide-y divide-admin-border">
          <ToggleRow
            label="Free tier enabled"
            description="If off, only paying learners can use Writing AI grading + coach."
            value={draft.freeTierEnabled}
            onChange={(v) => setDraft((d) => ({ ...d, freeTierEnabled: v }))}
          />
        </div>

        <div className="mt-4 grid gap-4 sm:grid-cols-2">
          <label className="block">
            <span className="text-xs font-medium text-admin-fg-strong">
              Free tier limit (uses per window)
            </span>
            <input
              type="number"
              min={0}
              step={1}
              value={draft.freeTierLimit}
              onChange={(e) =>
                setDraft((d) => ({
                  ...d,
                  freeTierLimit: Number(e.target.value),
                }))
              }
              className="mt-1 w-full rounded-admin border border-admin-border bg-admin-bg-subtle px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-[var(--admin-primary)]"
              aria-label="Free tier limit"
            />
            <span className="mt-1 block text-2xs text-admin-fg-muted">
              0 = premium-only access.
            </span>
          </label>

          <label className="block">
            <span className="text-xs font-medium text-admin-fg-strong">
              Window length (days)
            </span>
            <input
              type="number"
              min={1}
              step={1}
              value={draft.freeTierWindowDays}
              onChange={(e) =>
                setDraft((d) => ({
                  ...d,
                  freeTierWindowDays: Number(e.target.value),
                }))
              }
              className="mt-1 w-full rounded-admin border border-admin-border bg-admin-bg-subtle px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-[var(--admin-primary)]"
              aria-label="Free tier window days"
            />
            <span className="mt-1 block text-2xs text-admin-fg-muted">
              Default 7 days (rolling).
            </span>
          </label>
        </div>
      </SettingsSection>

      <p className="text-2xs text-admin-fg-muted">
        {server?.updatedAt
          ? `Last saved ${new Date(server.updatedAt).toLocaleString()}`
          : 'Not yet saved'}
        {server?.updatedByAdminId ? ` · by ${server.updatedByAdminId}` : ''}
      </p>
    </AdminSettingsLayout>
  );
}
