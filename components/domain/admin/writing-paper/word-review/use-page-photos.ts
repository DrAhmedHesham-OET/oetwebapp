'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { fetchAuthorizedBlob } from '@/lib/api';
import { writingPaperAdminPageContentPath } from '@/lib/writing/paper-api';

/** One page photograph as fetched: the Blob, or `failed` when it could not be loaded. */
export interface PagePhoto {
  blob: Blob | null;
  failed: boolean;
}

/**
 * The page photographs of one letter, each fetched once through the authorised admin route and kept as a Blob, so several words
 * on the same page share one download. Nothing is copied on the server: the crop is drawn with CSS from this one photograph.
 * Call it with the pages the visible words need; `retry` fetches one page again after a failure.
 */
export function usePagePhotos(attemptId: string, pageIds: string[]) {
  const [photos, setPhotos] = useState<Record<string, PagePhoto>>({});
  const requested = useRef(new Set<string>());
  const alive = useRef(true);
  const wanted = Array.from(new Set(pageIds)).sort().join('|');

  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
    };
  }, []);

  const load = useCallback(
    (pageId: string) => {
      requested.current.add(pageId);
      fetchAuthorizedBlob(writingPaperAdminPageContentPath(attemptId, pageId))
        .then((blob) => {
          if (alive.current) setPhotos((prev) => ({ ...prev, [pageId]: { blob, failed: false } }));
        })
        .catch(() => {
          if (alive.current) setPhotos((prev) => ({ ...prev, [pageId]: { blob: null, failed: true } }));
        });
    },
    [attemptId],
  );

  useEffect(() => {
    for (const pageId of wanted ? wanted.split('|') : []) {
      if (!requested.current.has(pageId)) load(pageId);
    }
  }, [wanted, load]);

  const retry = useCallback(
    (pageId: string) => {
      setPhotos((prev) => {
        const next = { ...prev };
        delete next[pageId];
        return next;
      });
      load(pageId);
    },
    [load],
  );

  return { photos, retry };
}

/** An object URL for a Blob, made when it arrives and revoked when it changes or the component goes away. */
export function useObjectUrl(blob: Blob | null) {
  const [url, setUrl] = useState<string | null>(null);

  useEffect(() => {
    if (!blob) {
      setUrl(null);
      return;
    }
    const created = URL.createObjectURL(blob);
    setUrl(created);
    return () => URL.revokeObjectURL(created);
  }, [blob]);

  return url;
}
