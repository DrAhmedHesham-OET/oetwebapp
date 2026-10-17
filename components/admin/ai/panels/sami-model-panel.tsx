'use client';

import { useCallback, useEffect, useState } from 'react';
import { Save, ShieldCheck } from 'lucide-react';
import { AdminSettingsLayout, SettingsSection } from '@/components/admin/layout/admin-settings-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { Input, Select } from '@/components/ui/form-controls';
import { Toast } from '@/components/ui/alert';
import { Tabs } from '@/components/ui/tabs';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import { apiClient, isApiError } from '@/lib/api';
import { OpenCodeLiveCheck } from '@/components/domain/admin/ai-assistant/opencode-live-check';

interface RoleConfig {
  role: string;
  model: string;
  /** The model used when the primary fails; empty = none (the user sees an error). */
  fallbackModel?: string;
  systemPrompt: string;
  enabledTools: string[];
  rateLimitPerMinute: number;
  rateLimitPerHour: number;
}

interface AssistantConfig {
  roles: RoleConfig[];
  availableModels: string[];
  /** Tutor list: the same models (and efforts) as the admin list. */
  expertAvailableModels?: string[];
  /** Same list without Claude: Claude is staff-only, so the candidate role never offers it. */
  learnerAvailableModels?: string[];
  modelLabels?: Record<string, string>;
  /** Reasoning efforts per model id (Claude, OpenCode Go); a model with no entry has no effort control. */
  modelEfforts?: Record<string, string[]>;
  availableTools: string[];
  /** Whether OpenCode Go can serve the admin assistant, and if not, why. */
  openCode?: { ready: boolean; endpoint?: string | null; message?: string | null; modelCount: number; verified?: boolean };
}

/** A model id may carry its reasoning effort as `model|effort=<level>`. */
function splitEffort(value: string): { base: string; effort: string } {
  const [base, effort = ''] = value.split('|effort=');
  return { base, effort };
}

const EFFORT_LABELS: Record<string, string> = { low: 'Low', medium: 'Medium', high: 'High', xhigh: 'Extra high', max: 'Max' };

/** The reasoning-effort dropdown options for a model: "Default" first, then what the server lists. */
function effortOptions(config: AssistantConfig, value: string): { value: string; label: string }[] {
  const efforts = config.modelEfforts?.[splitEffort(value).base] ?? [];
  return efforts.length === 0
    ? []
    : [{ value: '', label: 'Default' }, ...efforts.map((e) => ({ value: e, label: EFFORT_LABELS[e] ?? e }))];
}

/** Keep the chosen effort when the newly picked model also offers it; otherwise it falls back to Default. */
function withEffort(config: AssistantConfig, nextBase: string, current: string): string {
  const { effort } = splitEffort(current);
  return effort && (config.modelEfforts?.[nextBase] ?? []).includes(effort) ? `${nextBase}|effort=${effort}` : nextBase;
}

/** The models a role's selectors may show. OpenCode Go ids reach the admin list only. */
function modelsForRole(config: AssistantConfig, role: string): string[] {
  if (role === 'learner' && config.learnerAvailableModels) return config.learnerAvailableModels;
  if (role === 'expert' && config.expertAvailableModels) return config.expertAvailableModels;
  return config.availableModels;
}

/** Who each configured role is, in the owner's words. */
const ROLE_LABELS: Record<string, string> = {
  learner: 'Sami for candidates',
  admin: 'Sami for admins',
  expert: 'Sami for tutors',
};

type PageStatus = 'loading' | 'success' | 'error';
type ToastState = { variant: 'success' | 'error'; message: string } | null;

const TABS = [
  { id: 'models', label: 'Models' },
  { id: 'tools', label: 'Tool Access' },
  { id: 'prompts', label: 'System Prompts' },
  { id: 'rate-limits', label: 'Rate Limiting' },
];

export default function AiAssistantConfigPage() {
  const { isAuthenticated, role } = useAdminAuth();
  const [status, setStatus] = useState<PageStatus>('loading');
  const [config, setConfig] = useState<AssistantConfig | null>(null);
  const [activeTab, setActiveTab] = useState('models');
  const [saving, setSaving] = useState(false);
  const [toast, setToast] = useState<ToastState>(null);

  const loadConfig = useCallback(async () => {
    try {
      setStatus('loading');
      const data = await apiClient.get<AssistantConfig>('/v1/admin/ai-assistant/config');
      setConfig(data);
      setStatus('success');
    } catch {
      setStatus('error');
    }
  }, []);

  useEffect(() => {
    if (isAuthenticated && role === 'admin') {
      loadConfig();
    }
  }, [isAuthenticated, role, loadConfig]);

  /** After a live check: take the new model lists and efforts but keep any unsaved edits to the roles. */
  const refreshModelCatalog = useCallback(async () => {
    try {
      const fresh = await apiClient.get<AssistantConfig>('/v1/admin/ai-assistant/config');
      setConfig((prev) => (prev
        ? {
            ...prev,
            availableModels: fresh.availableModels,
            expertAvailableModels: fresh.expertAvailableModels,
            learnerAvailableModels: fresh.learnerAvailableModels,
            modelLabels: fresh.modelLabels,
            modelEfforts: fresh.modelEfforts,
            openCode: fresh.openCode,
          }
        : fresh));
    } catch {
      // The page keeps what it already has.
    }
  }, []);

  const handleSave = useCallback(async () => {
    if (!config || status === 'error') return;
    try {
      setSaving(true);
      // Only the model and tool grants have storage in this schema; the
      // response reports exactly what was applied so the toast never implies
      // that token caps or rate limits were persisted when they were not.
      const result = await apiClient.post<{ applied?: string[]; message?: string }>(
        '/v1/admin/ai-assistant/config',
        config
      );
      setToast({
        variant: 'success',
        message: result?.message ?? 'Configuration saved successfully',
      });
    } catch (error) {
      setToast({
        variant: 'error',
        message: isApiError(error) && error.userMessage
          ? `Failed to save configuration: ${error.userMessage}`
          : 'Failed to save configuration',
      });
    } finally {
      setSaving(false);
    }
  }, [config]);

  const updateRoleConfig = useCallback((roleKey: string, update: Partial<RoleConfig>) => {
    setConfig((prev) => {
      if (!prev) return prev;
      return {
        ...prev,
        roles: prev.roles.map((r) => (r.role === roleKey ? { ...r, ...update } : r)),
      };
    });
  }, []);

  const toggleTool = useCallback((roleKey: string, tool: string) => {
    setConfig((prev) => {
      if (!prev) return prev;
      return {
        ...prev,
        roles: prev.roles.map((r) => {
          if (r.role !== roleKey) return r;
          const tools = r.enabledTools.includes(tool)
            ? r.enabledTools.filter((t) => t !== tool)
            : [...r.enabledTools, tool];
          return { ...r, enabledTools: tools };
        }),
      };
    });
  }, []);

  const breadcrumbs = [
    { label: 'Admin', href: '/admin' },
    { label: 'AI Assistant', href: '/admin' },
    { label: 'Configuration' },
  ];

  if (!isAuthenticated || role !== 'admin') {
    return (
      <AdminSettingsLayout title="AI Assistant Configuration" eyebrow="AI Assistant" breadcrumbs={breadcrumbs}>
        <EmptyState
          title="Admin access required"
          description="Sign in with an admin account to view this page."
          illustration={<ShieldCheck className="h-8 w-8" />}
        />
      </AdminSettingsLayout>
    );
  }

  return (
    <AdminSettingsLayout
      title="AI Assistant Configuration"
      description="Configure per-role model selection, tool access, system prompts, and rate limiting."
      eyebrow="AI Assistant"
      breadcrumbs={breadcrumbs}
      actions={
        <Button variant="primary" onClick={handleSave} disabled={saving || !config || status === 'error'} size="sm">
          <Save className="h-4 w-4" />
          {saving ? 'Saving…' : 'Save Configuration'}
        </Button>
      }
    >
      {toast && <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} />}

      <AsyncStateWrapper
        status={status}
        errorMessage="AI Assistant configuration isn't available yet. This admin surface hasn't been built on the backend, so there's nothing to load or save here. Use the AI Assistant monitoring and safety pages in the meantime."
      >
        {config && (
          <>
            <SettingsSection title="Section" description="Choose what to configure.">
              <Tabs tabs={TABS} activeTab={activeTab} onChange={setActiveTab} />
            </SettingsSection>

            {activeTab === 'models' && (
              <div className="space-y-4">
                <p className="text-xs text-admin-fg-muted">
                  This is the global default: it applies to every candidate (and to admins and tutors under their own
                  card) until a conversation is pinned to another model. There is no per-candidate model setting yet.
                  Click Save Configuration after changing a model.
                </p>
                {config.openCode && (
                  <p className="rounded-admin border border-admin-border bg-admin-bg-subtle px-3 py-2 text-xs text-admin-fg-muted">
                    {config.openCode.ready
                      ? `OpenCode Go is connected (${config.openCode.modelCount} models, ${config.openCode.verified ? 'verified by the live check' : 'not live-checked yet'}). The same models are offered for admins, tutors and candidates; candidates never see which model answers.`
                      : `OpenCode Go is not available yet: ${config.openCode.message ?? 'not configured'}`}
                  </p>
                )}
                <OpenCodeLiveCheck onFinished={refreshModelCatalog} />
                {config.roles.map((rc) => (
                  <Card key={rc.role}>
                    <CardContent className="p-4">
                      <div className="mb-3 flex items-center gap-2">
                        <Badge variant="primary" intensity="tinted">{ROLE_LABELS[rc.role] ?? rc.role}</Badge>
                        <span className="text-sm font-bold text-admin-fg-strong">Model / provider</span>
                      </div>
                      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
                        <div>
                          <label className="mb-1 block text-xs font-medium text-admin-fg-muted">Model</label>
                          <Select
                            value={splitEffort(rc.model).base}
                            onChange={(e) => {
                              updateRoleConfig(rc.role, { model: withEffort(config, e.target.value, rc.model) });
                            }}
                            className="h-10 py-0 text-sm"
                            options={modelsForRole(config, rc.role).map((m) => ({ value: m, label: config.modelLabels?.[m] ?? m }))}
                          />
                          {effortOptions(config, rc.model).length > 0 && (
                            <div className="mt-2">
                              <label className="mb-1 block text-xs font-medium text-admin-fg-muted">Reasoning effort</label>
                              <Select
                                value={splitEffort(rc.model).effort}
                                onChange={(e) => {
                                  const { base } = splitEffort(rc.model);
                                  updateRoleConfig(rc.role, { model: e.target.value ? `${base}|effort=${e.target.value}` : base });
                                }}
                                className="h-10 py-0 text-sm"
                                options={effortOptions(config, rc.model)}
                              />
                            </div>
                          )}
                        </div>
                        <div>
                          <label className="mb-1 block text-xs font-medium text-admin-fg-muted">Fallback model</label>
                          <Select
                            value={splitEffort(rc.fallbackModel ?? '').base}
                            onChange={(e) => {
                              updateRoleConfig(rc.role, { fallbackModel: withEffort(config, e.target.value, rc.fallbackModel ?? '') });
                            }}
                            className="h-10 py-0 text-sm"
                            options={[
                              { value: '', label: 'None (show an error)' },
                              ...modelsForRole(config, rc.role).map((m) => ({ value: m, label: config.modelLabels?.[m] ?? m })),
                            ]}
                          />
                          {effortOptions(config, rc.fallbackModel ?? '').length > 0 && (
                            <div className="mt-2">
                              <label className="mb-1 block text-xs font-medium text-admin-fg-muted">Fallback reasoning effort</label>
                              <Select
                                value={splitEffort(rc.fallbackModel ?? '').effort}
                                onChange={(e) => {
                                  const { base } = splitEffort(rc.fallbackModel ?? '');
                                  updateRoleConfig(rc.role, { fallbackModel: e.target.value ? `${base}|effort=${e.target.value}` : base });
                                }}
                                className="h-10 py-0 text-sm"
                                options={effortOptions(config, rc.fallbackModel ?? '')}
                              />
                            </div>
                          )}
                          <p className="mt-1 text-3xs text-admin-fg-muted">Used only when the main model fails.</p>
                        </div>
                      </div>
                    </CardContent>
                  </Card>
                ))}
              </div>
            )}

            {activeTab === 'tools' && (
              <div className="space-y-4">
                {config.roles.map((rc) => (
                  <Card key={rc.role}>
                    <CardContent className="p-4">
                      <div className="mb-3 flex items-center gap-2">
                        <Badge variant="primary" intensity="tinted">{rc.role}</Badge>
                        <span className="text-sm font-bold text-admin-fg-strong">Available Tools</span>
                      </div>
                      <div className="flex flex-wrap gap-2">
                        {config.availableTools.map((tool) => {
                          const enabled = rc.enabledTools.includes(tool);
                          return (
                            <button
                              key={tool}
                              onClick={() => toggleTool(rc.role, tool)}
                              className={`rounded-admin border px-3 py-1.5 text-xs font-medium transition-colors ${
                                enabled
                                  ? 'border-[var(--admin-success)] bg-[var(--admin-success-tint)] text-[var(--admin-success)]'
                                  : 'border-admin-border bg-admin-bg-subtle text-admin-fg-muted hover:border-admin-fg-muted'
                              }`}
                            >
                              {tool}
                            </button>
                          );
                        })}
                      </div>
                    </CardContent>
                  </Card>
                ))}
              </div>
            )}

            {activeTab === 'prompts' && (
              <div className="space-y-4">
                {config.roles.map((rc) => (
                  <Card key={rc.role}>
                    <CardContent className="p-4">
                      <div className="mb-3 flex items-center gap-2">
                        <Badge variant="primary" intensity="tinted">{rc.role}</Badge>
                        <span className="text-sm font-bold text-admin-fg-strong">System Prompt</span>
                        <Badge variant="warning" intensity="tinted" size="sm">Not yet implemented</Badge>
                      </div>
                      <textarea
                        value={rc.systemPrompt}
                        onChange={(e) => updateRoleConfig(rc.role, { systemPrompt: e.target.value })}
                        rows={8}
                        disabled
                        className="w-full rounded-admin border border-admin-border bg-admin-bg-surface p-3 text-sm text-admin-fg-strong placeholder:text-admin-fg-muted focus:border-[var(--admin-primary)] focus:outline-none focus:ring-1 focus:ring-[var(--admin-primary)] disabled:opacity-60"
                        placeholder={`System prompt for ${rc.role} role…`}
                      />
                      <p className="mt-1 text-xs text-admin-fg-muted">{rc.systemPrompt.length} characters — editing here has no effect; this tab is not wired to storage yet.</p>
                    </CardContent>
                  </Card>
                ))}
              </div>
            )}

            {activeTab === 'rate-limits' && (
              <div className="space-y-4">
                {config.roles.map((rc) => (
                  <Card key={rc.role}>
                    <CardContent className="p-4">
                      <div className="mb-3 flex items-center gap-2">
                        <Badge variant="primary" intensity="tinted">{rc.role}</Badge>
                        <span className="text-sm font-bold text-admin-fg-strong">Rate Limiting</span>
                        <Badge variant="warning" intensity="tinted" size="sm">Not yet implemented</Badge>
                      </div>
                      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
                        <div>
                          <label className="mb-1 block text-xs font-medium text-admin-fg-muted">Requests per Minute</label>
                          <Input
                            type="number"
                            value={rc.rateLimitPerMinute}
                            onChange={(e) => updateRoleConfig(rc.role, { rateLimitPerMinute: Number(e.target.value) })}
                            className="h-8 text-xs"
                            disabled
                          />
                          <p className="mt-1 text-3xs text-admin-fg-muted">Not yet implemented — not saved.</p>
                        </div>
                        <div>
                          <label className="mb-1 block text-xs font-medium text-admin-fg-muted">Requests per Hour</label>
                          <Input
                            type="number"
                            value={rc.rateLimitPerHour}
                            onChange={(e) => updateRoleConfig(rc.role, { rateLimitPerHour: Number(e.target.value) })}
                            className="h-8 text-xs"
                            disabled
                          />
                          <p className="mt-1 text-3xs text-admin-fg-muted">Not yet implemented — not saved.</p>
                        </div>
                      </div>
                    </CardContent>
                  </Card>
                ))}
              </div>
            )}
          </>
        )}
      </AsyncStateWrapper>
    </AdminSettingsLayout>
  );
}
