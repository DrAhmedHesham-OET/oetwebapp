import { useCallback, useEffect, useState } from 'react';

import { fetchEmailCampaignReadiness, type EmailCampaignReadiness } from '@/lib/api/admin-email-campaigns';
import { errorMessage } from './shared';

/** Loads the sending readiness once (switches, sender, provider allowance) and lets the screen reload it. */
export function useEmailCampaignReadiness() {
  const [readiness, setReadiness] = useState<EmailCampaignReadiness | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const reload = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setReadiness(await fetchEmailCampaignReadiness());
    } catch (err) {
      setError(errorMessage(err, 'The sending readiness could not be loaded.'));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void reload();
  }, [reload]);

  return { readiness, loading, error, reload };
}
