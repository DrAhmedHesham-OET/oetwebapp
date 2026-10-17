'use client';

import { createContext, useContext } from 'react';
import type { AdminPage } from '@/lib/admin/registry';

/** Pages the signed-in admin may open (already permission- and owner-filtered by app/admin/layout.tsx). */
const AdminVisiblePagesContext = createContext<readonly AdminPage[]>([]);

export const AdminVisiblePagesProvider = AdminVisiblePagesContext.Provider;

export function useAdminVisiblePages(): readonly AdminPage[] {
  return useContext(AdminVisiblePagesContext);
}
