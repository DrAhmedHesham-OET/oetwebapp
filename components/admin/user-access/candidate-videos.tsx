'use client';

import { useState } from 'react';
import { Button } from '@/components/admin/ui/button';
import { InlineAlert } from '@/components/ui/alert';
import { readErrorMessage } from '@/lib/read-error-message';
import type { VideoLibraryHome } from '@/lib/types/videos';
import { fetchUserVisibleVideos } from '@/lib/user-access';

/** What the candidate's Videos page lists right now. Reflects saved access only. */
export function CandidateVideos({ userId }: { userId: string }) {
  const [home, setHome] = useState<VideoLibraryHome | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function load() {
    setLoading(true);
    setError(null);
    try {
      setHome(await fetchUserVisibleVideos(userId));
    } catch (loadError) {
      console.error(loadError);
      setHome(null);
      setError(readErrorMessage(loadError, 'Unable to load this candidate’s videos.'));
    } finally {
      setLoading(false);
    }
  }

  const shelves = home
    ? [...home.categories, { id: 'uncategorized', title: 'Not in a folder', videos: home.uncategorized }].filter(
        (shelf) => shelf.videos.length > 0,
      )
    : [];
  const total = new Set(shelves.flatMap((shelf) => shelf.videos.map((video) => video.id))).size;

  return (
    <section className="space-y-2">
      <h3 className="text-sm font-semibold text-navy">Videos this candidate sees</h3>
      <p className="text-xs text-muted">
        The same list as their Videos page, based on the saved access. Save any change first, then check.
      </p>
      <Button type="button" variant="outline" size="sm" onClick={() => void load()} loading={loading}>
        {home ? 'Check again' : 'Check videos'}
      </Button>
      {error ? (
        <InlineAlert key={error} variant="error">
          {error}
        </InlineAlert>
      ) : null}
      {home && total === 0 ? (
        <InlineAlert variant="warning" title="No videos">
          Check the package and its end date, the registered profession, the Videos module and any manual restriction.
        </InlineAlert>
      ) : null}
      {total > 0 ? (
        <div className="space-y-1 rounded-xl border border-border bg-background-light px-3 py-2">
          <p className="text-sm font-semibold text-navy">
            {total} video{total === 1 ? '' : 's'}
          </p>
          {shelves.map((shelf) => (
            <details key={shelf.id}>
              <summary className="cursor-pointer text-sm text-navy">
                {shelf.title} ({shelf.videos.length})
              </summary>
              <ul className="ml-5 list-disc text-xs text-muted">
                {shelf.videos.map((video) => (
                  <li key={video.id}>{video.title}</li>
                ))}
              </ul>
            </details>
          ))}
        </div>
      ) : null}
    </section>
  );
}
