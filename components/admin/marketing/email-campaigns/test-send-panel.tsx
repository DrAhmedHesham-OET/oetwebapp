'use client';

import { useState } from 'react';
import { Mail } from 'lucide-react';

import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { Input } from '@/components/admin/ui/input';
import { toast } from '@/components/ui/toaster';
import { sendEmailCampaignTest, type EmailCampaignView } from '@/lib/api/admin-email-campaigns';
import { errorMessage, formatLondon, maskEmail } from './shared';

const CHECKLIST = [
  'Open the received test in Gmail AND in Outlook, and on a phone.',
  'Check the button opens the right page and the code (if any) is shown.',
  'Check the sender name and address look right.',
  'Check that NO provider logo or branding appears anywhere in the email.',
];

/**
 * Sends the SAVED campaign to one address. A real send is only possible after a test of the current version, so any edit that changes
 * what the recipient sees makes the earlier test out of date.
 */
export function TestSendPanel({
  campaign,
  dirty,
  canWrite,
  onSent,
}: {
  campaign: EmailCampaignView | null;
  dirty: boolean;
  canWrite: boolean;
  onSent: (view: EmailCampaignView) => void;
}) {
  const [to, setTo] = useState('');
  const [sending, setSending] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const blockedReason = !campaign
    ? 'Save the campaign first: the test email uses the saved version.'
    : dirty
      ? 'You have unsaved changes. Save first: the test email uses the saved version.'
      : null;

  const send = async () => {
    if (!campaign) return;
    setSending(true);
    setError(null);
    try {
      const view = await sendEmailCampaignTest(campaign.id, to);
      onSent(view);
      toast.success(`Test email sent to ${maskEmail(view.lastTestTo)}. Open it and check it.`, { id: `email-campaign-test-${campaign.id}` });
    } catch (err) {
      setError(errorMessage(err, 'The test email could not be sent.'));
    } finally {
      setSending(false);
    }
  };

  return (
    <Card>
      <CardHeader>
        <CardTitle>Test email</CardTitle>
      </CardHeader>
      <CardContent className="space-y-3">
        <p className="text-sm" role="status">
          {campaign?.testCurrent ? (
            <span className="text-[var(--admin-success)]">
              Test of this version sent to {maskEmail(campaign.lastTestTo)} on {formatLondon(campaign.lastTestAt)}.
            </span>
          ) : campaign?.lastTestAt ? (
            <span className="text-[var(--admin-warning)]">
              The last test ({formatLondon(campaign.lastTestAt)}) was for an older version. Editing changes invalidate it: send a new test.
            </span>
          ) : (
            <span className="text-admin-fg-muted">No test of this version yet. Editing changes invalidate it.</span>
          )}
        </p>

        <Input
          label="Send the test to"
          type="email"
          placeholder="Leave blank to send it to your own address"
          hint="Test emails always work, even while real sending is switched off. They never reach candidates."
          value={to}
          disabled={!canWrite || sending}
          onChange={(event) => setTo(event.target.value)}
        />

        <div className="flex flex-wrap items-center gap-3">
          <Button
            type="button"
            variant="secondary"
            startIcon={<Mail className="h-4 w-4" />}
            loading={sending}
            loadingText="Sending..."
            disabled={!canWrite || blockedReason !== null}
            onClick={() => void send()}
          >
            Send test email
          </Button>
          {blockedReason ? <span className="text-xs text-admin-fg-muted">{blockedReason}</span> : null}
        </div>

        {error ? (
          <p role="alert" className="text-sm text-[var(--admin-danger)]">
            {error}
          </p>
        ) : null}

        <ul className="list-disc space-y-1 pl-5 text-xs text-admin-fg-muted">
          {CHECKLIST.map((item) => (
            <li key={item}>{item}</li>
          ))}
        </ul>
      </CardContent>
    </Card>
  );
}
