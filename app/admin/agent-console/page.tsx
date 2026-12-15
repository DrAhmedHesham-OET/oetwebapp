'use client';

import { useState } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { History as HistoryIcon, Plus } from 'lucide-react';
import { AdminOperationsLayout } from '@/components/admin/layout/admin-operations-layout';
import { Button, buttonClassName } from '@/components/ui/button';
import { ConsoleStatusStrip } from '@/components/admin/agent-console/ConsoleStatusStrip';
import { NewSessionDialog } from '@/components/admin/agent-console/NewSessionDialog';
import { useOwnerAgentConsole } from '@/components/admin/agent-console/OwnerAgentConsoleShell';
import { SessionsList } from '@/components/admin/agent-console/SessionsList';
import { SystemApprovalQueue } from '@/components/admin/agent-console/SystemApprovalQueue';
import { QaFixQueue } from '@/components/admin/agent-console/QaFixQueue';

export default function AgentConsolePage() {
  const router = useRouter();
  const consoleState = useOwnerAgentConsole();
  const [creating, setCreating] = useState(false);
  const engines = consoleState.status?.engines ?? null;
  const blocked = Boolean(consoleState.status?.killed || consoleState.status?.draining);

  return (
    <AdminOperationsLayout
      title="Agent Console"
      eyebrow="Owner only"
      description="Claude Code, Codex and OpenCode working on the production project. Every action is audited."
      actions={
        <div className="flex flex-wrap gap-2">
          <Button variant="primary" size="sm" onClick={() => setCreating(true)} disabled={!engines || blocked}>
            <Plus className="h-4 w-4" aria-hidden="true" /> New session
          </Button>
          <Link href="/admin/agent-console/history" className={buttonClassName({ variant: 'outline', size: 'sm' })}>
            <HistoryIcon className="h-4 w-4" aria-hidden="true" /> History
          </Link>
        </div>
      }
      kpis={
        <ConsoleStatusStrip
          status={consoleState.status}
          unlockExpiresAt={consoleState.unlock.expiresAt}
          onLockNow={consoleState.lockConsole}
          statusError={consoleState.statusError}
          leaseExpiresAt={consoleState.leaseExpiresAt}
          leaseError={consoleState.leaseError}
          onKillSwitch={consoleState.killSwitch}
          onApplyUpdate={consoleState.applyUpdate}
          onResume={consoleState.resume}
        />
      }
    >
      <div className="space-y-6">
        <SystemApprovalQueue enabled={consoleState.unlocked} statusApprovals={consoleState.status?.systemApprovals ?? null} />
        {consoleState.unlocked && <QaFixQueue />}

        <section aria-labelledby="owner-agent-sessions" className="space-y-2">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <h2 id="owner-agent-sessions" className="text-sm font-semibold text-admin-fg-strong">
              Sessions
            </h2>
            <label className="inline-flex items-center gap-2 text-xs text-admin-fg-muted">
              <input
                type="checkbox"
                checked={consoleState.includeArchived}
                onChange={(event) => consoleState.setIncludeArchived(event.target.checked)}
              />
              Show archived
            </label>
          </div>
          <SessionsList
            sessions={consoleState.sessions}
            loading={consoleState.sessionsState === 'loading'}
            error={consoleState.sessionsError}
            onCreate={engines && !blocked ? () => setCreating(true) : undefined}
          />
        </section>
      </div>

      <NewSessionDialog
        open={creating}
        engines={engines}
        onClose={() => setCreating(false)}
        onCreate={consoleState.createSession}
        onCreated={(session) => {
          setCreating(false);
          router.push(`/admin/agent-console/${encodeURIComponent(session.id)}`);
        }}
      />
    </AdminOperationsLayout>
  );
}
