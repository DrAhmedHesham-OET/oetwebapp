'use client';

import { createContext, useContext, type ReactNode } from 'react';

/**
 * Set by a hub tab that renders an existing page as its content. Inside it the page
 * keeps its tables, forms and action buttons, but drops what the hub already shows:
 * the title, breadcrumbs, intro text, page padding and skip link.
 */
const EmbeddedContext = createContext(false);

export function EmbeddedProvider({ children }: { children: ReactNode }) {
  return <EmbeddedContext.Provider value>{children}</EmbeddedContext.Provider>;
}

export function useEmbedded(): boolean {
  return useContext(EmbeddedContext);
}
