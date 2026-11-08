import { useEffect, useState } from 'react';

import { fetchEmailCampaignPosterDataUrl } from '@/lib/api/admin-email-campaigns';

// A handful of posters at most: the cache only saves a second download when the admin edits the text beside an unchanged poster.
const MAX_CACHED = 4;
const cache = new Map<string, string>();

/**
 * The poster as a data address, for the editor thumbnail and the preview. The poster file lives on the API address, which the
 * Web App's content security policy does not allow as an image source, so it is read through the API client instead.
 * `failed` is true when it could not be read; the email itself still carries the normal address.
 */
export function usePosterDataUrl(imageUrl: string | null): { dataUrl: string | null; failed: boolean } {
  const [outcome, setOutcome] = useState<{ source: string; failed: boolean } | null>(null);
  const cached = imageUrl ? cache.get(imageUrl) ?? null : null;

  useEffect(() => {
    if (!imageUrl || cache.has(imageUrl)) return;
    let cancelled = false;
    fetchEmailCampaignPosterDataUrl(imageUrl)
      .then((dataUrl) => {
        if (cache.size >= MAX_CACHED) {
          const oldest = cache.keys().next().value;
          if (oldest !== undefined) cache.delete(oldest);
        }
        cache.set(imageUrl, dataUrl);
        if (!cancelled) setOutcome({ source: imageUrl, failed: false });
      })
      .catch(() => {
        if (!cancelled) setOutcome({ source: imageUrl, failed: true });
      });
    return () => {
      cancelled = true;
    };
  }, [imageUrl]);

  if (cached) return { dataUrl: cached, failed: false };
  return { dataUrl: null, failed: Boolean(imageUrl && outcome?.source === imageUrl && outcome.failed) };
}
