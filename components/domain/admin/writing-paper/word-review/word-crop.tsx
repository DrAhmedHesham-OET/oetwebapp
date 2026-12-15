'use client';

/* eslint-disable @next/next/no-img-element -- the page photograph is an authorised blob: URL, which next/image cannot optimise */

import { useState } from 'react';
import { Button } from '@/components/admin/ui/button';
import { Skeleton } from '@/components/admin/ui/skeleton';
import type { WordReviewItemDto, WordReviewPageRef } from '@/lib/writing/word-review-types';
import { useObjectUrl, type PagePhoto } from './use-page-photos';

/** [ymin, xmin, ymax, xmax] on the 0-1000 grid of the page photograph. */
type Box = number[];

const FULL_PAGE: Box = [0, 0, 1000, 1000];
/** The tallest a crop is drawn, so a full page or a tall region never pushes the controls off the screen. */
const MAX_HEIGHT_REM = 40;

const clamp = (value: number) => Math.min(1000, Math.max(0, value));

function isBox(value: number[] | null | undefined): value is Box {
  return Array.isArray(value)
    && value.length === 4
    && value.every((n) => Number.isFinite(n))
    && value[2] > value[0]
    && value[3] > value[1];
}

/** The word's own area with some of the writing around it, so the owner sees the word in its line. */
function paddedRegion([y0, x0, y1, x1]: Box): Box {
  const padX = Math.max((x1 - x0) * 0.5, 40);
  const padY = Math.max(y1 - y0, 25);
  return [clamp(y0 - padY), clamp(x0 - padX), clamp(y1 + padY), clamp(x1 + padX)];
}

/**
 * What to show for a word: the whole page on request (or when its position is not known), the server's wider area after
 * "Show wider crop", otherwise the word with a little of its surroundings.
 */
export function cropRegion(item: WordReviewItemDto, showFullPage: boolean): Box | null {
  if (showFullPage || !isBox(item.box)) return null;
  if (item.wideSteps > 0 && isBox(item.wideBox)) {
    const wide = item.wideBox.map(clamp);
    if (isBox(wide)) return wide;
  }
  return paddedRegion(item.box);
}

export interface WordCropProps {
  item: WordReviewItemDto;
  page: WordReviewPageRef | null;
  photo: PagePhoto | undefined;
  showFullPage: boolean;
  onRetryPhoto: () => void;
}

/**
 * The enlarged crop of one word, drawn with CSS only: a frame that clips the photograph (scaled and moved so the chosen
 * region fills it) and, when the word can be placed inside its line, a thin dashed outline over its estimated area. The
 * outline is never filled, so the handwriting stays readable, and it is labelled approximate: the stored position is a
 * line, so a box on the word itself is an estimate. No copy of the photograph is ever made.
 */
export function WordCrop({ item, page, photo, showFullPage, onRetryPhoto }: WordCropProps) {
  const url = useObjectUrl(photo?.blob ?? null);
  const [naturalRatio, setNaturalRatio] = useState<number | null>(null);

  const line = isBox(item.box) ? item.box : null;
  const word = line && isBox(item.wordBox) ? item.wordBox : null;
  const region = cropRegion(item, showFullPage) ?? FULL_PAGE;
  const pageRatio = page?.width && page.height ? page.width / page.height : null;
  // The photograph itself says its shape once it has loaded; the stored size is only the first guess.
  const ratio = naturalRatio ?? pageRatio ?? 0.75;

  const [y0, x0, y1, x1] = region;
  const regionWidth = (x1 - x0) / 1000;
  const regionHeight = (y1 - y0) / 1000;
  const aspect = (regionWidth * ratio) / regionHeight;

  const frame = 'relative w-full overflow-hidden rounded-admin border border-admin-border bg-admin-bg-subtle';
  const frameStyle = { aspectRatio: aspect, maxWidth: `calc(${MAX_HEIGHT_REM}rem * ${aspect})` };

  if (!item.pageId && !page) {
    return <p className="text-sm text-admin-fg-muted">No page photograph is attached to this word.</p>;
  }

  if (photo?.failed) {
    return (
      <div className="space-y-2" role="alert">
        <p className="text-sm text-danger-strong">The page photograph could not be loaded.</p>
        <Button variant="outline" size="sm" onClick={onRetryPhoto}>Try again</Button>
      </div>
    );
  }

  if (!url) {
    return (
      <div className={frame} style={frameStyle} aria-busy="true">
        <Skeleton className="absolute inset-0 h-full w-full" />
        <span className="sr-only">Loading the page photograph</span>
      </div>
    );
  }

  if (page?.contentType === 'application/pdf') {
    return (
      <a
        href={url}
        target="_blank"
        rel="noopener noreferrer"
        className="text-sm font-medium text-[var(--admin-primary)] underline underline-offset-4"
      >
        Open page {page.pageNo} (PDF) in a new tab
      </a>
    );
  }

  return (
    <figure className="space-y-1.5">
      <div className={frame} style={frameStyle}>
        <img
          src={url}
          alt={line ? `Page ${item.page}, enlarged around the line with the word to decide` : `Page ${item.page}`}
          draggable={false}
          onLoad={(event) => {
            const { naturalWidth, naturalHeight } = event.currentTarget;
            if (naturalWidth > 0 && naturalHeight > 0) setNaturalRatio(naturalWidth / naturalHeight);
          }}
          className="absolute block h-auto max-w-none select-none"
          style={{
            width: `${100 / regionWidth}%`,
            left: `${-(x0 / (x1 - x0)) * 100}%`,
            top: `${-(y0 / (y1 - y0)) * 100}%`,
          }}
        />
        {word ? (
          <span
            aria-hidden="true"
            className="pointer-events-none absolute rounded-sm border border-dashed border-[var(--admin-primary)] shadow-[0_0_0_1px_rgba(255,255,255,0.7)]"
            style={{
              left: `${((word[1] - x0) / (x1 - x0)) * 100}%`,
              top: `${((word[0] - y0) / (y1 - y0)) * 100}%`,
              width: `${((word[3] - word[1]) / (x1 - x0)) * 100}%`,
              height: `${((word[2] - word[0]) / (y1 - y0)) * 100}%`,
              minWidth: 6,
              minHeight: 6,
            }}
          />
        ) : null}
      </div>
      <figcaption className="text-xs text-admin-fg-muted">
        {word
          ? 'Approximate position: the dashed outline estimates where the word sits on its line.'
          : line
            ? 'Showing the line the word is on. Its exact place in the line is not known, so no outline is drawn.'
            : 'Position not known: showing the whole page.'}
      </figcaption>
    </figure>
  );
}
