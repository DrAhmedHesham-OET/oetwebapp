/**
 * Typed client for the AI Command Centre's Readiness / Fix setup checklist (`/v1/admin/ai-command-centre/setup`), owner brief 17 Nov 2026, section 04 A.
 * One list per factory with the EXACT reason every blocked item is blocked. Reading it is open to every Command Centre role; applying a fix changes
 * switches, bundles and activation, so the server accepts it from a Super Admin only and records it in the audit log. Nothing here changes candidate
 * marking, and a fix never calls a paid provider.
 */
import { apiClient } from '@/lib/api';
import { apiRequest } from '@/lib/api/client';

const base = '/v1/admin/ai-command-centre';

export type AccSetupFactory = 'writing' | 'speaking' | 'assess';

export interface AccSetupFix {
  /** auto = the Fix setup button applies it. link = open the page named by href. owner = a decision or a secret only the owner can supply. */
  kind: 'auto' | 'link' | 'owner';
  label: string;
  href: string | null;
  superAdminOnly: boolean;
}

export interface AccSetupItem {
  id: string;
  title: string;
  status: 'ok' | 'warning' | 'blocked';
  /** The exact reason, in plain words. For an item that is fine it is a short confirmation. */
  reason: string;
  /** True when a blocked item stops the factory from running. A warning never blocks. */
  required: boolean;
  fix: AccSetupFix | null;
}

/** What the Fix setup button will use, shown BEFORE anything is changed. */
export interface AccSetupPlan {
  provider: string | null;
  model: string | null;
  effort: string | null;
  /** Providers that will be allowed. */
  allowedProviders: string[];
  /** Providers the reviewers will use (two vendors when two are available, so Standard and Deep reviews can run). */
  reviewerProviders: string[];
  dailyCapUsd: number;
}

export interface AccSetupReport {
  factory: AccSetupFactory;
  ready: boolean;
  summary: string;
  items: AccSetupItem[];
  /** How many blocked or warning items the Fix setup button can apply right now. */
  autoFixable: number;
  plan: AccSetupPlan;
  spentTodayUsd: number;
}

export interface AccSetupApplied {
  id: string;
  title: string;
  detail: string;
}

export interface AccSetupApplyResult {
  applied: AccSetupApplied[];
  skipped: Array<{ id: string; reason: string }>;
  report: AccSetupReport;
}

export const aiccSetupApi = {
  report: (factory: AccSetupFactory) => apiClient.get<AccSetupReport>(`${base}/setup?factory=${encodeURIComponent(factory)}`),
  /** Super Admin only. `items` omitted = every item the button can fix. `reason` is recorded in the audit log. */
  apply: (body: { factory: AccSetupFactory; items?: string[]; reason: string }) =>
    apiRequest<AccSetupApplyResult>(`${base}/setup/apply`, { method: 'POST', body: JSON.stringify(body) }, { json: true, maxRetries: 0, timeoutMs: 60_000 }),
};
