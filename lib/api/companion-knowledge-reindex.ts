import { apiClient } from '@/lib/api';

/**
 * Admin-only rebuild of the Sami knowledge corpus (POST /v1/admin/companion/knowledge/reindex). Writes the approved
 * corpus and may call the embedding provider, so it is audited server-side. Needed after the support-knowledge or
 * platform-map chunk text changes: the indexers create a new source version only when this runs.
 */
export interface CompanionReindexResult {
  sourcesWritten: number;
  chunksWritten: number;
  chunksUnchanged: number;
  chunksEmbedded: number;
  warnings: string[];
}

export function reindexCompanionKnowledge(): Promise<CompanionReindexResult> {
  return apiClient.post<CompanionReindexResult>('/v1/admin/companion/knowledge/reindex', { embed: true });
}
