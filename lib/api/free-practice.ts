import { apiRequest } from './client';

/**
 * Free Practice Campaign, learner side. Flags only, never a count: whether the campaign currently covers this account (so a page
 * stops describing a start as paid while the campaign pays for it) and whether the separate Free Mock Sample cards stand down
 * because the campaign pool is the only free allowance. The server still decides at every start.
 */
export interface FreePracticeCoverageState {
  covered: boolean;
  samplesStandDown: boolean;
}

export async function fetchFreePracticeCoverageState(): Promise<FreePracticeCoverageState> {
  const result = await apiRequest<{ covered?: boolean; samplesStandDown?: boolean }>('/v1/free-practice/coverage');
  return { covered: result?.covered === true, samplesStandDown: result?.samplesStandDown === true };
}

export async function fetchFreePracticeCoverage(): Promise<boolean> {
  return (await fetchFreePracticeCoverageState()).covered;
}
