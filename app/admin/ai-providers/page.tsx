'use client';

import { useCallback, useEffect, useState } from 'react';
import Link from 'next/link';
import { Server } from 'lucide-react';
import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { DataTable, type Column } from '@/components/ui/data-table';
import { Input, Select } from '@/components/ui/form-controls';
import { Modal } from '@/components/ui/modal';
import { Toast } from '@/components/ui/alert';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import {
  fetchAiProviders,
  createAiProvider,
  updateAiProvider,
  deactivateAiProvider,
  testAiProvider,
  discoverAiProviderModels,
  isClaudeMaxProvider,
  DISABLE_CLAUDE_MAX_CONFIRMATION,
  type AiProviderRow,
  type AiProviderTestStatus,
} from '@/lib/ai-management-api';
import { AiProviderAccountsModal } from '@/components/domain/ai-provider-accounts-modal';
import { AiProviderCapabilityPanel } from '@/components/domain/ai-provider-capability-panel';
import { AiProviderPromptCacheModal } from '@/components/domain/ai-provider-prompt-cache-modal';
import { EmbeddingUsagePanel } from '@/components/admin/ai/embedding-usage-panel';
type PageStatus = 'loading' | 'success' | 'error';
type ToastState = { variant: 'success' | 'error'; message: string } | null;

function testStatusVariant(status: AiProviderTestStatus): 'success' | 'danger' | 'warning' | 'muted' {
  switch (status) {
    case 'ok':
      return 'success';
    case 'auth':
      return 'danger';
    case 'rate_limited':
      return 'warning';
    case 'network':
    case 'unknown':
    default:
      return 'muted';
  }
}

const PRESETS: Record<string, Partial<AiProviderRow & { apiKey?: string }>> = {
  openai: {
    code: 'openai',
    name: 'OpenAI Platform',
    dialect: 'OpenAiCompatible',
    baseUrl: 'https://api.openai.com/v1',
    defaultModel: 'gpt-4o',
    pricePer1kPromptTokens: 0.0025,
    pricePer1kCompletionTokens: 0.01,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 10,
    isActive: true,
  },
  anthropic: {
    code: 'anthropic',
    name: 'Anthropic',
    dialect: 'Anthropic',
    // BaseUrl includes /v1 — the runtime AnthropicProvider and the connection
    // tester both normalize, but seeding /v1 keeps the row canonical.
    baseUrl: 'https://api.anthropic.com/v1',
    // Default contextual-understanding model across the app (admin can still
    // override per feature in AI > Routing).
    defaultModel: 'claude-sonnet-5',
    pricePer1kPromptTokens: 0.003,
    pricePer1kCompletionTokens: 0.015,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 20,
    isActive: true,
  },
  'mistral-ocr': {
    code: 'mistral-ocr',
    name: 'Mistral OCR',
    dialect: 'OpenAiCompatible',
    category: 'Ocr',
    // Canonical OCR provider — used everywhere OCR is needed (Listening Part A
    // extraction + scanned-PDF fallback for all content/question-bank imports).
    baseUrl: 'https://api.mistral.ai',
    defaultModel: 'mistral-ocr-latest',
    pricePer1kPromptTokens: 0,
    pricePer1kCompletionTokens: 0,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 25,
    isActive: true,
  },
  'whisper-asr': {
    code: 'whisper-asr',
    name: 'Whisper (Speech-to-Text)',
    dialect: 'WhisperAsr',
    category: 'Asr',
    // Canonical STT provider — one key here covers Speaking, Pronunciation,
    // and Conversation transcription. Default OpenAI Whisper endpoint; any
    // OpenAI-compatible transcription host (Groq, Together…) works too.
    baseUrl: 'https://api.openai.com/v1',
    defaultModel: 'whisper-1',
    pricePer1kPromptTokens: 0,
    pricePer1kCompletionTokens: 0,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 27,
    isActive: true,
  },
  google: {
    code: 'google',
    name: 'Google Gemini (OpenAI compat)',
    dialect: 'OpenAiCompatible',
    baseUrl: 'https://generativelanguage.googleapis.com/v1beta/openai',
    defaultModel: 'gemini-2.0-flash',
    pricePer1kPromptTokens: 0.00035,
    pricePer1kCompletionTokens: 0.0014,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 30,
    isActive: true,
  },
  'nvidia-nim': {
    code: 'nvidia-nim',
    name: 'NVIDIA NIM',
    dialect: 'OpenAiCompatible',
    baseUrl: 'https://integrate.api.nvidia.com/v1',
    defaultModel: 'minimaxai/minimax-m2.7',
    pricePer1kPromptTokens: 0,
    pricePer1kCompletionTokens: 0,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 40,
    isActive: true,
  },
  groq: {
    code: 'groq',
    name: 'Groq',
    dialect: 'OpenAiCompatible',
    baseUrl: 'https://api.groq.com/openai/v1',
    defaultModel: 'llama-3.3-70b-versatile',
    pricePer1kPromptTokens: 0.00059,
    pricePer1kCompletionTokens: 0.00079,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 50,
    isActive: true,
  },
  deepseek: {
    code: 'deepseek',
    name: 'DeepSeek',
    dialect: 'OpenAiCompatible',
    baseUrl: 'https://api.deepseek.com/v1',
    defaultModel: 'deepseek-chat',
    pricePer1kPromptTokens: 0.00027,
    pricePer1kCompletionTokens: 0.0011,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 60,
    isActive: true,
  },
  together: {
    code: 'together',
    name: 'Together AI',
    dialect: 'OpenAiCompatible',
    baseUrl: 'https://api.together.xyz/v1',
    defaultModel: 'meta-llama/Llama-3.3-70B-Instruct-Turbo',
    pricePer1kPromptTokens: 0.00088,
    pricePer1kCompletionTokens: 0.00088,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 70,
    isActive: true,
  },
  openrouter: {
    code: 'openrouter',
    name: 'OpenRouter',
    dialect: 'OpenAiCompatible',
    baseUrl: 'https://openrouter.ai/api/v1',
    defaultModel: 'openai/gpt-4o',
    pricePer1kPromptTokens: 0,
    pricePer1kCompletionTokens: 0,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 80,
    isActive: true,
  },
  azure: {
    code: 'azure-openai',
    name: 'Azure OpenAI',
    dialect: 'OpenAiCompatible',
    baseUrl: 'https://{your-resource}.openai.azure.com/openai/deployments/{deployment-id}/chat/completions?api-version=2024-08-01-preview',
    defaultModel: 'gpt-4o',
    pricePer1kPromptTokens: 0.005,
    pricePer1kCompletionTokens: 0.015,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 90,
    isActive: true,
  },
  'cloudflare-workers-ai': {
    code: 'cloudflare-workers-ai',
    name: 'Cloudflare Workers AI (native)',
    dialect: 'Cloudflare',
    // Replace {ACCOUNT_ID} with your Cloudflare account id. The path stops
    // at /ai — the provider appends /run/{model} per call.
    baseUrl: 'https://api.cloudflare.com/client/v4/accounts/{ACCOUNT_ID}/ai',
    defaultModel: '@cf/meta/llama-3.1-8b-instruct',
    // Workers AI pricing (Apr 2025): $0.011 / 1k input tokens, $0.011 / 1k
    // output tokens for Llama 3.1 8B; varies per model. Free tier: 10k
    // neurons/day. Adjust per the model you set as default.
    pricePer1kPromptTokens: 0.011,
    pricePer1kCompletionTokens: 0.011,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 100,
    isActive: true,
  },
  'cloudflare-openai-compat': {
    code: 'cloudflare-openai-compat',
    name: 'Cloudflare Workers AI (OpenAI compat)',
    dialect: 'OpenAiCompatible',
    // OpenAI-compatible endpoint — works through the existing registry
    // dispatch path. Use the native preset above for full CF feature access.
    baseUrl: 'https://api.cloudflare.com/client/v4/accounts/{ACCOUNT_ID}/ai/v1',
    defaultModel: '@cf/meta/llama-3.1-8b-instruct',
    pricePer1kPromptTokens: 0.011,
    pricePer1kCompletionTokens: 0.011,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 110,
    isActive: true,
  },
  'github-copilot': {
    code: 'copilot',
    name: 'GitHub Copilot / Models',
    dialect: 'Copilot',
    // GitHub Models inference endpoint. Org-attributed billing and a higher
    // rate-limit tier are available via the org variant —
    // https://models.github.ai/orgs/{ORG_LOGIN}/inference — paste the URL
    // here when an org is configured.
    baseUrl: 'https://models.github.ai/inference',
    // Model ids use the {publisher}/{model} form on GitHub Models. The
    // mini default keeps cost low for non-scoring text features. Override
    // per-feature in AI > Routing when needed.
    defaultModel: 'openai/gpt-4o-mini',
    // GitHub Models pricing (May 2026, USD per 1k tokens) for the default
    // model. Update if you change DefaultModel — pricing is read at usage
    // recording time for cost estimates.
    pricePer1kPromptTokens: 0.00015,
    pricePer1kCompletionTokens: 0.0006,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 120,
    // Default to inactive — admin must paste a GitHub PAT (scope:
    // models:read) and verify before flipping live.
    isActive: false,
  },
  'elevenlabs-stt': {
    code: 'elevenlabs-stt',
    name: 'ElevenLabs Scribe Realtime STT',
    dialect: 'ElevenLabsStt',
    category: 'Asr',
    baseUrl: 'https://api.elevenlabs.io/v1',
    defaultModel: 'scribe_v2_realtime',
    pricePer1kPromptTokens: 0,
    pricePer1kCompletionTokens: 0,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 130,
    isActive: false,
  },
  // Voice rows below mirror AiVoiceProviderSeeder / CoreAiProviderSeeder (codes, dialects, categories, URLs,
  // models). They register INACTIVE and keyless, and Register sends auto-selection OFF (a preset never turns
  // it on). Replace {REGION} with the Azure Speech region (for example uksouth).
  'elevenlabs-tts': {
    code: 'elevenlabs-tts',
    name: 'ElevenLabs (TTS)',
    dialect: 'ElevenLabsTts',
    category: 'Tts',
    baseUrl: 'https://api.elevenlabs.io/v1',
    defaultModel: 'eleven_multilingual_v2',
    pricePer1kPromptTokens: 0,
    pricePer1kCompletionTokens: 0,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 0,
    isActive: false,
  },
  'azure-asr': {
    code: 'azure-asr',
    name: 'Azure Speech (ASR)',
    dialect: 'AzureAsr',
    category: 'Asr',
    baseUrl: 'https://{REGION}.stt.speech.microsoft.com',
    // The model field carries the locale for Azure rows.
    defaultModel: 'en-GB',
    pricePer1kPromptTokens: 0,
    pricePer1kCompletionTokens: 0,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 0,
    isActive: false,
  },
  'azure-phoneme': {
    code: 'azure-phoneme',
    name: 'Azure Pronunciation Assessment',
    dialect: 'AzurePhoneme',
    category: 'Phoneme',
    baseUrl: 'https://{REGION}.api.cognitive.microsoft.com',
    defaultModel: 'en-GB',
    pricePer1kPromptTokens: 0,
    pricePer1kCompletionTokens: 0,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 0,
    isActive: false,
  },
  'gemini-pronunciation-audio': {
    code: 'gemini-pronunciation-audio',
    name: 'Gemini Native Audio Pronunciation',
    dialect: 'GeminiNative',
    category: 'Phoneme',
    baseUrl: 'https://generativelanguage.googleapis.com/v1beta',
    defaultModel: 'gemini-3.5-flash',
    pricePer1kPromptTokens: 0,
    pricePer1kCompletionTokens: 0,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 1,
    isActive: false,
  },
  'openai-audio': {
    code: 'openai-audio',
    name: 'OpenAI audio (Speaking acoustic judge)',
    dialect: 'OpenAiCompatible',
    category: 'Asr',
    baseUrl: 'https://api.openai.com/v1',
    defaultModel: 'gpt-audio-1.5',
    // Blended text+audio list prices per 1k tokens, as seeded.
    pricePer1kPromptTokens: 0.01,
    pricePer1kCompletionTokens: 0.01,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 95,
    isActive: false,
  },
  ubag: {
    code: 'ubag',
    name: 'UBAG (browser AI providers)',
    dialect: 'OpenAiCompatible',
    // UBAG OpenAI facade over the private compose network. The registry
    // appends /chat/completions per call; the admin "Test connection" probe
    // runs a fast mock job because DefaultModel is mock — per-feature Model
    // overrides carry the real browser targets (see AI > Routing > UBAG).
    // Requires OET_INTERNAL_AI_HOSTS to list ubag-vps-gateway-1 on oet-api,
    // otherwise the SSRF guard rejects this URL.
    baseUrl: 'http://ubag-vps-gateway-1:8080/v1/openai',
    defaultModel: 'mock',
    // Browser-session cost model (no per-token billing): usage figures are
    // character-based estimates from the facade.
    pricePer1kPromptTokens: 0,
    pricePer1kCompletionTokens: 0,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 70,
    // Default to inactive — admin must paste the tenant PAT and verify
    // before flipping live (or set UBAG_OET_PAT so the seeder keys the row).
    isActive: false,
  },
  'typesafe-jev': {
    // Code must stay `typesafe-jev` (TypeSafeOptions.ProviderCode): the backend
    // reads the key from this row by that code. The startup seeder already
    // creates it keyless + inactive, so normally you Edit that row instead.
    code: 'typesafe-jev',
    name: 'TypeSafe Jev (typed judgments)',
    dialect: 'TypeSafeJev',
    category: 'Judgment',
    baseUrl: 'https://api.typesafe.ai',
    // Pinned model (TypeSafeOptions.Model is the runtime pin; this is display only).
    defaultModel: 'jev-1.13.0',
    pricePer1kPromptTokens: 0,
    pricePer1kCompletionTokens: 0,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 28,
    // Default to inactive — paste the key here (never in files), Save, run
    // "Test" (GET /v1/models) and only then tick Active.
    isActive: false,
  },
  'opencode-zen': {
    // Both OpenCode presets share the code `opencode` (OpenCodeProviderDefaults.ProviderCode):
    // the code is unique, so there is one row and the preset only picks which endpoint it
    // targets. Zen = pay-as-you-go credits. Reasoning effort is not copied by applyPreset;
    // the seeded row carries `low`, otherwise set it in the form (see the hint below).
    code: 'opencode',
    name: 'Direct OpenCode gateway',
    dialect: 'OpenAiCompatible',
    category: 'TextChat',
    baseUrl: 'https://opencode.ai/zen/v1',
    defaultModel: 'glm-5.3-flash',
    // Documented glm-5.3-flash rates: $0.15 in / $0.50 out per 1M tokens.
    pricePer1kPromptTokens: 0.00015,
    pricePer1kCompletionTokens: 0.0005,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 900,
    // Default to inactive — the OpenCode terms / TV-029 gate must clear first.
    isActive: false,
  },
  'opencode-go': {
    // Go = subscription. Same code and key shape as Zen; only the endpoint (entitlement) differs.
    code: 'opencode',
    name: 'Direct OpenCode gateway',
    dialect: 'OpenAiCompatible',
    category: 'TextChat',
    baseUrl: 'https://opencode.ai/zen/go/v1',
    defaultModel: 'glm-5.3-flash',
    pricePer1kPromptTokens: 0.00015,
    pricePer1kCompletionTokens: 0.0005,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    failoverPriority: 900,
    isActive: false,
  },
  'z-ai': {
    // Z.AI / GLM international platform (owner directive 2026-10-09). Mirrors ZaiProviderDefaults.cs.
    // Key shape is {32-hex}.{16-char}; the China platform (open.bigmodel.cn) is a DIFFERENT account
    // with a different balance, so this preset targets the international endpoint deliberately.
    code: 'z-ai',
    name: 'Z.AI (GLM)',
    dialect: 'OpenAiCompatible',
    category: 'TextChat',
    baseUrl: 'https://api.z.ai/api/paas/v4',
    // Multimodal: the assistant sends image + document attachments and several call sites emit
    // strict JSON, so the Flash line rather than the text-only flagship.
    defaultModel: 'glm-5.3-flash',
    // Published Z.AI rates per 1K ($0.15 in / $0.50 out per 1M). The old env-seeded values of
    // 0.015 / 0.075 were $15 / $75 per 1M — 100x too high.
    pricePer1kPromptTokens: 0.00015,
    pricePer1kCompletionTokens: 0.0005,
    retryCount: 2,
    circuitBreakerThreshold: 5,
    circuitBreakerWindowSeconds: 30,
    // Behind anthropic (20) so Z.AI does not silently take over unrouted features.
    failoverPriority: 100,
    // Inactive and not auto-selectable until you paste the key, run Test, and probe capabilities.
    isActive: false,
    reasoningEffort: 'low',
  },
};

export default function AiProvidersPage() {
  const { isAuthenticated, role } = useAdminAuth();
  const [status, setStatus] = useState<PageStatus>('loading');
  const [rows, setRows] = useState<AiProviderRow[]>([]);
  const [editing, setEditing] = useState<(AiProviderRow & { apiKey?: string }) | null>(null);
  const [creating, setCreating] = useState(false);
  const [toast, setToast] = useState<ToastState>(null);
  const [accountsFor, setAccountsFor] = useState<AiProviderRow | null>(null);
  const [cacheProbeFor, setCacheProbeFor] = useState<AiProviderRow | null>(null);
  const [testingCode, setTestingCode] = useState<string | null>(null);
  const [categoryFilter, setCategoryFilter] = useState<AiProviderRow['category'] | 'All'>('All');
  const [discoveringModels, setDiscoveringModels] = useState(false);
  const [discoveredModels, setDiscoveredModels] = useState<string[] | null>(null);
  // Claude Max safety: turning a Max row OFF needs the same typed phrase as the Pipelines page.
  const [maxConfirm, setMaxConfirm] = useState<{ id: string; code: string } | null>(null);
  const [maxPhrase, setMaxPhrase] = useState('');
  const maxPhraseOk = maxPhrase.trim() === DISABLE_CLAUDE_MAX_CONFIRMATION;

  const load = useCallback(async () => {
    try { setRows(await fetchAiProviders()); setStatus('success'); } catch { setStatus('error'); }
  }, []);

  useEffect(() => { queueMicrotask(() => { void load(); }); }, [load]);

  const save = async () => {
    if (!editing) return;
    try {
      const payload = { ...editing } as Record<string, unknown>;
      if (creating) await createAiProvider(payload);
      else await updateAiProvider(editing.id, payload);
      setToast({ variant: 'success', message: creating ? 'Provider registered.' : 'Provider updated.' });
      setEditing(null); setCreating(false); setDiscoveredModels(null); setMaxPhrase(''); await load();
    } catch (e) {
      // aiApi throws "HTTP <status>" and keeps the server's reason on `detail`; show the reason.
      const reason = (e as { detail?: { message?: string } }).detail?.message;
      setToast({ variant: 'error', message: `Save failed: ${reason ?? (e as Error).message}` });
    }
  };

  const deactivate = async (id: string) => {
    try { await deactivateAiProvider(id); setToast({ variant: 'success', message: 'Provider deactivated.' }); await load(); }
    catch (e) { setToast({ variant: 'error', message: `Failed: ${(e as Error).message}` }); }
  };

  const runTest = async (code: string, deep = false) => {
    setTestingCode(code);
    try {
      const result = await testAiProvider(code, deep);
      setToast({
        variant: result.status === 'ok' ? 'success' : 'error',
        message: `Test ${code}${deep ? ' (deep)' : ''}: ${result.status}${result.errorMessage ? ', ' + result.errorMessage : ''} (${result.latencyMs} ms)`,
      });
      await load();
    } catch (e) {
      setToast({ variant: 'error', message: `Test failed: ${(e as Error).message}` });
    } finally {
      setTestingCode(null);
    }
  };

  // "Discover models" button on the edit modal — calls the provider's
  // OpenAI-compatible GET /models endpoint via the admin backend. The
  // provider row must already be saved (so the encrypted API key exists)
  // before the button is enabled.
  const discoverModels = async () => {
    if (!editing || !editing.code || creating) return;
    setDiscoveringModels(true);
    try {
      const result = await discoverAiProviderModels(editing.code);
      const models = result.models ?? [];
      setDiscoveredModels(models);
      if (models.length === 0) {
        setToast({ variant: 'error', message: 'Provider returned no models.' });
        return;
      }
      setEditing((prev) => {
        if (!prev) return prev;
        const nextDefault = prev.defaultModel && models.includes(prev.defaultModel)
          ? prev.defaultModel
          : models[0];
        // Do NOT auto-fill `allowedModelsCsv` from the full discovered list —
        // some providers (e.g. DigitalOcean Serverless) expose 60+ models and
        // the joined CSV can overflow the column. The admin should pick a
        // subset manually if they want allow-listing; empty = allow all.
        return { ...prev, defaultModel: nextDefault };
      });
      setToast({ variant: 'success', message: `Discovered ${models.length} model(s).` });
    } catch {
      setToast({ variant: 'error', message: 'Could not discover models from the provider.' });
    } finally {
      setDiscoveringModels(false);
    }
  };

  // Auto-discover models when entering the edit modal for an OpenAI-compatible provider.
  useEffect(() => {
    if (editing && !creating && editing.dialect === 'OpenAiCompatible' && editing.baseUrl) {
      void discoverModels();
    }
  }, [editing?.code]);

  const applyPreset = (key: string) => {
    const preset = PRESETS[key];
    if (!preset) return;
    setEditing((prev) =>
      prev
        ? {
            ...prev,
            code: preset.code ?? prev.code,
            name: preset.name ?? prev.name,
            dialect: (preset.dialect as AiProviderRow['dialect']) ?? prev.dialect,
            category: (preset.category as AiProviderRow['category']) ?? prev.category,
            baseUrl: preset.baseUrl ?? prev.baseUrl,
            defaultModel: preset.defaultModel ?? prev.defaultModel,
            pricePer1kPromptTokens: preset.pricePer1kPromptTokens ?? prev.pricePer1kPromptTokens,
            pricePer1kCompletionTokens: preset.pricePer1kCompletionTokens ?? prev.pricePer1kCompletionTokens,
            retryCount: preset.retryCount ?? prev.retryCount,
            circuitBreakerThreshold: preset.circuitBreakerThreshold ?? prev.circuitBreakerThreshold,
            circuitBreakerWindowSeconds: preset.circuitBreakerWindowSeconds ?? prev.circuitBreakerWindowSeconds,
            failoverPriority: preset.failoverPriority ?? prev.failoverPriority,
            isActive: preset.isActive ?? prev.isActive,
          }
        : null,
    );
  };

  const columns: Column<AiProviderRow>[] = [
    {
      // Dialect, base URL and prices are in the Edit form (the row detail).
      key: 'name', header: 'Provider', render: (p) => (
        <div className="min-w-0">
          <div className="font-medium">{p.code === 'opencode' ? 'Direct OpenCode gateway' : p.name}</div>
          <div className="font-mono text-xs text-admin-fg-muted">{p.code}</div>
        </div>
      ),
    },
    {
      key: 'cat', header: 'Category', render: (p) => (
        <div className="flex flex-col items-start gap-1">
          <Badge variant={p.category === 'TextChat' ? 'info' : 'success'}>{p.category}</Badge>
          <span className="text-3xs text-admin-fg-muted">{p.dialect}</span>
        </div>
      ),
    },
    { key: 'k', header: 'Key', render: (p) => p.apiKeyHint ? <span className="font-mono text-xs">{p.apiKeyHint}</span> : <span className="text-xs text-admin-fg-muted">None</span> },
    {
      key: 'a', header: 'Active', render: (p) => (
        <div className="flex flex-col items-start gap-1">
          <Badge variant={p.isActive ? 'success' : 'muted'}>{p.isActive ? 'Yes' : 'No'}</Badge>
          <span className="text-3xs text-admin-fg-muted">Priority {p.failoverPriority}</span>
        </div>
      ),
    },
    {
      key: 'last', header: 'Last test', render: (p) => p.lastTestStatus
        ? (
          <div className="flex flex-col gap-1">
            <Badge variant={testStatusVariant(p.lastTestStatus)}>{p.lastTestStatus}</Badge>
            {p.lastTestedAt && <span className="text-3xs text-admin-fg-muted">{new Date(p.lastTestedAt).toLocaleString()}</span>}
          </div>
        )
        : <span className="text-xs text-admin-fg-muted">Never</span>,
    },
    {
      key: 'acts', header: 'Actions', render: (p) => (
        <div className="flex flex-wrap gap-2">
          <Button variant="ghost" size="sm" onClick={() => { setEditing({ ...p, name: p.code === 'opencode' ? 'Direct OpenCode gateway' : p.name, apiKey: '' }); setCreating(false); }}>Edit</Button>
          <Button variant="ghost" size="sm" onClick={() => setAccountsFor(p)}>Accounts</Button>
          <Button variant="ghost" size="sm" disabled={testingCode === p.code} onClick={() => void runTest(p.code)}>
            {testingCode === p.code ? 'Testing…' : 'Test'}
          </Button>
          {p.category === 'TextChat' && p.apiKeyHint && !/^(claude-max|codex-chatgpt)/.test(p.apiKeyHint)
            && ['OpenAiCompatible', 'Anthropic', 'Copilot', 'GeminiNative'].includes(p.dialect) && (
            <Button
              variant="ghost"
              size="sm"
              title="Sends one fixed prompt twice and reports whether this provider says it cached it (a few cents)"
              onClick={() => setCacheProbeFor(p)}
            >
              Test prompt cache
            </Button>
          )}
          {(p.category === 'Ocr' || p.category === 'PdfExtraction') && (
            <Button
              variant="ghost"
              size="sm"
              disabled={testingCode === p.code}
              title="Runs a real OCR pass on a tiny embedded PDF (costs ~1 page)"
              onClick={() => void runTest(p.code, true)}
            >
              Deep test
            </Button>
          )}
          {p.isActive && (
            <Button
              variant="ghost"
              size="sm"
              onClick={() => (isClaudeMaxProvider(p.code) ? setMaxConfirm({ id: p.id, code: p.code }) : void deactivate(p.id))}
            >
              Deactivate
            </Button>
          )}
        </div>
      ),
    },
  ];

  // Editing a Claude Max row that is active on the server and now unticked = switching Max off.
  const turningMaxOff = !!editing && !creating && isClaudeMaxProvider(editing.code) && !editing.isActive
    && !!rows.find((r) => r.id === editing.id)?.isActive;

  if (!isAuthenticated || role !== 'admin') {
    return (
      <div className="mx-auto max-w-3xl py-12">
        <EmptyState illustration={<Server className="w-8 h-8" />} title="Admin access required" description="Sign in with an admin account to view this page." />
      </div>
    );
  }

  const activeCount = rows.filter((r) => r.isActive).length;
  const keyedCount = rows.filter((r) => !!r.apiKeyHint).length;
  const failingCount = rows.filter((r) => r.lastTestStatus && r.lastTestStatus !== 'ok').length;
  const untestedCount = rows.filter((r) => r.isActive && !r.lastTestStatus).length;

  const registerButton = (
    <Button key="register-provider" variant="primary" onClick={() => {
      setCreating(true);
      setEditing({
        id: '', code: '', name: '', dialect: 'OpenAiCompatible', category: 'TextChat',
        baseUrl: '', apiKeyHint: '', defaultModel: '', allowedModelsCsv: '',
        pricePer1kPromptTokens: 0, pricePer1kCompletionTokens: 0,
        retryCount: 2, circuitBreakerThreshold: 5, circuitBreakerWindowSeconds: 30,
        failoverPriority: 100, isActive: true,
        // A newly registered provider is never a candidate for implicit selection until an
        // admin explicitly opens it and turns this on, so adding a vendor cannot silently
        // change who answers an existing feature.
        participatesInAutoSelection: false,
        lastTestedAt: null, lastTestStatus: null, lastTestError: null,
        createdAt: '', updatedAt: '', apiKey: '',
      });
    }}>
      + Register provider
    </Button>
  );

  return (
    <>
      {toast && <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} />}
      <AdminTableLayout
        title="AI Providers"
        description="Register providers and manage their keys, models and prices."
        actions={[
          <Button key="routing" asChild variant="outline" size="sm">
            <Link href="/admin/ai/routing">Routing</Link>
          </Button>,
          registerButton,
        ]}
        breadcrumbs={[
          { label: 'Admin', href: '/admin' },
          { label: 'AI Providers' },
        ]}
        banner={
          <div className="space-y-4">
            {status === 'success' && (
              <div className="grid grid-cols-2 gap-4 lg:grid-cols-4">
                <KpiTile label="Active" value={`${activeCount} of ${rows.length}`} tone={activeCount > 0 ? 'success' : 'default'} size="sm" />
                <KpiTile label="With a key" value={keyedCount} tone="info" size="sm" />
                <KpiTile label="Failing test" value={failingCount} tone={failingCount > 0 ? 'danger' : 'success'} size="sm" hint="Last test not OK" />
                <KpiTile label="Active, untested" value={untestedCount} tone={untestedCount > 0 ? 'warning' : 'success'} size="sm" />
              </div>
            )}
            <div className="flex flex-wrap items-center gap-2">
              <span className="text-xs text-admin-fg-muted">Category:</span>
              {(['All', 'TextChat', 'Tts', 'Asr', 'Phoneme', 'Ocr', 'PdfExtraction', 'Judgment'] as const).map((cat) => (
                <Button
                  key={cat}
                  variant={categoryFilter === cat ? 'primary' : 'outline'}
                  size="sm"
                  onClick={() => setCategoryFilter(cat)}
                >
                  {cat}
                </Button>
              ))}
            </div>
          </div>
        }
        footer={
          // Auto-selection, per-feature routes and tool grants moved to AI > Routing (one home for "who serves what").
          <div className="space-y-6">
            <AiProviderCapabilityPanel />
            <EmbeddingUsagePanel />
          </div>
        }
      >
        <AsyncStateWrapper status={status}>
          <Card>
            <CardHeader>
              <CardTitle>Providers</CardTitle>
            </CardHeader>
            <CardContent className="pt-0">
              <DataTable
                data={categoryFilter === 'All' ? rows : rows.filter((r) => r.category === categoryFilter)}
                columns={columns}
                keyExtractor={(p) => p.id || p.code}
              />
            </CardContent>
          </Card>
        </AsyncStateWrapper>
      </AdminTableLayout>

      {editing && (
        <Modal open={true} onClose={() => { setEditing(null); setCreating(false); setMaxPhrase(''); }} title={creating ? 'Register provider' : `Edit ${editing.code}`}>
          <div className="space-y-4">
            {creating && (
              <div className="flex flex-wrap gap-2">
                <span className="text-sm text-admin-fg-muted mr-1">Preset:</span>
                {Object.entries(PRESETS).map(([key, preset]) => (
                  <Button key={key} variant="outline" size="sm" onClick={() => applyPreset(key)} title={preset.name}>
                    {preset.name}{key === 'opencode-go' ? ' · Go' : key === 'opencode-zen' ? ' · Zen' : ''}
                  </Button>
                ))}
              </div>
            )}
            <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
              <Input label="Code" value={editing.code} onChange={(e) => setEditing({ ...editing, code: e.target.value })} />
              <Input label="Name" value={editing.name} onChange={(e) => setEditing({ ...editing, name: e.target.value })} />
              <Select label="Dialect" value={editing.dialect}
                onChange={(e) => setEditing({ ...editing, dialect: e.target.value as AiProviderRow['dialect'] })}
                options={[
                  { value: 'OpenAiCompatible', label: 'OpenAI-compatible' },
                  { value: 'Anthropic', label: 'Anthropic (native)' },
                  { value: 'Cloudflare', label: 'Cloudflare Workers AI (native)' },
                  { value: 'Copilot', label: 'GitHub Copilot / Models' },
                  { value: 'GeminiNative', label: 'Google Gemini (native)' },
                  { value: 'AzureTts', label: 'Azure Speech: TTS' },
                  { value: 'ElevenLabsTts', label: 'ElevenLabs: TTS' },
                  { value: 'AzureAsr', label: 'Azure Speech: ASR' },
                  { value: 'WhisperAsr', label: 'Whisper: ASR' },
                  { value: 'AzurePhoneme', label: 'Azure Pronunciation Assessment' },
                  { value: 'ElevenLabsStt', label: 'ElevenLabs Scribe: realtime STT' },
                  { value: 'TypeSafeJev', label: 'TypeSafe Jev (typed judgments, not chat)' },
                  { value: 'Mock', label: 'Mock (dev only)' },
                ]} />
              <Select label="Category" value={editing.category}
                onChange={(e) => setEditing({ ...editing, category: e.target.value as AiProviderRow['category'] })}
                options={[
                  { value: 'TextChat', label: 'Text chat' },
                  { value: 'Tts', label: 'Text-to-speech' },
                  { value: 'Asr', label: 'Speech-to-text (ASR)' },
                  { value: 'Phoneme', label: 'Phoneme scoring' },
                  { value: 'Ocr', label: 'OCR (image / scanned PDF)' },
                  { value: 'PdfExtraction', label: 'PDF extraction (tables / forms / native text)' },
                  { value: 'Judgment', label: 'Typed judgment (TypeSafe Jev)' },
                ]} />
              <Input label="Base URL" value={editing.baseUrl} onChange={(e) => setEditing({ ...editing, baseUrl: e.target.value })} />
              <Input label={creating ? 'API key' : 'API key (leave blank to keep)'} type="password" value={editing.apiKey ?? ''} onChange={(e) => setEditing({ ...editing, apiKey: e.target.value })} />
              <div>
                {discoveredModels && discoveredModels.length > 0 ? (
                  <Select
                    label="Default model"
                    value={editing.defaultModel}
                    onChange={(e) => setEditing({ ...editing, defaultModel: e.target.value })}
                    options={discoveredModels.map((m) => ({ value: m, label: m }))}
                  />
                ) : (
                  <Input label="Default model" value={editing.defaultModel} onChange={(e) => setEditing({ ...editing, defaultModel: e.target.value })} />
                )}
                <div className="mt-2 flex items-center gap-2">
                  <Button
                    variant="ghost"
                    onClick={() => void discoverModels()}
                    disabled={creating || !editing.code || discoveringModels || editing.category === 'Judgment'}
                  >
                    {discoveringModels ? 'Discovering…' : 'Discover models'}
                  </Button>
                  {creating && (
                    <span className="text-xs text-admin-fg-muted">Save first to enable discovery.</span>
                  )}
                  {discoveredModels && discoveredModels.length === 0 && !discoveringModels && (
                    <span className="text-xs text-admin-fg-muted">No models returned.</span>
                  )}
                </div>
              </div>
              <Select label="Reasoning effort" value={editing.reasoningEffort ?? ''}
                onChange={(e) => setEditing({ ...editing, reasoningEffort: e.target.value || null })}
                hint="OpenAI/Anthropic-style levels. For Z.AI and other vendors with their own ladder, set it in the capability probe below (it offers only what the endpoint accepted)."
                options={[
                  { value: '', label: 'Inherit env default (AI__ReasoningEffort)' },
                  { value: 'low', label: 'low' },
                  { value: 'medium', label: 'medium' },
                  { value: 'high', label: 'high' },
                ]} />
              <Input label="Prompt price / 1k (USD)" type="number" step="0.0001" value={editing.pricePer1kPromptTokens} onChange={(e) => setEditing({ ...editing, pricePer1kPromptTokens: Number(e.target.value) })} />
              <Input label="Completion price / 1k (USD)" type="number" step="0.0001" value={editing.pricePer1kCompletionTokens} onChange={(e) => setEditing({ ...editing, pricePer1kCompletionTokens: Number(e.target.value) })} />
              <Input label="Retries" type="number" value={editing.retryCount} onChange={(e) => setEditing({ ...editing, retryCount: Number(e.target.value) })} />
              <Input label="Failover priority" type="number" value={editing.failoverPriority} onChange={(e) => setEditing({ ...editing, failoverPriority: Number(e.target.value) })} />
              <label className="col-span-2 flex items-center gap-2">
                <input type="checkbox" checked={editing.isActive} onChange={(e) => setEditing({ ...editing, isActive: e.target.checked })} />
                Active
              </label>
              {turningMaxOff && (
                <div className="col-span-2 space-y-2 rounded-lg border border-admin-border bg-admin-bg-subtle p-3">
                  <p className="text-sm text-admin-fg-default">
                    Unticking Active switches a Claude Max subscription account off for every pipeline and AI feature.
                    Type <strong>{DISABLE_CLAUDE_MAX_CONFIRMATION}</strong> to confirm, then Save.
                  </p>
                  <Input label="Confirmation" value={maxPhrase} autoComplete="off" onChange={(e) => setMaxPhrase(e.target.value)} />
                </div>
              )}
              {editing.category === 'Judgment' && (
                <p className="col-span-2 text-xs text-admin-fg-muted">
                  Typed-judgment provider (not chat): never answers learners or becomes a default or route target.
                  Paste the key here only (stored encrypted, never in files), Save, run Test, then tick Active.
                </p>
              )}
              {editing.code === 'opencode' && (
                <p className="col-span-2 flex items-center gap-1 text-xs text-admin-fg-muted">
                  Shared by admin chat, learner chat and the owner console.
                  <InfoTip label="About the OpenCode gateway">
                    Manage the encrypted API key, default model and reasoning effort here. The models offered in the
                    Sami picker are fixed in code, so there is no allowed-models list to edit. Go uses a subscription;
                    Zen uses pay-as-you-go credits. The existing learner default remains DeepSeek v4.1 Flash/max.
                    Owner-console inference uses this same configuration and never stores a provider key.
                  </InfoTip>
                </p>
              )}
            </div>
            <div className="flex gap-3 mt-4">
              <Button variant="primary" disabled={turningMaxOff && !maxPhraseOk} onClick={() => void save()}>Save</Button>
              <Button variant="ghost" onClick={() => { setEditing(null); setCreating(false); setDiscoveredModels(null); setMaxPhrase(''); }}>Cancel</Button>
            </div>
          </div>
        </Modal>
      )}

      {maxConfirm && (
        <Modal open={true} onClose={() => { setMaxConfirm(null); setMaxPhrase(''); }} title={`Deactivate ${maxConfirm.code}`}>
          <div className="space-y-4">
            <p className="text-sm text-admin-fg-default">
              This switches a Claude Max subscription account off for every pipeline and AI feature.
              Type <strong>{DISABLE_CLAUDE_MAX_CONFIRMATION}</strong> to confirm.
            </p>
            <Input label="Confirmation" value={maxPhrase} autoComplete="off" onChange={(e) => setMaxPhrase(e.target.value)} />
            <div className="flex gap-3">
              <Button
                variant="primary"
                disabled={!maxPhraseOk}
                onClick={() => { const { id } = maxConfirm; setMaxConfirm(null); setMaxPhrase(''); void deactivate(id); }}
              >
                Deactivate
              </Button>
              <Button variant="ghost" onClick={() => { setMaxConfirm(null); setMaxPhrase(''); }}>Cancel</Button>
            </div>
          </div>
        </Modal>
      )}

      {cacheProbeFor && (
        <AiProviderPromptCacheModal provider={cacheProbeFor} onClose={() => setCacheProbeFor(null)} />
      )}

      {accountsFor && (
        <AiProviderAccountsModal
          open={true}
          providerId={accountsFor.id}
          providerCode={accountsFor.code}
          providerLabel={accountsFor.code === 'opencode' ? 'Direct OpenCode gateway' : accountsFor.name || accountsFor.code}
          onClose={() => setAccountsFor(null)}
        />
      )}
    </>
  );
}

