'use client';

/**
 * UBAG provider control board — ON/OFF toggles routing OET AI features to
 * the UBAG OpenAI facade (`http://ubag-vps-gateway-1:8080/v1/openai`,
 * provider Code `ubag`, OpenAiCompatible dialect) instead of the Anthropic /
 * OpenAI defaults. Every toggle writes an AiFeatureRoute row (or deletes it),
 * so changes are instant and need no deploy. Rollback is the same switch.
 *
 * Grouping (see docs/AI-USAGE-POLICY.md UBAG section):
 *  A. Admin & content drafts — safe first-adopter group (internal users).
 *  B. Learner, non-scoring — advisory features that tolerate 10–60s latency.
 *  C. Conversation partner — works, but every reply waits on a browser job.
 *  D. Scoring-critical — behind an explicit confirmation modal; browser-model
 *     grading quality is unverified vs the Anthropic baseline.
 *  E. Media in/out via UBAG — audio, OCR, embeddings and strict-JSON rows
 *     served through the facade (attachments, audio/transcriptions,
 *     /embeddings, JSON coercion).
 */

import { useCallback, useEffect, useMemo, useState } from 'react';
import { assistantModelLabel } from '@/lib/ai-assistant/model-label';
import { PlugZap } from 'lucide-react';
import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { KpiStrip } from '@/components/admin/layout/admin-operations-layout';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Input, Select } from '@/components/ui/form-controls';
import { Modal } from '@/components/ui/modal';
import { Toast } from '@/components/ui/alert';
import { TabPanel, Tabs, type Tab } from '@/components/ui/tabs';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import {
  deleteAiFeatureRoute,
  discoverAiProviderModels,
  fetchAiFeatureRoutes,
  fetchAiProviders,
  testAiProvider,
  testAiProviderModel,
  updateAiProvider,
  upsertAiFeatureRoute,
  type AiFeatureRouteRow,
  type AiModelTestStep,
  type AiProviderModelTestResult,
  type AiProviderRow,
  type AiProviderTestStatus,
} from '@/lib/ai-management-api';

type PageStatus = 'loading' | 'success' | 'error';
type ToastState = { variant: 'success' | 'error'; message: string } | null;
type Risk = 'standard' | 'latency' | 'scoring';

interface BoardFeature {
  code: string;
  label: string;
  /** Facade model ID used when the toggle is switched on. */
  model: string;
  note?: string;
}

interface BoardGroup {
  id: string;
  title: string;
  blurb: string;
  risk: Risk;
  features: BoardFeature[];
  /** Default UBAG facade model applied to the whole part when no per-feature draft exists. */
  defaultModel: string;
}

const UBAG_PROVIDER_CODE = 'ubag';

const UBAG_TABS: Tab[] = [
  { id: 'provider', label: 'Provider' },
  { id: 'drafts', label: 'Admin & learner' },
  { id: 'live', label: 'Conversation & scoring' },
  { id: 'media', label: 'Media & other' },
];

/** Which feature groups each tab shows (the Provider tab shows none). */
const TAB_GROUPS: Record<string, string[]> = {
  drafts: ['admin', 'learner'],
  live: ['conversation', 'scoring'],
  media: ['media'],
};

// Chat models verified through OET's production credential. Discovery may
// narrow this list, but cannot reintroduce settings, mocks or retired providers.
const UBAG_MODEL_FALLBACK = [
  'chatgpt_web|GPT-6',
  'deepseek_web',
  'gemini_web|3.8 Flash High',
];
const modelLabel = assistantModelLabel;
const CHATGPT = 'chatgpt_web|GPT-6';
const DEEPSEEK = 'deepseek_web';

const GROUPS: BoardGroup[] = [
  {
    id: 'admin',
    title: 'A · Admin drafts',
    blurb: 'Internal users only, no learner risk. Recommended first.',
    risk: 'standard',
    defaultModel: CHATGPT,
    features: [
      { code: 'admin.content_generation', label: 'Content generation', model: CHATGPT },
      { code: 'admin.grammar_draft', label: 'Grammar lesson drafting', model: CHATGPT },
      { code: 'admin.pronunciation_draft', label: 'Pronunciation drill drafting', model: CHATGPT },
      { code: 'admin.conversation_draft', label: 'Conversation scenario drafting', model: DEEPSEEK },
      { code: 'admin.vocabulary_draft', label: 'Vocabulary term drafting', model: DEEPSEEK },
      { code: 'admin.listening_draft', label: 'Listening structure drafting', model: CHATGPT },
      { code: 'admin.reading_draft', label: 'Reading extraction drafting', model: CHATGPT },
      { code: 'admin.writing_draft', label: 'Writing material drafting', model: CHATGPT },
      { code: 'admin.listening.skill_tag', label: 'Listening skill tagging', model: CHATGPT },
      { code: 'admin.listening.transcript_segment', label: 'Transcript segmentation', model: CHATGPT },
      { code: 'writing.model_answer_pregenerate', label: 'Writing model-answer pregeneration', model: CHATGPT, note: 'Admin-triggered, one-time per task — not itself a score.' },
      { code: 'card.draft.v1', label: 'Role-play card drafting', model: CHATGPT },
    ],
  },
  {
    id: 'learner',
    title: 'B · Learner',
    blurb: 'Advisory, non-scoring features. Expect 10–60s latency before enabling each one.',
    risk: 'standard',
    defaultModel: DEEPSEEK,
    features: [
      { code: 'vocabulary.gloss', label: 'Word gloss (ideal canary)', model: DEEPSEEK },
      { code: 'summarise.passage', label: 'Study-notes summarisation', model: DEEPSEEK },
      { code: 'reading.explanation.v1', label: 'Reading explanations', model: CHATGPT },
      { code: 'reading.passage_qna.v1', label: 'Passage Q&A', model: CHATGPT },
      { code: 'reading.vocabulary.card', label: 'Reading vocabulary cards', model: DEEPSEEK },
      { code: 'listening.explanation.v1', label: 'Listening explanations', model: CHATGPT },
      { code: 'pronunciation.tip', label: 'Pronunciation tips', model: CHATGPT },
      { code: 'pronunciation.feedback', label: 'Pronunciation coaching', model: CHATGPT },
      { code: 'writing.coach.suggest', label: 'Inline writing suggestions', model: CHATGPT },
      { code: 'writing.coach.explain', label: 'Why-is-this-wrong explanations', model: CHATGPT },
      { code: 'writing.coach.v1', label: 'Writing coach v1', model: CHATGPT },
      { code: 'writing.rewrite.v1', label: 'Writing rewrite', model: CHATGPT },
      { code: 'writing.scenario.generate.v1', label: 'Scenario generation', model: CHATGPT },
      { code: 'writing.outline.v1', label: 'Outline drafting', model: CHATGPT },
      { code: 'writing.paraphrase.v1', label: 'Paraphrase drills', model: CHATGPT },
      { code: 'writing.ask.v1', label: 'Writing Q&A', model: CHATGPT },
      { code: 'writing.canon.detect.v1', label: 'Canon detection', model: CHATGPT },
      { code: 'recalls.mistake_explain', label: 'Recall mistake explanations', model: DEEPSEEK },
      { code: 'recalls.revision_plan', label: 'Recall revision plans', model: DEEPSEEK },
      { code: 'mock.remediation_draft', label: 'Mock remediation intro', model: CHATGPT, note: 'Non-scoring enrichment text only.' },
      { code: 'tutor.recommendation.v1', label: 'Tutor recommendations', model: CHATGPT },
      { code: 'class.assistant.qna.v1', label: 'Class assistant Q&A', model: CHATGPT },
      { code: 'class.recording.translate.v1', label: 'Class summary translation (EN→AR)', model: CHATGPT },
    ],
  },
  {
    id: 'conversation',
    title: 'C · Conversation',
    blurb: 'Every reply waits on a 10–60s browser job. Enable only with UX acceptance.',
    risk: 'latency',
    defaultModel: DEEPSEEK,
    features: [
      { code: 'conversation.opening', label: 'AI partner opening', model: DEEPSEEK },
      { code: 'conversation.reply', label: 'AI partner mid-session replies', model: DEEPSEEK },
      { code: 'speaking.patient.turn.v1', label: 'Speaking patient turns', model: DEEPSEEK },
      { code: 'ai_assistant.admin', label: 'AI assistant (admin)', model: CHATGPT },
      { code: 'ai_assistant.expert', label: 'AI assistant (expert)', model: CHATGPT },
      { code: 'ai_assistant.learner', label: 'AI assistant (learner)', model: CHATGPT },
    ],
  },
  {
    id: 'scoring',
    title: 'D · Scoring',
    blurb: 'Affects score predictions. Browser-model grading is unverified vs Anthropic: confirm each enable and run a parallel-evaluation window first.',
    risk: 'scoring',
    defaultModel: CHATGPT,
    features: [
      { code: 'writing.grade', label: 'Writing grading', model: CHATGPT },
      { code: 'writing.sample_score', label: 'Writing sample scoring', model: CHATGPT },
      { code: 'writing.drill.grade.v1', label: 'Drill grading', model: CHATGPT },
      { code: 'writing.appeal.v1', label: 'Appeal second opinion', model: CHATGPT },
      { code: 'speaking.grade', label: 'Speaking evaluation', model: CHATGPT },
      { code: 'speaking.score.v2', label: 'Speaking dual-grader v2', model: CHATGPT },
      { code: 'mock.full_grade', label: 'Full mock grading', model: CHATGPT, note: 'Applies only where AI grading is allowed; mock contexts stay human-marked by policy.' },
      { code: 'conversation.evaluation', label: 'Post-session scoring + rubric', model: CHATGPT },
      { code: 'pronunciation.score', label: 'Pronunciation attempt scoring', model: CHATGPT },
    ],
  },
  {
    id: 'media',
    title: 'E · Media',
    blurb: 'Audio, OCR, embeddings and strict-JSON rows served through the UBAG facade. 10–60s per call; embeddings are deterministic hash vectors, not semantic.',
    risk: 'latency',
    defaultModel: CHATGPT,
    features: [
      { code: 'pronunciation.linguistic.score.v1', label: 'Linguistic pronunciation scoring', model: CHATGPT, note: 'Audio rides ubag_attachments; provider listens + scores JSON.' },
      { code: 'ocr.listening.parta', label: 'Listening Part A OCR', model: CHATGPT, note: 'PDF/image via ubag_attachments; provider returns Markdown.' },
      { code: 'ocr.content.pdf_fallback', label: 'Scanned-PDF OCR fallback', model: CHATGPT, note: 'PDF via ubag_attachments.' },
      { code: 'ocr.writing.handwriting', label: 'Handwriting OCR', model: CHATGPT, note: 'Image via ubag_attachments.' },
      { code: 'ocr.listening.partbc', label: 'Listening Part B/C OCR', model: CHATGPT, note: 'PDF/image via ubag_attachments.' },
      { code: 'listening.parta.extract', label: 'Part A manifest structuring', model: CHATGPT, note: 'Facade JSON + forced-tool emulation.' },
      { code: 'listening.parta.score', label: 'Part A per-gap marking', model: CHATGPT, note: 'Facade JSON + forced-tool emulation.' },
      { code: 'listening.partbc.extract', label: 'Part B/C key structuring', model: CHATGPT, note: 'Facade JSON + forced-tool emulation.' },
      { code: 'stt.speaking.transcribe', label: 'Speaking transcription', model: 'whisper-1', note: 'Facade audio/transcriptions; provider listens.' },
      { code: 'stt.pronunciation.transcribe', label: 'Pronunciation transcription', model: 'whisper-1', note: 'Facade audio/transcriptions.' },
      { code: 'stt.conversation.transcribe', label: 'Conversation transcription', model: 'whisper-1', note: 'Facade audio/transcriptions.' },
      { code: 'class.recording.transcribe.v1', label: 'Class recording transcription', model: 'whisper-1', note: 'Gateway route; facade transcribes the attachment.' },
      { code: 'embeddings.generate', label: 'Embeddings', model: 'text-embedding-3-small', note: 'Facade /embeddings: deterministic hash vectors, NOT semantic.' },
      { code: 'writing.exemplar.embed.v1', label: 'Exemplar embeddings', model: 'text-embedding-3-small', note: 'Best-effort refresh via shared embedding service.' },
      { code: 'class.recording.summarize.v1', label: 'Class summary JSON', model: CHATGPT, note: 'response_format json_object; tolerant parser kept.' },
    ],
  },
];

const KNOWN_GROUP_CODES = new Set(GROUPS.flatMap((g) => g.features.map((f) => f.code)));

function riskBadge(risk: Risk) {
  switch (risk) {
    case 'standard':
      return <Badge variant="muted">standard</Badge>;
    case 'latency':
      return <Badge variant="warning">latency-sensitive</Badge>;
    case 'scoring':
      return <Badge variant="danger">scoring-critical</Badge>;
  }
}

/**
 * Full-pipeline model test signal: green (ok) / yellow (degraded, e.g.
 * model routing warning or rate limiting) / red (broken pipeline).
 */
function modelTestSignalVariant(status: AiProviderTestStatus): 'success' | 'warning' | 'danger' {
  switch (status) {
    case 'ok':
      return 'success';
    case 'rate_limited':
      return 'warning';
    case 'auth':
    case 'network':
    case 'unknown':
    default:
      return 'danger';
  }
}

export default function UbagBoardPage() {
  const { isAuthenticated, role } = useAdminAuth();
  const [status, setStatus] = useState<PageStatus>('loading');
  const [error, setError] = useState<string | null>(null);
  const [providers, setProviders] = useState<AiProviderRow[]>([]);
  const [routes, setRoutes] = useState<AiFeatureRouteRow[]>([]);
  const [knownCodes, setKnownCodes] = useState<string[]>([]);
  const [models, setModels] = useState<string[]>(UBAG_MODEL_FALLBACK);
  const [modelDrafts, setModelDrafts] = useState<Record<string, string>>({});
  // Per-part controls: one facade model + one UBAG on/off per group heading.
  // The group model seeds every row without its own draft; the group switch
  // routes (or un-routes) every feature under that heading in one action.
  const [groupModels, setGroupModels] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState<string | null>(null);
  const [toast, setToast] = useState<ToastState>(null);
  const [confirmScoring, setConfirmScoring] = useState<BoardFeature[] | null>(null);
  const [rotatingKey, setRotatingKey] = useState(false);
  const [newPat, setNewPat] = useState('');
  const [testing, setTesting] = useState(false);
  const [activeTab, setActiveTab] = useState('provider');

  // Full-pipeline model test state (right-side dropdown + Test button).
  const [testModel, setTestModel] = useState<string>('');
  const [testingModel, setTestingModel] = useState(false);
  const [modelTestResult, setModelTestResult] = useState<AiProviderModelTestResult | null>(null);

  const ubag = useMemo(() => providers.find((p) => p.code === UBAG_PROVIDER_CODE) ?? null, [providers]);
  const ubagReady = !!ubag && ubag.isActive && ubag.apiKeyHint !== '';

  const routesByCode = useMemo(() => {
    const map = new Map<string, AiFeatureRouteRow>();
    for (const r of routes) {
      if (r.isActive) map.set(r.featureCode, r);
    }
    return map;
  }, [routes]);

  const boardTotals = useMemo(() => {
    const onUbag = (code: string) => routesByCode.get(code)?.providerCode === UBAG_PROVIDER_CODE;
    const features = GROUPS.flatMap((g) => g.features.map((f) => ({ code: f.code, risk: g.risk })));
    return {
      total: features.length,
      routed: features.filter((f) => onUbag(f.code)).length,
      scoring: features.filter((f) => f.risk === 'scoring' && onUbag(f.code)).length,
    };
  }, [routesByCode]);

  const load = useCallback(async () => {
    setStatus('loading');
    setError(null);
    try {
      const [p, r] = await Promise.all([fetchAiProviders(), fetchAiFeatureRoutes()]);
      setProviders(p);
      setRoutes(r.rows);
      setKnownCodes(r.knownFeatureCodes);
      setStatus('success');
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Failed to load UBAG board.');
      setStatus('error');
    }
  }, []);

  useEffect(() => {
    queueMicrotask(() => {
      void load();
    });
  }, [load]);

  const fail = (action: string, e: unknown) => {
    setToast({ variant: 'error', message: `${action} failed: ${(e as Error).message}` });
  };

  const otherCodes = useMemo(
    () => knownCodes.filter((c) => !KNOWN_GROUP_CODES.has(c)).sort(),
    [knownCodes],
  );

  const allUbagModels = useMemo(
    () => ubagReady ? UBAG_MODEL_FALLBACK.filter((m) => models.includes(m)) : [],
    [models, ubagReady],
  );
  const modelOptionsFor = useCallback(
    (_draft: string) => allUbagModels.map((m) => ({ value: m, label: modelLabel(m) })),
    [allUbagModels],
  );
  const facadeTestModelOptions = useMemo(
    () => allUbagModels
      .filter((model) => model !== 'whisper-1' && model !== 'generic_form')
      .map((model) => ({ value: model, label: modelLabel(model) })),
    [allUbagModels],
  );

  // Per-part rollups derived from the live routes: a part reads ON when every
  // feature under its heading is routed to UBAG, OFF when none is, and mixed
  // otherwise. The group switch + model selector write through the same
  // per-feature upserts, so they stay consistent with the row toggles.
  const groupStatus = useCallback(
    (group: BoardGroup) => {
      const routed = group.features.filter((f) => {
        const r = routesByCode.get(f.code);
        return !!r && r.providerCode === UBAG_PROVIDER_CODE;
      }).length;
      if (routed === 0) return 'off' as const;
      if (routed === group.features.length) return 'on' as const;
      return 'mixed' as const;
    },
    [routesByCode],
  );

  const groupModelFor = useCallback(
    (group: BoardGroup) => groupModels[group.id] ?? group.defaultModel,
    [groupModels],
  );

  const applyGroupModel = useCallback(
    async (group: BoardGroup, model: string) => {
      setGroupModels((g) => ({ ...g, [group.id]: model }));
      // Push the part model down to every row: rows already on UBAG are
      // re-routed immediately; rows still on defaults keep it as their draft
      // so the next enable uses this exact model.
      setModelDrafts((d) => {
        const next = { ...d };
        for (const f of group.features) next[f.code] = model;
        return next;
      });
      const routed = group.features.filter((f) => {
        const r = routesByCode.get(f.code);
        return !!r && r.providerCode === UBAG_PROVIDER_CODE;
      });
      if (routed.length === 0) return;
      setBusy(`group-model:${group.id}`);
      try {
        for (const f of routed) {
          await upsertAiFeatureRoute({
            featureCode: f.code,
            providerCode: UBAG_PROVIDER_CODE,
            model: model || null,
            isActive: true,
          });
        }
        setToast({ variant: 'success', message: `${group.title}: model → ${modelLabel(model)} on ${routed.length} routed features.` });
        await load();
      } catch (e) {
        fail(`Set ${group.title} model`, e);
      } finally {
        setBusy(null);
      }
    },
    [routesByCode, load],
  );

  const setGroupUbag = useCallback(
    async (group: BoardGroup, on: boolean) => {
      if (on && group.risk === 'scoring') {
        setConfirmScoring(group.features);
        return;
      }
      setBusy(`group:${group.id}`);
      try {
        if (on) {
          const model = groupModels[group.id] ?? group.defaultModel;
          for (const f of group.features) {
            const chosen = modelDrafts[f.code] ?? model;
            await upsertAiFeatureRoute({
              featureCode: f.code,
              providerCode: UBAG_PROVIDER_CODE,
              model: chosen || null,
              isActive: true,
            });
          }
          setModelDrafts((d) => {
            const next = { ...d };
            for (const f of group.features) {
              if (!(f.code in next)) next[f.code] = model;
            }
            return next;
          });
          setToast({ variant: 'success', message: `${group.title}: UBAG ON — ${group.features.length} features → ${modelLabel(model)}.` });
        } else {
          // OFF mirrors the per-row OFF exactly: only routed features are
          // un-routed, one delete per routed feature under this heading.
          const routed = group.features.filter((f) => routesByCode.has(f.code));
          for (const f of routed) {
            await deleteAiFeatureRoute(f.code);
          }
          setToast({
            variant: 'success',
            message: routed.length > 0
              ? `${group.title}: UBAG OFF — ${routed.length} features back to defaults.`
              : `${group.title} already on defaults.`,
          });
        }
        await load();
      } catch (e) {
        fail(`${on ? 'Enable' : 'Disable'} ${group.title}`, e);
      } finally {
        setBusy(null);
      }
    },
    [groupModels, modelDrafts, routesByCode, load],
  );

  const enableFeature = async (feature: BoardFeature, model?: string) => {
    const group = GROUPS.find((g) => g.features.some((f) => f.code === feature.code));
    const groupFallback = group ? (groupModels[group.id] ?? group.defaultModel) : undefined;
    const chosen = model ?? modelDrafts[feature.code] ?? groupFallback ?? feature.model;
    setBusy(feature.code);
    try {
      await upsertAiFeatureRoute({
        featureCode: feature.code,
        providerCode: UBAG_PROVIDER_CODE,
        model: chosen || null,
        isActive: true,
      });
      setModelDrafts((d) => ({ ...d, [feature.code]: chosen }));
      setToast({ variant: 'success', message: `${feature.code} → UBAG (${modelLabel(chosen)}).` });
      await load();
    } catch (e) {
      fail(`Enable ${feature.code}`, e);
    } finally {
      setBusy(null);
    }
  };

  const disableFeature = async (code: string) => {
    setBusy(code);
    try {
      await deleteAiFeatureRoute(code);
      setToast({ variant: 'success', message: `${code} back to default provider.` });
      await load();
    } catch (e) {
      fail(`Disable ${code}`, e);
    } finally {
      setBusy(null);
    }
  };

  const enableGroup = async (group: BoardGroup) => {
    if (group.risk === 'scoring') {
      setConfirmScoring(group.features);
      return;
    }
    setBusy(`group:${group.id}`);
    try {
      const groupModel = groupModels[group.id] ?? group.defaultModel;
      for (const f of group.features) {
        const chosen = modelDrafts[f.code] ?? groupModel;
        await upsertAiFeatureRoute({
          featureCode: f.code,
          providerCode: UBAG_PROVIDER_CODE,
          model: chosen || null,
          isActive: true,
        });
      }
      setToast({ variant: 'success', message: `${group.title}: ${group.features.length} features → UBAG.` });
      await load();
    } catch (e) {
      fail(`Enable ${group.title}`, e);
    } finally {
      setBusy(null);
    }
  };

  const confirmEnableScoring = async () => {
    if (!confirmScoring) return;
    const features = confirmScoring;
    setConfirmScoring(null);
    setBusy('group:scoring');
    try {
      // Scoring confirm covers both single-row and whole-part enables: the
      // part model (or per-row draft when set) is the model that gets routed.
      const scoringGroup = GROUPS.find((g) => g.risk === 'scoring' && g.features.length === features.length);
      const fallback = scoringGroup ? (groupModels[scoringGroup.id] ?? scoringGroup.defaultModel) : undefined;
      for (const f of features) {
        // Single-row confirm (length 1) still honours that row's own model:
        // only a whole-part confirm falls back to the part model.
        const chosen = features.length === 1
          ? (modelDrafts[f.code] ?? f.model)
          : (modelDrafts[f.code] ?? fallback ?? f.model);
        await upsertAiFeatureRoute({
          featureCode: f.code,
          providerCode: UBAG_PROVIDER_CODE,
          model: chosen || null,
          isActive: true,
        });
      }
      setToast({ variant: 'success', message: `${features.length} scoring features → UBAG. Watch grading quality.` });
      await load();
    } catch (e) {
      fail('Enable scoring features', e);
    } finally {
      setBusy(null);
    }
  };

  const disableGroup = async (group: BoardGroup) => {
    setBusy(`group:${group.id}`);
    try {
      for (const f of group.features) {
        if (routesByCode.has(f.code)) await deleteAiFeatureRoute(f.code);
      }
      setToast({ variant: 'success', message: `${group.title} back to defaults.` });
      await load();
    } catch (e) {
      fail(`Disable ${group.title}`, e);
    } finally {
      setBusy(null);
    }
  };

  const toggleProvider = async () => {
    if (!ubag) return;
    setBusy('provider');
    try {
      await updateAiProvider(ubag.id, { ...ubag, isActive: !ubag.isActive });
      setToast({ variant: 'success', message: ubag.isActive ? 'UBAG provider deactivated — all traffic on defaults.' : 'UBAG provider activated.' });
      await load();
    } catch (e) {
      fail('Toggle UBAG provider', e);
    } finally {
      setBusy(null);
    }
  };

  const runTest = async () => {
    setTesting(true);
    try {
      const result = await testAiProvider(UBAG_PROVIDER_CODE);
      setToast({
        variant: result.status === 'ok' ? 'success' : 'error',
        message: `UBAG test: ${result.status}${result.errorMessage ? ', ' + result.errorMessage : ''} (${result.latencyMs} ms)`,
      });
      await load();
    } catch (e) {
      fail('UBAG test', e);
    } finally {
      setTesting(false);
    }
  };

  // Runs the complete pipeline for the selected facade model: connectivity →
  // auth → model routing → a real chat completion through the UBAG gateway.
  const runModelTest = async () => {
    const model = testModel.trim() || ubag?.defaultModel || 'mock';
    setTestingModel(true);
    setModelTestResult(null);
    try {
      const result = await testAiProviderModel(UBAG_PROVIDER_CODE, model);
      setModelTestResult(result);
      setToast({
        variant: result.status === 'ok' ? 'success' : result.status === 'rate_limited' ? 'error' : 'error',
        message: `Model ${modelLabel(result.model)}: ${result.status}${result.errorMessage ? ', ' + result.errorMessage : ''} (${result.latencyMs} ms)`,
      });
      await load();
    } catch (e) {
      fail(`Test model ${modelLabel(model)}`, e);
    } finally {
      setTestingModel(false);
    }
  };

  const discoverModels = async () => {
    setBusy('models');
    try {
      const result = await discoverAiProviderModels(UBAG_PROVIDER_CODE);
      if (result.models.length > 0) setModels(result.models);
      setToast({ variant: 'success', message: `Discovered ${result.models.length} facade models.` });
    } catch (e) {
      fail('Discover models', e);
    } finally {
      setBusy(null);
    }
  };

  const rotatePat = async () => {
    if (!ubag || newPat.trim().length < 16) {
      setToast({ variant: 'error', message: 'PAT must be at least 16 characters.' });
      return;
    }
    setBusy('pat');
    try {
      await updateAiProvider(ubag.id, { ...ubag, apiKey: newPat.trim() });
      setNewPat('');
      setRotatingKey(false);
      setToast({ variant: 'success', message: 'UBAG PAT rotated.' });
      await load();
    } catch (e) {
      fail('Rotate PAT', e);
    } finally {
      setBusy(null);
    }
  };

  const renderFeatureRow = (feature: BoardFeature, group: BoardGroup) => {
    const route = routesByCode.get(feature.code);
    const onUbag = !!route && route.providerCode === UBAG_PROVIDER_CODE;
    const effective = route ? `${route.providerCode}${route.model ? ` · ${modelLabel(route.model)}` : ''}` : 'default';
    const draft = modelDrafts[feature.code] ?? route?.model ?? groupModels[group.id] ?? group.defaultModel ?? feature.model;
    const isBusy = busy === feature.code;
    return (
      <tr key={feature.code} className="border-t border-admin-border">
        <td className="px-3 py-2">
          <div className="font-medium">{feature.label}</div>
          <div className="text-xs text-muted-foreground font-mono">{feature.code}</div>
          {feature.note && <div className="text-xs text-muted-foreground mt-0.5">{feature.note}</div>}
        </td>
        <td className="px-3 py-2">
          <Badge variant={onUbag ? 'default' : 'muted'}>{effective}</Badge>
        </td>
        <td className="px-3 py-2">
          <Select
            aria-label={`Model for ${feature.code}`}
            value={draft}
            disabled={isBusy}
            options={modelOptionsFor(draft)}
            onChange={(e) => {
              const next = e.target.value;
              setModelDrafts((d) => ({ ...d, [feature.code]: next }));
              if (onUbag) void enableFeature(feature, next);
            }}
          />
        </td>
        <td className="px-3 py-2 text-right">
          {onUbag ? (
            <Button variant="primary" size="sm" aria-pressed="true" disabled={isBusy} onClick={() => void disableFeature(feature.code)}>
              ON
            </Button>
          ) : (
            <Button
              variant="outline"
              size="sm"
              aria-pressed="false"
              disabled={isBusy || !ubagReady}
              title={!ubagReady ? 'Activate the UBAG provider and set its PAT first' : `Route ${feature.code} to UBAG`}
              onClick={() => {
                if (group.risk === 'scoring') setConfirmScoring([feature]);
                else void enableFeature(feature);
              }}
            >
              OFF
            </Button>
          )}
        </td>
      </tr>
    );
  };

  return (
    <AdminTableLayout
      title="UBAG provider board"
      description="Route AI features to UBAG. Changes apply instantly."
    >
      {toast && <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} />}
      <AsyncStateWrapper
        status={status === 'loading' ? 'loading' : status === 'error' ? 'error' : 'success'}
        errorMessage={error ?? undefined}
      >
        {ubag && (
          <KpiStrip className="mb-4">
            <KpiTile
              label="Provider"
              value={ubag.isActive ? 'Active' : 'Inactive'}
              tone={ubag.isActive ? 'success' : 'warning'}
              hint={ubag.apiKeyHint ? `PAT ${ubag.apiKeyHint}` : 'No PAT'}
            />
            <KpiTile label="Features on UBAG" value={`${boardTotals.routed} of ${boardTotals.total}`} hint="routed here" />
            <KpiTile
              label="Scoring on UBAG"
              value={boardTotals.scoring}
              tone={boardTotals.scoring > 0 ? 'warning' : 'default'}
            />
            <KpiTile
              label="Last test"
              value={ubag.lastTestStatus ?? 'Never'}
              tone={
                ubag.lastTestStatus === 'ok'
                  ? 'success'
                  : ubag.lastTestStatus === 'rate_limited'
                    ? 'warning'
                    : ubag.lastTestStatus === 'auth'
                      ? 'danger'
                      : 'default'
              }
            />
          </KpiStrip>
        )}

        <Tabs tabs={UBAG_TABS} activeTab={activeTab} onChange={setActiveTab} ariaLabel="UBAG board sections" className="mb-4" />

        <TabPanel key={activeTab} id={activeTab} activeTab={activeTab}>
          {activeTab !== 'provider' ? null : !ubag ? (
            <EmptyState
              title="UBAG provider not seeded"
              description="Deploy the backend with UbagProviderSeeder and restart the API, then paste the tenant PAT."
            />
          ) : (
            <Card className="mb-4">
              <CardHeader>
                <CardTitle>
                  <span className="inline-flex items-center gap-2">
                    <PlugZap size={16} /> UBAG provider
                  </span>
                </CardTitle>
              </CardHeader>
              <CardContent>
                <div className="grid gap-4 lg:grid-cols-[minmax(0,1fr)_340px]">
                  <div className="min-w-0">
                    <div className="flex flex-wrap items-center gap-2 text-sm">
                      <span className="text-muted-foreground font-mono text-xs">{ubag.baseUrl} · default {ubag.defaultModel}</span>
                    </div>
                    <div className="text-xs text-muted-foreground mt-2">
                      Usage is a character estimate, not metered tokens. Prompts go to platform-owned provider
                      browser sessions (approved).
                    </div>
                    <div className="flex flex-wrap gap-2 mt-3">
                      <Button variant={ubag.isActive ? 'outline' : 'primary'} size="sm" disabled={busy === 'provider'} onClick={() => void toggleProvider()}>
                        {ubag.isActive ? 'Deactivate provider' : 'Activate provider'}
                      </Button>
                      <Button variant="outline" size="sm" disabled={testing || !ubag.apiKeyHint} onClick={() => void runTest()}>
                        {testing ? 'Testing…' : 'Test connection'}
                      </Button>
                      <Button variant="outline" size="sm" disabled={busy === 'models'} onClick={() => void discoverModels()}>
                        Discover models
                      </Button>
                      <Button variant="outline" size="sm" onClick={() => setRotatingKey(true)}>
                        Rotate PAT
                      </Button>
                    </div>
                  </div>

                  {/* Right side — full-pipeline model test: pick a facade model and
                      run a real chat completion through the whole UBAG pipeline. */}
                  <div className="rounded-md border border-border bg-surface p-3 min-w-0">
                    <div className="flex items-center justify-between gap-2">
                      <h3 className="text-sm font-semibold text-navy">Facade model test</h3>
                      <Badge variant={testingModel ? 'warning' : 'muted'}>{testingModel ? 'running' : 'idle'}</Badge>
                    </div>
                    <p className="text-xs text-muted-foreground mt-1">
                      Runs a real chat through the full pipeline.
                    </p>
                    <div className="flex flex-wrap items-center gap-2 mt-3">
                      <div className="min-w-[180px] flex-1">
                        <Select
                          aria-label="UBAG AI provider/model to test"
                          className="w-full"
                          value={testModel}
                          disabled={testingModel || !ubagReady}
                          options={facadeTestModelOptions}
                          onChange={(e) => setTestModel(e.target.value)}
                        />
                      </div>
                      <Button
                        variant="primary"
                        size="sm"
                        disabled={testingModel || !ubagReady}
                        title={!ubagReady ? 'Activate the UBAG provider and set its PAT first' : `Test the full pipeline for ${modelLabel(testModel || ubag?.defaultModel || 'mock')}`}
                        onClick={() => void runModelTest()}
                      >
                        {testingModel ? 'Testing…' : 'Test'}
                      </Button>
                    </div>

                    {modelTestResult && (
                      <div className="mt-3 space-y-2">
                        <div className="flex items-center gap-2 text-sm">
                          <Badge variant={modelTestSignalVariant(modelTestResult.status)}>
                            {modelTestResult.status}
                          </Badge>
                          <span className="font-mono text-xs text-muted-foreground">{modelTestResult.latencyMs} ms</span>
                        </div>
                        {modelTestResult.status === 'rate_limited' && (
                          <p className="text-xs text-amber-800 dark:text-amber-200 break-words">
                            Provider busy or browser job still running — auth + connectivity passed. Retry the test or check the UBAG dashboard job queue.
                          </p>
                        )}
                        {modelTestResult.errorMessage && (
                          <p className="text-xs text-danger-strong break-words">{modelTestResult.errorMessage}</p>
                        )}
                        <ul className="space-y-1">
                          {modelTestResult.steps.map((step) => (
                            <li key={step.step} className="flex items-start gap-2 text-xs">
                              <span className={step.ok ? 'text-success-strong' : step.step === 'model' ? 'text-warning-strong' : step.step === 'provider' ? 'text-warning-strong' : 'text-danger-strong'}>
                                {step.ok ? '●' : step.step === 'model' ? '◐' : '○'}
                              </span>
                              <span className="font-mono font-semibold text-navy">{step.step}</span>
                              <span className="text-muted-foreground break-all min-w-0">{step.detail}</span>
                            </li>
                          ))}
                        </ul>
                      </div>
                    )}
                  </div>
                </div>
              </CardContent>
            </Card>
          )}

          {GROUPS.filter((g) => (TAB_GROUPS[activeTab] ?? []).includes(g.id)).map((group) => (
            <Card key={group.id} className="mb-4">
              <CardHeader>
                <div className="flex items-center gap-1">
                  <CardTitle>
                    <span className="inline-flex items-center gap-2">
                      {group.title} {riskBadge(group.risk)}
                    </span>
                  </CardTitle>
                  <InfoTip label={`About ${group.title}`}>{group.blurb}</InfoTip>
                </div>
                {/* Per-part controls: one UBAG model selector for the whole part
                    plus a single UBAG on/off that applies to everything under
                    this heading. */}
                <div className="flex flex-wrap items-end gap-2 mt-3">
                  <div className="min-w-[220px] max-w-[320px] flex-1">
                    <Select
                      aria-label={`UBAG model for ${group.title}`}
                      value={groupModelFor(group)}
                      disabled={busy === `group:${group.id}` || busy === `group-model:${group.id}` || !ubagReady}
                      title={!ubagReady ? 'Activate the UBAG provider and set its PAT first' : `Model applied to every feature under ${group.title}`}
                      options={modelOptionsFor(groupModelFor(group))}
                      onChange={(e) => void applyGroupModel(group, e.target.value)}
                    />
                  </div>
                  {(() => {
                    const st = groupStatus(group);
                    const on = st === 'on';
                    return on ? (
                      <Button
                        variant="primary"
                        size="sm"
                        aria-pressed="true"
                        aria-label={`UBAG for ${group.title}: on`}
                        disabled={busy === `group:${group.id}`}
                        onClick={() => void setGroupUbag(group, false)}
                      >
                        UBAG ON
                      </Button>
                    ) : (
                      <Button
                        variant="outline"
                        size="sm"
                        aria-pressed="false"
                        aria-label={`UBAG for ${group.title}: off${st === 'mixed' ? ' (mixed)' : ''}`}
                        disabled={busy === `group:${group.id}` || !ubagReady}
                        title={!ubagReady ? 'Activate the UBAG provider and set its PAT first' : `Route everything under ${group.title} to UBAG`}
                        onClick={() => void setGroupUbag(group, true)}
                      >
                        UBAG OFF{st === 'mixed' ? ' *' : ''}
                      </Button>
                    );
                  })()}
                  <Button variant="outline" size="sm" disabled={busy === `group:${group.id}`} onClick={() => void enableGroup(group)}>
                    Enable group
                  </Button>
                  <Button variant="outline" size="sm" disabled={busy === `group:${group.id}`} onClick={() => void disableGroup(group)}>
                    Disable group
                  </Button>
                </div>
              </CardHeader>
              <CardContent className="overflow-x-auto">
                <table className="w-full text-sm">
                  <thead>
                    <tr className="text-left text-muted-foreground">
                      <th className="px-3 py-1 font-medium">Feature</th>
                      <th className="px-3 py-1 font-medium">Effective route</th>
                      <th className="px-3 py-1 font-medium">UBAG model</th>
                      <th className="px-3 py-1 font-medium text-right">UBAG</th>
                    </tr>
                  </thead>
                  <tbody>{group.features.map((f) => renderFeatureRow(f, group))}</tbody>
                </table>
              </CardContent>
            </Card>
          ))}

          {activeTab === 'media' && otherCodes.length > 0 && (
            <Card className="mb-4">
              <CardHeader>
                <div className="flex items-center gap-1">
                  <CardTitle>Other features</CardTitle>
                  <InfoTip label="About other features">
                    Known to the gateway but not classified for UBAG yet. Toggling routes them with the provider default model.
                  </InfoTip>
                </div>
              </CardHeader>
              <CardContent className="overflow-x-auto">
                <table className="w-full text-sm">
                  <tbody>
                    {otherCodes.map((code) => {
                      const route = routesByCode.get(code);
                      const onUbag = !!route && route.providerCode === UBAG_PROVIDER_CODE;
                      return (
                        <tr key={code} className="border-t border-admin-border">
                          <td className="px-3 py-2 font-mono text-xs">{code}</td>
                          <td className="px-3 py-2">
                            <Badge variant={onUbag ? 'default' : 'muted'}>{route ? route.providerCode : 'default'}</Badge>
                          </td>
                          <td className="px-3 py-2 text-right">
                            {onUbag ? (
                              <Button variant="primary" size="sm" aria-pressed="true" disabled={busy === code} onClick={() => void disableFeature(code)}>
                                ON
                              </Button>
                            ) : (
                              <Button
                                variant="outline"
                                size="sm"
                                aria-pressed="false"
                                disabled={busy === code || !ubagReady}
                                onClick={() =>
                                  void enableFeature({ code, label: code, model: ubag?.defaultModel ?? 'mock' })
                                }
                              >
                                OFF
                              </Button>
                            )}
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </CardContent>
            </Card>
          )}
        </TabPanel>
      </AsyncStateWrapper>

      <Modal open={confirmScoring !== null} onClose={() => setConfirmScoring(null)} title="Enable scoring-critical UBAG routing?">
        <p className="text-sm text-muted-foreground">
          This routes score-affecting features to browser models whose grading quality is unverified vs the Anthropic
          baseline. Confirm you have run (or accept the risk of skipping) a parallel-evaluation window.
        </p>
        <div className="flex gap-2 mt-4 justify-end">
          <Button variant="outline" onClick={() => setConfirmScoring(null)}>
            Cancel
          </Button>
          <Button variant="primary" onClick={() => void confirmEnableScoring()}>
            Enable anyway
          </Button>
        </div>
      </Modal>

      <Modal open={rotatingKey} onClose={() => { setRotatingKey(false); setNewPat(''); }} title="Rotate UBAG PAT">
        <p className="text-sm text-muted-foreground">
          Paste the new tenant PAT (issued via UBAG POST /v1/auth/pat for tenant_oet / oet-platform). It is encrypted
          at rest and never displayed again.
        </p>
        <Input
          aria-label="New UBAG PAT"
          type="password"
          value={newPat}
          onChange={(e) => setNewPat(e.target.value)}
          placeholder="ubag_pat_…"
          className="mt-2"
        />
        <div className="flex gap-2 mt-4 justify-end">
          <Button variant="outline" onClick={() => { setRotatingKey(false); setNewPat(''); }}>
            Cancel
          </Button>
          <Button variant="primary" disabled={busy === 'pat'} onClick={() => void rotatePat()}>
            Save PAT
          </Button>
        </div>
      </Modal>
    </AdminTableLayout>
  );
}
