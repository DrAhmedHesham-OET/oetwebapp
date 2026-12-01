/**
 * Ads funnel report (owner spec v1.2, 1 Dec 2026, page 15; docs/ADS-FUNNEL-2026-12-01.md).
 * Aggregated, privacy-safe funnel for orders placed from the ads page. Same permission as the
 * Marketing Analytics agency reports (`marketing:analytics_read`); no names, emails, ids or receipts.
 */
import { apiRequest } from './client';

export type AdsFunnelGroupBy = 'campaign' | 'source' | 'none';

export interface AdsFunnelStage {
  key: string;
  label: string;
  count: number;
  /** Percent of the previous stage, or null when the previous stage is zero (or this is the first stage). */
  rateOfPrevious: number | null;
  note: string | null;
}

export interface AdsFunnelRevenue {
  currency: string;
  orders: number;
  amount: number;
}

export interface AdsFunnelReceipts {
  uploaded: number;
  approved: number;
  rejected: number;
  pending: number;
}

export interface AdsFunnelGroup {
  key: string;
  stages: AdsFunnelStage[];
  receipts: AdsFunnelReceipts;
  heldForSetup: number;
  revenue: AdsFunnelRevenue[];
}

export interface AdsFunnelReport {
  from: string;
  to: string;
  timezone: string;
  groupBy: AdsFunnelGroupBy;
  minGroup: number;
  generatedAt: string;
  totals: AdsFunnelGroup;
  groups: AdsFunnelGroup[];
  mergedGroups: number;
  browserEventsNote: string;
  notes: string[];
}

export function fetchAdsFunnelReport(params: { from?: string; to?: string; groupBy?: AdsFunnelGroupBy }): Promise<AdsFunnelReport> {
  const query = new URLSearchParams();
  if (params.from) query.set('from', params.from);
  if (params.to) query.set('to', params.to);
  if (params.groupBy) query.set('groupBy', params.groupBy);
  const suffix = query.toString();
  return apiRequest<AdsFunnelReport>(`/v1/admin/marketing-analytics/ads-funnel${suffix ? `?${suffix}` : ''}`, { method: 'GET', cache: 'no-store' });
}
