'use client';

import { useEffect, useState } from 'react';
import { apiClient } from '@/lib/api';

export const qa = '/v1/admin/qa';
export type Tab = 'pending' | 'running' | 'completed';
export type QaRow = {
  id: string; title: string; area: string; author: string; created: string; ended?: string;
  progress: string; state: string; sha?: string; total: number; started?: string;
};
export type QaList = {
  counts: Record<Tab, number> & { runner?: string }; rows: QaRow[]; paused: boolean;
};
export type Check = {
  view: string; step: string; expected?: string; actual?: string; quote?: string; result?: string;
};
export type QaDetail = QaRow & {
  instructions: string; started?: string; decided?: string; release?: string; attempts: number;
  model?: string; effort?: string; checks: Check[]; images: string[]; parent?: string;
  originFix?: string; fix?: string; session?: string;
};

export function useQaCount(owner: boolean) {
  const [count, setCount] = useState(0);
  useEffect(() => {
    if (!owner) return;
    let alive = true;
    const refresh = () => {
      if (document.hidden) return;
      void apiClient.get<number>(qa + '/count').then(n => { if (alive) setCount(n); }).catch(() => {});
    };
    refresh();
    const timer = window.setInterval(refresh, 60000);
    window.addEventListener('qa-change', refresh);
    return () => {
      alive = false;
      window.clearInterval(timer);
      window.removeEventListener('qa-change', refresh);
    };
  }, [owner]);
  return owner ? count : 0;
}
