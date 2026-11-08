import { apiRequest } from './client';

export interface CampaignCoupon {
  code: string;
  campaignName: string;
}

/**
 * The discount code of the email campaign this browser last clicked. The server remembers the click in a cookie it set itself
 * (an opaque token, never an address in the link) and answers here with the code, or nothing. The code is only a suggestion for
 * the coupon box: the quote prices it on the server and explains in words when it cannot apply. Never throws, because checkout
 * must work exactly as before when there is no campaign.
 */
export async function fetchCampaignCoupon(): Promise<CampaignCoupon | null> {
  try {
    // No retries and a short timeout: a slow or failing lookup must never hold up the first price of an order.
    const result = await apiRequest<CampaignCoupon | undefined>('/v1/billing/campaign-coupon', undefined, { maxRetries: 0, timeoutMs: 4000 });
    return result && typeof result.code === 'string' && result.code.trim() ? result : null;
  } catch {
    return null;
  }
}
