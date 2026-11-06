/** Admin > Users > Candidate database (owner brief 6 Nov 2026). */
import { ApiError, apiRequest, getHeaders, resolveApiUrl } from './client';
import { fetchWithTimeout } from '../network/fetch-with-timeout';

export interface CandidateFilter {
  search?: string;
  candidateId?: string;
  professions?: string[];
  examFormat?: string;
  bookingStatus?: string;
  examWithinDays?: number;
  registrationMethod?: string;
  registeredFrom?: string;
  registeredTo?: string;
  emailVerified?: boolean;
  phoneCountry?: string;
  targetCountry?: string;
  access?: string;
  plan?: string;
  purchasedFrom?: string;
  purchasedTo?: string;
  expiringWithinDays?: number;
  minWritingCredits?: number;
  minSpeakingCredits?: number;
  source?: string;
  campaign?: string;
  emailConsent?: boolean;
  whatsAppConsent?: boolean;
  excludeSuppressed?: boolean;
  onlineNow?: boolean;
  activeWithinDays?: number;
  neverPractised?: boolean;
  hasAssessment?: boolean;
  missingPhone?: boolean;
  missingExamDate?: boolean;
  possibleDuplicate?: boolean;
  includeTestAccounts?: boolean;
}

export interface CandidateListItem {
  id: string;
  name: string;
  email: string;
  mobile: string | null;
  profession: string | null;
  exam: string;
  examDate: string | null;
  access: string;
  package: string | null;
  registeredAt: string;
  lastActive: string | null;
  online: boolean;
  flags: string[];
}

export interface CandidateColumn {
  key: string;
  group: string;
  label: string;
  marketingSafe: boolean;
}

export interface CandidateOptions {
  columns: CandidateColumn[];
  professions: string[];
  values: { packages: string[]; phoneCountries: string[]; targetCountries: string[]; campaigns: string[] };
  canExport: boolean;
  canExportOperational: boolean;
}

export interface CandidateView {
  id: string;
  name: string;
  filter: CandidateFilter;
  columns: string[];
  builtIn: boolean;
}

export interface CandidateLive {
  presenceAvailable: boolean;
  live: {
    onlineNow: number;
    activeRecently: number;
    practising: number;
    updatedAt: string;
    onlineWindowSeconds: number;
    activeWindowMinutes: number;
    history: { at: string; online: number }[];
  } | null;
  totalRegistered: number;
  activePaid: number;
  activeToday: number;
  active7Days: number;
  active30Days: number;
  newToday: number;
  generatedAt: string;
}

export interface BreakdownRow {
  label: string;
  count: number;
}

export interface CandidateOverview {
  from: string;
  to: string;
  acquisition: {
    registrations: number;
    mobileCaptured: number;
    mobileValid: number;
    byMethod: BreakdownRow[];
    bySource: BreakdownRow[];
    byPhoneCountry: BreakdownRow[];
    byProfession: BreakdownRow[];
  };
  engagement: {
    active24Hours: number;
    active7Days: number;
    active30Days: number;
    firstPracticeAttempted: number;
    mocksAttempted: number;
    samiIntroUsed: number;
  };
  commercial: {
    free: number;
    everPaid: number;
    activePaid: number;
    purchasesInRange: number;
    purchasesLast7Days: number;
    expiringIn7Days: number;
    expiringIn30Days: number;
    packageMix: BreakdownRow[];
    sourceToPaid: { source: string; registrations: number; paid: number }[];
  };
}

export interface CandidateExportRequest {
  scope: 'all' | 'filtered' | 'selected';
  filter?: CandidateFilter;
  selectedIds?: string[];
  columns: string[];
  format: 'xlsx' | 'csv';
  viewName?: string | null;
  purpose?: 'operational' | 'marketing_email' | 'marketing_whatsapp';
}

export interface CandidateExportHistoryRow {
  id: string;
  at: string;
  by: string;
  details: { scope?: string; purpose?: string; format?: string; rows?: number; fileName?: string; view?: string | null; columns?: string[] } | null;
}

export interface SignInProviders {
  google: { configured: boolean; callbackUrl: string };
  apple: {
    configured: boolean;
    enabled: boolean;
    clientId: string | null;
    teamId: string | null;
    keyId: string | null;
    keyStored: boolean;
    callbackUrl: string;
  };
}

export interface CandidateDetail {
  id: string;
  flags: string[];
  groups: { group: string; fields: { label: string; value: string }[] }[];
}

export const fetchCandidateOptions = () => apiRequest<CandidateOptions>('/v1/admin/candidates/options');

export const searchCandidates = (filter: CandidateFilter, page: number, pageSize: number, sort?: string) =>
  apiRequest<{ total: number; page: number; pageSize: number; items: CandidateListItem[] }>('/v1/admin/candidates/search', {
    method: 'POST',
    body: JSON.stringify({ filter, page, pageSize, sort }),
  });

export const fetchCandidateLive = () => apiRequest<CandidateLive>('/v1/admin/candidates/live');

export const fetchCandidateOverview = (from?: string, to?: string) => {
  const query = new URLSearchParams();
  if (from) query.set('from', from);
  if (to) query.set('to', to);
  const suffix = query.toString();
  return apiRequest<CandidateOverview>(`/v1/admin/candidates/overview${suffix ? `?${suffix}` : ''}`);
};

export const fetchCandidateViews = () => apiRequest<CandidateView[]>('/v1/admin/candidates/views');

export const saveCandidateView = (name: string, filter: CandidateFilter, columns: string[]) =>
  apiRequest('/v1/admin/candidates/views', { method: 'POST', body: JSON.stringify({ name, filter, columns }) });

export const deleteCandidateView = (id: string) =>
  apiRequest(`/v1/admin/candidates/views/${encodeURIComponent(id)}`, { method: 'DELETE' });

export const fetchCandidateExportHistory = () => apiRequest<CandidateExportHistoryRow[]>('/v1/admin/candidates/export-history');

export const fetchCandidateDetail = (id: string) => apiRequest<CandidateDetail>(`/v1/admin/candidates/${encodeURIComponent(id)}`);

export const fetchSignInProviders = () => apiRequest<SignInProviders>('/v1/admin/candidates/sign-in-providers');

export const saveAppleSignIn = (input: { enabled: boolean; clientId: string; teamId: string; keyId: string; privateKey: string | null }) =>
  apiRequest('/v1/admin/candidates/sign-in-providers/apple', { method: 'PUT', body: JSON.stringify(input) });

/** Runs the export and hands the file to the browser. The server audits it and keeps no copy. */
export async function downloadCandidateExport(request: CandidateExportRequest): Promise<{ rows: number; fileName: string }> {
  const path = '/v1/admin/candidates/export';
  const response = await fetchWithTimeout(
    resolveApiUrl(path),
    { method: 'POST', credentials: 'include', headers: await getHeaders(path), body: JSON.stringify(request) },
    180_000,
  );

  if (!response.ok) {
    let code = response.status === 403 ? 'forbidden' : 'export_failed';
    let message = 'The export could not be created. Please try again.';
    try {
      const error = await response.json();
      code = error.code ?? code;
      message = error.message ?? error.title ?? message;
    } catch {
      // A non-JSON error body still has its status.
    }
    throw new ApiError(response.status, code, message, false);
  }

  const disposition = response.headers.get('content-disposition') ?? '';
  const fileName = /filename="?([^";]+)"?/i.exec(disposition)?.[1] ?? `OET_candidates_${request.scope}.${request.format}`;
  const url = URL.createObjectURL(await response.blob());
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
  return { rows: Number(response.headers.get('x-export-rows') ?? 0), fileName };
}
