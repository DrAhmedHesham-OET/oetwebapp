import { apiRequest } from './client';

export interface AdminSearchUser {
  id: string;
  displayName: string;
  email: string;
  role: string;
}

export interface AdminSearchPaper {
  id: string;
  title: string;
  subtestCode: string;
  slug: string;
}

export interface AdminSearchResponse {
  query: string;
  users: AdminSearchUser[];
  papers: AdminSearchPaper[];
}

/** People and content papers matching `q` (GET /v1/admin/search). Each kind is returned only if the caller may read it. */
export function searchAdmin(q: string): Promise<AdminSearchResponse> {
  return apiRequest<AdminSearchResponse>(`/v1/admin/search?q=${encodeURIComponent(q)}`);
}
