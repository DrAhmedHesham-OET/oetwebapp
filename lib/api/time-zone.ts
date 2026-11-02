import { apiRequest } from './client';

/**
 * The candidate's display time zone (owner handover 2 Nov 2026, section 04). `auto` follows the device each time the app opens
 * (so it follows the candidate when they travel); `manual` is a permanent override. One value per account, shared by the web
 * app and every native app.
 */
export type LearnerTimeZoneMode = 'auto' | 'manual';

export interface LearnerTimeZoneState {
  timeZone: string;
  mode: LearnerTimeZoneMode;
}

export interface LearnerTimeZoneUpdate {
  mode?: LearnerTimeZoneMode;
  /** IANA id of a manual choice, for example Africa/Cairo. */
  timeZone?: string;
  /** What the browser or app reports. Adopted only while the account follows the device. */
  deviceTimeZone?: string;
}

export async function fetchLearnerTimeZone(): Promise<LearnerTimeZoneState> {
  return apiRequest<LearnerTimeZoneState>('/v1/me/time-zone');
}

export async function updateLearnerTimeZone(update: LearnerTimeZoneUpdate): Promise<LearnerTimeZoneState> {
  return apiRequest<LearnerTimeZoneState>('/v1/me/time-zone', {
    method: 'PUT',
    body: JSON.stringify(update),
  });
}
