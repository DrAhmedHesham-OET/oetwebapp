'use client';

/**
 * Admin · Result visibility (Speaking and Writing share this one screen).
 *
 * Controls which parts of a graded result are revealed to the learner. Each toggle maps 1:1 to a boolean
 * field on the subtest's visibility DTO. The two routes `/admin/speaking/result-visibility` and
 * `/admin/writing/result-visibility` are thin pages that render `<ResultVisibilitySettings subtest=... />`.
 *
 * - Speaking: `SpeakingResultVisibilityDto`; global default row (`rolePlayCardId: null`), no card override edited here.
 * - Writing: `WritingResultVisibilityDto` (spec §15.1), backed by `getResultVisibilityConfig` /
 *   `updateResultVisibilityConfig`; global default (`scenarioId: null`), no scenario override edited here.
 */

import { useCallback, useEffect, useState } from 'react';
import { motion } from 'motion/react';
import {
  AlertTriangle,
  CheckCircle2,
  Eye,
  RotateCcw,
  Save,
  ToggleLeft,
  ToggleRight,
} from 'lucide-react';
import {
  AdminSettingsLayout,
  SettingsSection,
} from '@/components/admin/layout/admin-settings-layout';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Button } from '@/components/admin/ui/button';
import { Skeleton } from '@/components/admin/ui/skeleton';
import {
  adminGetSpeakingResultVisibility,
  adminUpsertSpeakingResultVisibility,
} from '@/lib/api/speaking-result-visibility';
import type { SpeakingResultVisibilityDto } from '@/lib/api/speaking-result-visibility';
import {
  getResultVisibilityConfig,
  updateResultVisibilityConfig,
} from '@/lib/writing/exam-api';
import type { WritingResultVisibilityDto } from '@/lib/writing/types';

interface ToggleSpec<T> {
  key: Extract<keyof T, string>;
  label: string;
  description: string;
}

/** Everything that differs between the two subtests. Must be a module-level constant (stable identity). */
interface VisibilityConfig<T extends object> {
  /** Eyebrow label, also the middle breadcrumb. */
  subtest: 'Speaking' | 'Writing';
  breadcrumbs: { label: string; href?: string }[];
  description: string;
  /** Placeholder shown before the server value arrives. */
  defaults: T;
  scoreToggles: ToggleSpec<T>[];
  detailToggles: ToggleSpec<T>[];
  load: () => Promise<T>;
  save: (draft: T) => Promise<T>;
}

const SPEAKING_CONFIG: VisibilityConfig<SpeakingResultVisibilityDto> = {
  subtest: 'Speaking',
  breadcrumbs: [
    { label: 'Admin', href: '/admin' },
    { label: 'Speaking', href: '/admin/speaking' },
    { label: 'Result visibility' },
  ],
  description:
    'Control which parts of a graded Speaking result are revealed to learners. Changes apply to the global default until you add a card override.',
  defaults: {
    rolePlayCardId: null,
    showSubmissionReceived: true,
    showAiEstimate: true,
    showReadinessBand: true,
    showTutorScore: true,
    showFullCriteria: true,
    showTranscript: true,
    showTutorComments: true,
    showRecommendedDrills: true,
    allowReattempt: true,
    updatedAt: '',
  },
  scoreToggles: [
    {
      key: 'showSubmissionReceived',
      label: 'Submission received',
      description: "Confirm that the learner's submission was received and queued for marking.",
    },
    {
      key: 'showAiEstimate',
      label: 'AI estimate',
      description: 'Reveal the provisional AI estimate before a tutor review is complete.',
    },
    {
      key: 'showReadinessBand',
      label: 'Readiness band',
      description: 'Reveal the readiness band label alongside the estimated scaled score.',
    },
    {
      key: 'showTutorScore',
      label: 'Tutor score',
      description: 'Reveal the tutor / moderated result once the review is complete.',
    },
    {
      key: 'showFullCriteria',
      label: 'Full criteria breakdown',
      description: 'Show the per-criterion speaking scores, not just the summary score.',
    },
  ],
  detailToggles: [
    {
      key: 'showTranscript',
      label: 'Transcript',
      description: 'Allow learners to review the role-play transcript.',
    },
    {
      key: 'showTutorComments',
      label: 'Tutor comments',
      description: 'Expose tutor annotations on the transcript if they exist.',
    },
    {
      key: 'showRecommendedDrills',
      label: 'Recommended drills',
      description: 'Show follow-up drills derived from the assessment.',
    },
    {
      key: 'allowReattempt',
      label: 'Allow reattempt',
      description: 'Let the learner start another attempt from the Speaking check flow.',
    },
  ],
  load: () => adminGetSpeakingResultVisibility(),
  save: (draft) => adminUpsertSpeakingResultVisibility({ ...draft, rolePlayCardId: null }),
};

const WRITING_CONFIG: VisibilityConfig<WritingResultVisibilityDto> = {
  subtest: 'Writing',
  breadcrumbs: [
    { label: 'Admin', href: '/admin' },
    { label: 'Writing', href: '/admin/writing' },
    { label: 'Result visibility' },
  ],
  description:
    'Control which parts of a graded Writing result are revealed to learners. Changes apply to feedback rendered after you save.',
  defaults: {
    showSubmissionReceived: true,
    showAiEstimate: true,
    showTutorScore: true,
    showFullCriteria: true,
    showAnnotatedResponse: true,
    showMissingContent: true,
    showModelAnswer: false,
    showContentChecklist: true,
  },
  scoreToggles: [
    {
      key: 'showSubmissionReceived',
      label: 'Submission received',
      description: 'Confirm to the learner that their letter was received and is queued for review.',
    },
    {
      key: 'showAiEstimate',
      label: 'AI estimate',
      description: 'Reveal the provisional AI band estimate before a tutor reviews.',
    },
    {
      key: 'showTutorScore',
      label: 'Tutor score',
      description: 'Reveal the tutor / moderated score once the review is complete.',
    },
    {
      key: 'showFullCriteria',
      label: 'Full criteria breakdown',
      description: 'Show the per-criterion (C1–C6) scores, not just the overall band.',
    },
  ],
  detailToggles: [
    {
      key: 'showAnnotatedResponse',
      label: 'Annotated response',
      description: "Show the learner's own letter with the tutor's inline annotations.",
    },
    {
      key: 'showMissingContent',
      label: 'Missing content',
      description: 'List the key content points the letter omitted.',
    },
    {
      key: 'showContentChecklist',
      label: 'Content checklist',
      description: 'Show how each key and irrelevant content point was handled.',
    },
    {
      key: 'showModelAnswer',
      label: 'Model answer',
      description: 'Reveal the reference model letter. Off by default to protect authored content.',
    },
  ],
  load: () => getResultVisibilityConfig(),
  save: (draft) => updateResultVisibilityConfig({ ...draft, scenarioId: null }),
};

function ToggleRow({
  spec,
  value,
  onChange,
}: {
  spec: { label: string; description: string };
  value: boolean;
  onChange: (next: boolean) => void;
}) {
  return (
    <div className="flex items-start justify-between gap-4 py-3">
      <div className="min-w-0">
        <span className="text-sm font-medium text-admin-fg-strong">{spec.label}</span>
        <p className="mt-1 text-xs text-admin-fg-muted">{spec.description}</p>
      </div>
      <button
        type="button"
        role="switch"
        aria-checked={value}
        aria-label={spec.label}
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

function VisibilityEditor<T extends object>({ config }: { config: VisibilityConfig<T> }) {
  const [server, setServer] = useState<T | null>(null);
  const [draft, setDraft] = useState<T>(config.defaults);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [savedAt, setSavedAt] = useState<number | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const dto = await config.load();
      setServer(dto);
      setDraft(dto);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to load result visibility');
    } finally {
      setLoading(false);
    }
  }, [config]);

  useEffect(() => {
    void load();
  }, [load]);

  const dirty = server ? JSON.stringify(server) !== JSON.stringify(draft) : false;

  const handleReset = () => {
    if (server) setDraft(server);
  };

  const setField = (key: Extract<keyof T, string>, value: boolean) =>
    setDraft((current) => ({ ...current, [key]: value }));

  const handleSave = async () => {
    setSaving(true);
    setError(null);
    try {
      const saved = await config.save(draft);
      setServer(saved);
      setDraft(saved);
      setSavedAt(Date.now());
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to save result visibility');
    } finally {
      setSaving(false);
    }
  };

  if (loading) {
    return (
      <AdminSettingsLayout
        title="Result visibility"
        breadcrumbs={config.breadcrumbs}
        eyebrow={config.subtest}
        icon={<Eye className="h-5 w-5" />}
      >
        <Skeleton className="h-48 w-full" />
        <Skeleton className="h-48 w-full" />
      </AdminSettingsLayout>
    );
  }

  const renderToggles = (specs: ToggleSpec<T>[]) => (
    <div className="divide-y divide-admin-border">
      {specs.map((spec) => (
        <ToggleRow
          key={spec.key}
          spec={spec}
          value={(draft[spec.key] as unknown) === true}
          onChange={(next) => setField(spec.key, next)}
        />
      ))}
    </div>
  );

  return (
    <AdminSettingsLayout
      title="Result visibility"
      description={config.description}
      breadcrumbs={config.breadcrumbs}
      eyebrow={config.subtest}
      icon={<Eye className="h-5 w-5" />}
      actions={(
        <div className="flex items-center gap-2">
          <Button variant="outline" size="sm" onClick={handleReset} disabled={!dirty || saving}>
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
              <div className="flex items-start gap-2 text-sm text-admin-danger">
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
              <div className="flex items-center gap-2 text-sm text-admin-success">
                <CheckCircle2 className="h-4 w-4" />
                <span>Result visibility saved.</span>
              </div>
            </CardContent>
          </Card>
        </motion.div>
      )}

      <SettingsSection
        title="Scores"
        description="What scoring information the learner can see, and when."
      >
        {renderToggles(config.scoreToggles)}
      </SettingsSection>

      <SettingsSection
        title="Feedback detail"
        description="How much marking detail and which study aids are released to the learner."
      >
        {renderToggles(config.detailToggles)}
      </SettingsSection>
    </AdminSettingsLayout>
  );
}

export function ResultVisibilitySettings({ subtest }: { subtest: 'speaking' | 'writing' }) {
  return subtest === 'speaking' ? (
    <VisibilityEditor config={SPEAKING_CONFIG} />
  ) : (
    <VisibilityEditor config={WRITING_CONFIG} />
  );
}
