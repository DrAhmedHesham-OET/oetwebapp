import { apiRequest } from './client';

/**
 * Free Practice Campaign, learner side. One flag: whether the campaign currently covers this account, so a page stops
 * describing a start as paid while the campaign pays for it. Never a count, and the server still decides at every start.
 */
export async function fetchFreePracticeCoverage(): Promise<boolean> {
  const result = await apiRequest<{ covered?: boolean }>('/v1/free-practice/coverage');
  return result?.covered === true;
}
