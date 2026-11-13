/**
 * Typed client for the Knowledge centre and the Reading / Listening foundations of the AI Command Centre
 * (`/v1/admin/ai-command-centre/knowledge` and `/foundations`), owner specification v2.1 (12 Nov 2026).
 * The server returns identifiers, versions, statuses and findings only: no provider key material, ever. The API enforces every permission and every
 * state change; this client only mirrors them for the screens. Imported text is untrusted DATA: it is shown, never obeyed.
 */
import { apiClient } from '@/lib/api';
import type { AccSelfCheckReport } from '@/lib/api/ai-command-centre';

const kb = '/v1/admin/ai-command-centre/knowledge';
const fd = '/v1/admin/ai-command-centre/foundations';

const q = (params: Record<string, string | number | boolean | undefined | null>) => {
  const p = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== null && v !== '') p.set(k, String(v));
  const s = p.toString();
  return s ? `?${s}` : '';
};

// ── Knowledge centre ───────────────────────────────────────────────────────

export type KbStatus = 'draft' | 'approved' | 'retired';
export type KbRuleClass = 'OFFICIAL_CRITERION' | 'HOUSE_STYLE' | 'UNVERIFIED';
export type KbRuleStatus = 'draft' | 'active' | 'superseded' | 'discarded';

export interface KbProvenance {
  suppliedBy: string;
  suppliedAt: string | null;
  origin: string | null;
  fileName: string | null;
  format: string | null;
  importWarnings: string[];
  /** Instruction-like or hidden-character patterns found in the text. A signal asks a person to look; it never changes the text. */
  injectionSignals: string[];
}

export interface KbApprovalRecord {
  approvedBy: string;
  approvedByName: string;
  approvedAt: string;
  reason: string;
  acknowledgedInjectionSignals: boolean;
  isRollback: boolean;
  rolledBackToVersion: number | null;
}

export interface KbVersion {
  sourceId: string;
  versionNumber: number;
  documentId: string;
  status: KbStatus;
  versionLabel: string | null;
  title: string;
  kind: string;
  skill: string;
  profession: string | null;
  tags: string[];
  provenance: KbProvenance;
  sha256: string;
  charCount: number;
  parentVersionNumber: number | null;
  approval: KbApprovalRecord | null;
  /** The exact reference a bundle pins: source, version and the start of the text hash. */
  reference: string;
  createdAt: string;
  createdBy: string;
  retiredReason: string | null;
  /** Only present when one version is opened. */
  text: string | null;
}

export interface KbSourceSummary {
  sourceId: string;
  title: string;
  kind: string;
  skill: string;
  profession: string | null;
  tags: string[];
  versionLabel: string | null;
  versionCount: number;
  latestVersion: number;
  latestStatus: KbStatus;
  approvedVersion: number | null;
  injectionSignals: number;
  updatedAt: string;
}

export interface KbSourceDetail {
  summary: KbSourceSummary;
  versions: KbVersion[];
}

export interface KbSourceInput {
  title?: string;
  kind?: string;
  skill?: string;
  profession?: string;
  tags?: string[];
  versionLabel?: string;
  suppliedBy?: string;
  origin?: string;
  text?: string;
}

export interface KbImportResult {
  version: KbVersion;
  format: string;
  warnings: string[];
  injectionSignals: string[];
  isDraft: boolean;
}

export interface KbDiffLine {
  op: 'same' | 'add' | 'del' | 'gap';
  text: string;
  oldLine: number | null;
  newLine: number | null;
}

export interface KbDiffReport {
  from: KbVersion;
  to: KbVersion;
  diff: { added: number; removed: number; unchanged: number; approximate: boolean; lines: KbDiffLine[] };
  sameText: boolean;
}

export interface KbSlot {
  skill: string;
  kind: string;
  label: string;
  /** NOT SUPPLIED, DRAFT ONLY - NOT APPROVED or APPROVED. Nothing pending is shown as uploaded or approved. */
  status: string;
  approvedSources: number;
  draftSources: number;
  dependsOn: string[];
}

export interface KbSlotGroup {
  skill: string;
  agentId: string | null;
  agentActivation: string | null;
  missingDependencies: string[];
  slots: KbSlot[];
  notice: string;
}

export interface KbSettings {
  maxUploadMegabytes: number;
  allowedExtensions: string[];
  maxTextChars: number;
  paidOcrAllowed: boolean;
  sourceKinds: string[];
  skills: string[];
  ruleClasses: string[];
  tunablesPage: string;
}

export interface KbRule {
  id: string;
  ruleKey: string;
  ruleId: string;
  skill: string;
  profession: string | null;
  class: KbRuleClass;
  title: string | null;
  rationale: string;
  sourceReference: string | null;
  status: KbRuleStatus;
  origin: string;
  suggestedAuthority: string | null;
  goldenSetRunRef: string | null;
  activatedBy: string | null;
  activatedAt: string | null;
  productionGoverning: boolean;
  candidateEffect: string;
  createdBy: string;
  createdAt: string;
  updatedAt: string;
}

export interface KbRuleInput {
  ruleId?: string;
  skill?: string;
  profession?: string;
  class?: string;
  title?: string;
  rationale?: string;
  sourceReference?: string;
}

export interface KbRuleDiff {
  proposed: KbRule;
  currentActive: KbRule | null;
  changes: Array<{ field: string; from: string | null; to: string | null }>;
}

export interface KbGoverningReport {
  rules: KbRule[];
  excludedUnverified: number;
  excludedDrafts: number;
  notice: string;
}

export interface KbRuleImportResult {
  dryRun: boolean;
  skill: string;
  profession: string | null;
  rulebookVersion: string | null;
  rulesRead: number;
  created: number;
  alreadyClassified: number;
  skippedByLimit: number;
  byClass: Record<string, number>;
  sample: KbRule[];
}

export const aiccKnowledgeApi = {
  settings: () => apiClient.get<KbSettings>(`${kb}/settings`),

  sources: (params: { skill?: string; profession?: string; status?: string; kind?: string; tag?: string; search?: string; take?: number } = {}) =>
    apiClient.get<{ items: KbSourceSummary[] }>(`${kb}/sources${q(params)}`),
  source: (sourceId: string) => apiClient.get<KbSourceDetail>(`${kb}/sources/${encodeURIComponent(sourceId)}`),
  version: (sourceId: string, versionNumber: number) =>
    apiClient.get<KbVersion>(`${kb}/sources/${encodeURIComponent(sourceId)}/versions/${versionNumber}`),
  diff: (sourceId: string, fromVersion: number, toVersion: number) =>
    apiClient.get<KbDiffReport>(`${kb}/sources/${encodeURIComponent(sourceId)}/diff${q({ fromVersion, toVersion })}`),
  createSource: (input: KbSourceInput) => apiClient.post<KbVersion>(`${kb}/sources`, input),
  addVersion: (sourceId: string, input: KbSourceInput) => apiClient.post<KbVersion>(`${kb}/sources/${encodeURIComponent(sourceId)}/versions`, input),
  /** PDF, Word or text. The result is always a draft. `form` carries `file` plus optional title, kind, skill, profession, tags, versionLabel, suppliedBy, origin, sourceId. */
  importFile: (form: FormData) => apiClient.postForm<KbImportResult>(`${kb}/sources/import`, form, undefined, { maxRetries: 0, timeoutMs: 120000 }),
  approve: (sourceId: string, versionNumber: number, reason: string, acknowledgeSignals: boolean) =>
    apiClient.post<KbVersion>(`${kb}/sources/${encodeURIComponent(sourceId)}/versions/${versionNumber}/approve`, { reason, acknowledgeSignals }),
  rollback: (sourceId: string, targetVersion: number, reason: string) =>
    apiClient.post<KbVersion>(`${kb}/sources/${encodeURIComponent(sourceId)}/rollback`, { targetVersion, reason }),
  retire: (sourceId: string, reason: string) => apiClient.post<KbSourceDetail>(`${kb}/sources/${encodeURIComponent(sourceId)}/retire`, { reason }),
  slots: () => apiClient.get<{ groups: KbSlotGroup[] }>(`${kb}/slots`),
  selfCheck: () => apiClient.post<AccSelfCheckReport>(`${kb}/self-check`),

  rules: (params: { skill?: string; profession?: string; class?: string; status?: string; search?: string; take?: number } = {}) =>
    apiClient.get<{ items: KbRule[] }>(`${kb}/rules${q(params)}`),
  productionGoverning: (params: { skill?: string; profession?: string } = {}) =>
    apiClient.get<KbGoverningReport>(`${kb}/rules/production-governing${q(params)}`),
  rule: (id: string) => apiClient.get<KbRule>(`${kb}/rules/${encodeURIComponent(id)}`),
  ruleDiff: (id: string) => apiClient.get<KbRuleDiff>(`${kb}/rules/${encodeURIComponent(id)}/diff`),
  createRule: (input: KbRuleInput) => apiClient.post<KbRule>(`${kb}/rules`, input),
  updateRule: (id: string, input: KbRuleInput) => apiClient.put<KbRule>(`${kb}/rules/${encodeURIComponent(id)}`, input),
  discardRule: (id: string, reason: string) => apiClient.post<KbRule>(`${kb}/rules/${encodeURIComponent(id)}/discard`, { reason }),
  activateRule: (id: string, goldenSetRunRef: string, reason: string) =>
    apiClient.post<KbRule>(`${kb}/rules/${encodeURIComponent(id)}/activate`, { goldenSetRunRef, reason }),
  importRuleSuggestions: (skill: string, profession: string, dryRun: boolean) =>
    apiClient.post<KbRuleImportResult>(`${kb}/rules/import-suggestions`, { skill, profession, dryRun }),
};

// ── Reading and Listening foundations ──────────────────────────────────────

export interface FdIssue {
  severity: 'error' | 'warning';
  code: string;
  path: string;
  message: string;
}

export interface FdCounts {
  partA: number;
  partB: number;
  partC: number;
  total: number;
}

export interface FdReport {
  skill: string;
  schemaVersion: string;
  ok: boolean;
  errors: number;
  warnings: number;
  counts: FdCounts;
  issues: FdIssue[];
}

export interface FdCheck {
  name: string;
  ok: boolean;
  detail: string;
}

export interface FdRoundTripReport {
  skill: string;
  assetId: string;
  versionId: string;
  versionNumber: number;
  createdAsset: boolean;
  addedVersion: boolean;
  ok: boolean;
  checks: FdCheck[];
  counts: FdCounts;
  ranAt: string;
  notice: string;
}

export interface FdAgentInfo {
  id: string;
  displayName: string;
  activation: string;
  runtimeBinding: string;
  missingDependencies: string[];
  generationEnabled: boolean;
}

export interface FdValidatorInfo {
  name: string;
  scope: string;
  active: boolean;
  status: string;
}

export interface FdRoleInfo {
  role: string;
  label: string;
  built: boolean;
  status: string;
}

export interface FdGate {
  id: string;
  name: string;
  /** PASSED (foundation), FAILED, NOT RUN or PENDING SOURCE. A deferred gate is never shown as passed. */
  status: string;
  note: string;
}

export interface FdSkillReadiness {
  skill: 'reading' | 'listening';
  schemaVersion: string;
  structure: string;
  platformStructureAgrees: boolean;
  agent: FdAgentInfo | null;
  validators: FdValidatorInfo[];
  roles: FdRoleInfo[];
  gates: FdGate[];
  fixture: { assetId: string; versionId: string; versionNumber: number; status: string; contentHash: string } | null;
  lastRoundTrip: FdRoundTripReport | null;
}

export interface FdReadiness {
  skills: FdSkillReadiness[];
  notice: string;
}

export interface FdLeakSignal {
  itemId: string;
  code: string;
  detail: string;
}

export const aiccFoundationsApi = {
  readiness: () => apiClient.get<FdReadiness>(`${fd}/readiness`),
  schemas: () =>
    apiClient.get<{
      reading: { version: string; structure: string; schema: unknown };
      listening: { version: string; structure: string; schema: unknown };
      note: string;
    }>(`${fd}/schemas`),
  roundTrip: (skill: 'reading' | 'listening') => apiClient.post<FdRoundTripReport>(`${fd}/fixture-round-trip${q({ skill })}`),
  structureCheck: (versionId: string) =>
    apiClient.get<{ versionId: string; assetId: string; skill: string; report: FdReport }>(`${fd}/versions/${encodeURIComponent(versionId)}/structure-check`),
  leakCheck: (versionId: string) =>
    apiClient.get<{ versionId: string; skill: string; choiceItems: number; signals: FdLeakSignal[]; notice: string }>(
      `${fd}/versions/${encodeURIComponent(versionId)}/leak-check`,
    ),
  selfCheck: () => apiClient.post<AccSelfCheckReport>(`${fd}/self-check`),
};
