import { apiClient } from '@/lib/api';

/**
 * Typed client for the Sami knowledge-corpus governance surface
 * (`/v1/admin/companion/knowledge`): the asset register and the F-028
 * effective-dated override audit view.
 *
 * Mirrors `CompanionKnowledgeAdminEndpoints` in the API (camelCase JSON). Every
 * call is admin-only (AdminAiConfig) and read-only on this surface: approving
 * and retiring happen through the governed acts, which write audit events this
 * client only reads back.
 */

const BASE = '/v1/admin/companion/knowledge';

/** One ingested source in the asset register (Manifest §7), with its effective window. */
export interface CompanionSourceAsset {
  sourceKey: string;
  sourceType: string;
  title: string;
  authority: string;
  state: string;
  version: string;
  professionId: string | null;
  subtestCode: string | null;
  requiredEntitlementScope: string | null;
  packageScope: string | null;
  isProprietary: boolean;
  approvedByUserId: string | null;
  approvedAt: string | null;
  approvalReason: string | null;
  retirementReason: string | null;
  verifiedByUserId: string | null;
  verifiedAt: string | null;
  sourceUrl: string | null;
  storageLocator: string | null;
  superseded: boolean;
  effectiveFrom: string | null;
  effectiveTo: string | null;
  effectiveNow: boolean;
}

/** A deliberate exclusion from the corpus, with its reason. */
export interface CompanionNotIngestedAsset {
  asset: string;
  reason: string;
}

export interface CompanionAssetRegisterResponse {
  ingested: CompanionSourceAsset[];
  notIngested: CompanionNotIngestedAsset[];
}

/** F-028 — one version row of a source in the override audit view. */
export interface CompanionSourceVersion {
  id: string;
  version: string;
  state: string;
  authority: string;
  effectiveFrom: string | null;
  effectiveTo: string | null;
  effectiveNow: boolean;
  approvedByUserId: string | null;
  approvedAt: string | null;
  approvalReason: string | null;
  retirementReason: string | null;
  verifiedByUserId: string | null;
  verifiedAt: string | null;
  supersededBySourceId: string | null;
  /** Resolved `sourceKey@version` of the version that replaced this one. */
  supersededBy: string | null;
  createdAt: string;
  updatedAt: string;
}

/** One governance act recorded against a source key. */
export interface CompanionSourceAuditEvent {
  occurredAt: string;
  action: string;
  actorId: string;
  actorName: string;
  details: string;
}

export interface CompanionSourceHistoryResponse {
  sourceKey: string;
  versions: CompanionSourceVersion[];
  events: CompanionSourceAuditEvent[];
  note: string;
}

export function fetchCompanionKnowledgeAssets(): Promise<CompanionAssetRegisterResponse> {
  return apiClient.get<CompanionAssetRegisterResponse>(`${BASE}/assets`);
}

/** 404 `unknown_source` when the source key does not exist. */
export function fetchCompanionSourceHistory(
  sourceKey: string,
  limit = 50,
): Promise<CompanionSourceHistoryResponse> {
  return apiClient.get<CompanionSourceHistoryResponse>(
    `${BASE}/sources/${encodeURIComponent(sourceKey)}/history?limit=${limit}`,
  );
}
