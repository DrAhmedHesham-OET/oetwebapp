'use client';

import { useState } from 'react';
import { Button } from '@/components/admin/ui/button';
import { aiCommandCentreApi } from '@/lib/api/ai-command-centre';
import { Notice, errorText } from './shared';

interface Props {
  versionId: string;
  /** Called after the review was stopped, so the screen reloads the version (it is "code validated" again). */
  onStopped: () => void;
}

/** For a version that shows "in review" while nothing is happening (for example after a release restarted the worker): stops that review and puts the version
 *  back to "code validated", so a review can be started again at once. The stopped run stays in the history with who stopped it. Content Editor only. */
export default function StopReviewButton({ versionId, onStopped }: Props) {
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);

  async function stop() {
    if (!window.confirm('Stop this review? The version goes back to "code validated" so you can start a review again. Nothing the stopped review might still produce is saved.')) return;
    setBusy(true);
    setMessage(null);
    try {
      await aiCommandCentreApi.stopReview(versionId, 'Stopped from the factory screen');
      setMessage({ tone: 'ok', text: 'The review was stopped. The automatic checks still stand: press Start review on this screen to run it again.' });
      onStopped();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="flex flex-wrap items-center gap-2">
      <Button size="sm" variant="outline" loading={busy} disabled={busy} onClick={() => void stop()} title="Use this when the review shows 'in review' but nothing is happening.">
        Stop this review
      </Button>
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
    </div>
  );
}
