'use client';

import type { ReactNode } from 'react';

import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';

export interface UserDetailTab {
  id: string;
  label: string;
  /** Set false to leave the tab out (for example, Access on an account that has no packages). */
  show?: boolean;
  content: ReactNode;
}

/**
 * `HubTabs` (`?tab=`) for a record page whose sections share state in the parent. Every panel
 * stays mounted and the inactive ones are only hidden, so a half-typed credit adjustment or
 * access draft survives a visit to another tab and nothing refetches.
 */
export function UserDetailTabs({ tabs }: { tabs: UserDetailTab[] }) {
  const visible = tabs.filter((tab) => tab.show !== false);
  const hubTabs: HubTab[] = visible.map((tab) => ({
    id: tab.id,
    label: tab.label,
    render: () => (
      <>
        {visible.map((panel) => (
          <div key={panel.id} hidden={panel.id !== tab.id}>
            {panel.content}
          </div>
        ))}
      </>
    ),
  }));
  return <HubTabs tabs={hubTabs} param="tab" />;
}
