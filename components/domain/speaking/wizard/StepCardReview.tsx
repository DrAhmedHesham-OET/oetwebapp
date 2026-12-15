'use client';

/**
 * Card wizard — step 6: review & publish.
 * Read-only recap, a readiness checklist (hard rule: interlocutor script;
 * soft rules: tasks/criteria/fields), and the publish action.
 */

import { useState } from 'react';
import { useRouter } from 'next/navigation';
import { Archive, Check, Copy, Eye, X, AlertTriangle, ExternalLink } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Badge } from '@/components/ui/badge';
import { InlineAlert } from '@/components/ui/alert';
import { useAdminWizard } from '@/components/domain/wizard/useAdminWizard';
import {
  adminArchiveRolePlayCard,
  adminDuplicateRolePlayCard,
  adminPublishRolePlayCard,
  type RolePlayCardDetail,
} from '@/lib/api/speaking-role-play-cards';
import { buildCardStepHref } from './card-wizard-config';
import { getCardReadiness } from './use-card-readiness';

export function StepCardReview() {
  const wizard = useAdminWizard<RolePlayCardDetail>();
  const router = useRouter();
  const card = wizard.entity;
  const readiness = getCardReadiness(card);

  const [publishing, setPublishing] = useState(false);
  const [busy, setBusy] = useState<'archive' | 'duplicate' | null>(null);
  const [error, setError] = useState<string | null>(null);

  const status = (card.status ?? '').toLowerCase();
  const isPublished = status === 'published';
  const isArchived = status === 'archived';

  async function handlePublish() {
    setPublishing(true);
    setError(null);
    try {
      await adminPublishRolePlayCard(card.cardId);
      await wizard.refresh();
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Could not publish this card.');
    } finally {
      setPublishing(false);
    }
  }

  async function handleArchive() {
    if (!window.confirm('Archive this card? Archived cards are read-only.')) return;
    setBusy('archive');
    setError(null);
    try {
      await adminArchiveRolePlayCard(card.cardId);
      await wizard.refresh();
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Could not archive this card.');
    } finally {
      setBusy(null);
    }
  }

  async function handleDuplicate() {
    setBusy('duplicate');
    setError(null);
    try {
      const copy = await adminDuplicateRolePlayCard(card.cardId);
      router.push(buildCardStepHref(copy.cardId, 'classification'));
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Could not duplicate this card.');
      setBusy(null);
    }
  }

  const summary: Array<{ label: string; value: string }> = [
    { label: 'Scenario', value: card.scenarioTitle || 'Not set' },
    { label: 'Profession', value: card.professionId || 'Not set' },
    { label: 'Category', value: card.primaryCategory || 'Other Cards' },
    { label: 'Setting', value: card.setting || 'Not set' },
    { label: 'Tasks', value: String((card.tasks ?? []).filter((t) => t.trim()).length) },
    { label: 'Criteria', value: String((card.criteriaFocus ?? []).length) },
  ];

  return (
    <div className="space-y-5">
      <header className="flex flex-wrap items-center justify-between gap-2">
        <div className="space-y-1">
          <h2 className="text-lg font-bold text-navy">Review &amp; publish</h2>
          <p className="text-sm text-muted">Confirm the card is complete, then publish it for learners.</p>
        </div>
        <Badge variant={isPublished ? 'success' : 'muted'}>{card.status}</Badge>
      </header>

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

      <div className="grid gap-2 rounded-2xl border border-border bg-background-light p-4 sm:grid-cols-2 lg:grid-cols-3">
        {summary.map((s) => (
          <div key={s.label}>
            <p className="tile-label text-muted">{s.label}</p>
            <p className="truncate text-sm text-navy">{s.value}</p>
          </div>
        ))}
      </div>

      <div className="space-y-2 rounded-2xl border border-border bg-surface p-4">
        <p className="text-sm font-bold text-navy">Publish readiness</p>
        <ul className="space-y-1.5">
          {readiness.items.map((item) => (
            <li key={item.label} className="flex items-center gap-2 text-sm">
              {item.ok ? (
                <Check className="h-4 w-4 text-success-strong" />
              ) : item.hard ? (
                <X className="h-4 w-4 text-danger-strong" />
              ) : (
                <AlertTriangle className="h-4 w-4 text-warning-strong" />
              )}
              <span className={item.ok ? 'text-navy' : item.hard ? 'text-danger-strong' : 'text-warning-strong'}>
                {item.label}
                {!item.ok && !item.hard ? ' (recommended)' : ''}
              </span>
            </li>
          ))}
        </ul>
      </div>

      {isPublished ? (
        <InlineAlert variant="success">
          This card is published and visible to learners.
        </InlineAlert>
      ) : isArchived ? (
        <InlineAlert variant="warning">This card is archived and read-only.</InlineAlert>
      ) : (
        <div className="flex flex-wrap items-center gap-3 border-t border-border pt-4">
          <Button
            variant="primary"
            onClick={() => void handlePublish()}
            loading={publishing}
            disabled={publishing || !wizard.canPublish || !readiness.hardReady}
            title={readiness.hardReady ? 'Publish card' : 'Add an interlocutor script before publishing'}
          >
            Publish card
          </Button>
          {!wizard.canPublish ? (
            <span className="text-xs text-muted">You do not have publish permission.</span>
          ) : !readiness.hardReady ? (
            <span className="text-xs text-warning-strong">Add the interlocutor script (step 4) to enable publishing.</span>
          ) : null}
        </div>
      )}

      <div className="flex flex-wrap items-center gap-2">
        <Button variant="secondary" size="sm" onClick={() => router.push(`/admin/speaking/card-preview/${encodeURIComponent(card.cardId)}`)}>
          <Eye className="mr-1 h-4 w-4" /> Preview as learner / tutor
        </Button>
        <Button variant="secondary" size="sm" onClick={() => void handleDuplicate()} loading={busy === 'duplicate'} disabled={busy !== null}>
          <Copy className="mr-1 h-4 w-4" /> Duplicate
        </Button>
        {!isArchived ? (
          <Button variant="secondary" size="sm" onClick={() => void handleArchive()} loading={busy === 'archive'} disabled={busy !== null}>
            <Archive className="mr-1 h-4 w-4" /> Archive
          </Button>
        ) : null}
        <Button variant="ghost" size="sm" onClick={() => router.push('/admin/speaking')}>
          <ExternalLink className="mr-1 h-4 w-4" /> Back to Speaking hub
        </Button>
      </div>
    </div>
  );
}
