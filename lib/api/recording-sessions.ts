import { apiClient } from '@/lib/api';

export interface RecordingConfig {
  enabled: boolean;
  minDurationMinutes: number;
  maxDurationMinutes: number;
  defaultDurationMinutes: number;
  maxLivePerAccount: number;
  maxLiveGlobal: number;
  targetIsDemoAccount?: boolean | null;
}

export interface RecordingClientSummary {
  id: string;
  prefix: string;
  name: string;
  createdByAdminName: string;
  createdAt: string;
  expiresAt: string | null;
  lastUsedAt: string | null;
  revokedAt: string | null;
  revokedByAdminName: string | null;
  isActive: boolean;
}

export interface CreatedRecordingClient {
  client: RecordingClientSummary;
  rawCredential: string;
}

export type RecordingSessionStatus =
  | 'pending'
  | 'live'
  | 'revoked'
  | 'expired'
  | 'signed_out'
  | 'client_ended'
  | 'account_sessions_revoked';

export interface RecordingSessionSummary {
  id: string;
  label: string;
  targetUserId: string;
  targetAuthAccountId: string;
  targetRole: string;
  targetEmail: string;
  targetDisplayName: string;
  startedByAdminId: string;
  startedByAdminName: string;
  startedAt: string;
  durationMinutes: number;
  expiresAt: string;
  claimedAt: string | null;
  claimedByClientName: string | null;
  claimedIpAddress: string | null;
  endedAt: string | null;
  endReason: string | null;
  revokedAt: string | null;
  revokedByAdminName: string | null;
  status: RecordingSessionStatus | string;
  isDemoAccount: boolean;
  realAccountConfirmed: boolean;
  note: string | null;
  creditsSpent: number;
  creditTransactionsCount: number;
}

export interface StartRecordingSessionPayload {
  userId: string;
  durationMinutes: number;
  note?: string | null;
  confirmRealAccount: boolean;
}

export async function fetchRecordingConfig(userId?: string): Promise<RecordingConfig> {
  const query = userId ? `?userId=${encodeURIComponent(userId)}` : '';
  return apiClient.get<RecordingConfig>(`/v1/admin/recording-sessions/config${query}`);
}

export async function fetchRecordingSessions(params?: {
  userId?: string;
  status?: 'active' | 'pending' | 'live' | 'ended';
  limit?: number;
}): Promise<RecordingSessionSummary[]> {
  const qs = new URLSearchParams();
  if (params?.userId) qs.set('userId', params.userId);
  if (params?.status) qs.set('status', params.status);
  if (params?.limit) qs.set('limit', String(params.limit));
  const q = qs.toString();
  return apiClient.get<RecordingSessionSummary[]>(`/v1/admin/recording-sessions${q ? `?${q}` : ''}`);
}

export async function startRecordingSession(
  payload: StartRecordingSessionPayload,
): Promise<RecordingSessionSummary> {
  return apiClient.post<RecordingSessionSummary>('/v1/admin/recording-sessions', payload);
}

export async function revokeRecordingSession(id: string): Promise<RecordingSessionSummary> {
  return apiClient.post<RecordingSessionSummary>(
    `/v1/admin/recording-sessions/${encodeURIComponent(id)}/revoke`,
    {},
  );
}

export async function fetchRecordingClients(): Promise<RecordingClientSummary[]> {
  return apiClient.get<RecordingClientSummary[]>('/v1/admin/recording-clients');
}

export async function createRecordingClient(payload: {
  name: string;
  expiresAt?: string | null;
}): Promise<CreatedRecordingClient> {
  return apiClient.post<CreatedRecordingClient>('/v1/admin/recording-clients', payload);
}

export async function revokeRecordingClient(id: string): Promise<RecordingClientSummary> {
  return apiClient.post<RecordingClientSummary>(
    `/v1/admin/recording-clients/${encodeURIComponent(id)}/revoke`,
    {},
  );
}
