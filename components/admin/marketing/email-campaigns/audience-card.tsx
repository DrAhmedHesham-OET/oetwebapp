'use client';

import { useState } from 'react';
import { Users } from 'lucide-react';

import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import {
  planEmailCampaignRound,
  type EmailCampaignAudienceCounts,
} from '@/lib/api/admin-email-campaigns';
import { AUDIENCE_OPTIONS, errorMessage, formatNumber } from './shared';

/**
 * The live audience size, on request. It asks the server to work out an "all remaining" round and shows only the counts; nothing is
 * queued or sent. The numbers follow the audience choice saved on the campaign.
 */
export function AudienceCard({
  campaignId,
  audienceMode,
  disabledReason,
}: {
  campaignId: string;
  audienceMode: string;
  disabledReason: string | null;
}) {
  const [counts, setCounts] = useState<EmailCampaignAudienceCounts | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const audience = AUDIENCE_OPTIONS.find((option) => option.value === audienceMode);

  const check = async () => {
    setBusy(true);
    setError(null);
    try {
      const plan = await planEmailCampaignRound(campaignId, { mode: 'next', all: true });
      setCounts(plan.counts);
    } catch (err) {
      setError(errorMessage(err, 'The audience size could not be worked out.'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Card>
      <CardHeader>
        <CardTitle>Audience now</CardTitle>
        <Button
          type="button"
          size="sm"
          variant="secondary"
          loading={busy}
          loadingText="Counting..."
          disabled={disabledReason !== null}
          startIcon={<Users className="h-3.5 w-3.5" />}
          onClick={() => void check()}
        >
          Check audience size
        </Button>
      </CardHeader>
      <CardContent className="space-y-3">
        <p className="text-xs text-admin-fg-muted">
          Audience on this campaign: {audience?.title ?? audienceMode}. {disabledReason ?? 'Counts are worked out on the server when you press the button; nothing is sent.'}
        </p>
        {error ? (
          <p role="alert" className="text-sm text-[var(--admin-danger)]">
            {error}
          </p>
        ) : null}
        {counts ? (
          <dl className="grid grid-cols-2 gap-3 sm:grid-cols-4">
            <div>
              <dt className="text-xs text-admin-fg-muted">Can be emailed now</dt>
              <dd className="text-lg font-semibold tabular-nums text-admin-fg-strong">{formatNumber(counts.eligible)}</dd>
            </div>
            <div>
              <dt className="text-xs text-admin-fg-muted">Ticked the marketing box</dt>
              <dd className="text-lg font-semibold tabular-nums text-admin-fg-strong">{formatNumber(counts.optedInEligible)}</dd>
            </div>
            <div>
              <dt className="text-xs text-admin-fg-muted">Already targeted</dt>
              <dd className="text-lg font-semibold tabular-nums text-admin-fg-strong">{formatNumber(counts.previouslyTargeted)}</dd>
            </div>
            <div>
              <dt className="text-xs text-admin-fg-muted">Still to reach</dt>
              <dd className="text-lg font-semibold tabular-nums text-admin-fg-strong">{formatNumber(counts.remaining)}</dd>
            </div>
          </dl>
        ) : null}
      </CardContent>
    </Card>
  );
}
