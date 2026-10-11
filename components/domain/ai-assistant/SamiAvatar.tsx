'use client';

import { useState } from 'react';

export interface SamiAvatarProps {
  /** Rendered edge length in px. The avatar is a circle. */
  size?: number;
  className?: string;
  /** Accessible name. Pass `null` when the avatar sits next to the visible name "Sami". */
  title?: string | null;
}

/**
 * Sami, the OET AI Learning Companion: Option A, "Friendly Robot Doctor Mascot" — the approved
 * launcher artwork from the SAMI Final Production Handover & Acceptance Specification (§25),
 * which the specification names as the recommended and default choice.
 *
 * Why Option A and not B: the specification's own reason (clearest at small sizes) is the
 * deciding one here. The launcher renders at 48 px; Option A's head, glasses and headphones
 * stay legible there, while Option B's tablet and richer shading turn to noise.
 *
 * The artwork is a head-and-shoulders crop with a transparent background, shown inside a circle
 * on the theme's lavender so it reads in light and dark mode. `public/sami/sami-mascot.png` is
 * the full-figure version for larger surfaces.
 */
export function SamiAvatar({ size = 40, className = '', title = 'Sami' }: SamiAvatarProps) {
  const [failed, setFailed] = useState(false);

  return (
    <span
      role={title === null ? 'presentation' : 'img'}
      aria-label={title === null ? undefined : title}
      aria-hidden={title === null ? true : undefined}
      style={{ width: size, height: size }}
      className={`inline-flex shrink-0 items-center justify-center overflow-hidden rounded-full bg-lavender ${className}`}
    >
      {failed ? (
        // Artwork unavailable (blocked or missing): a plain "S" keeps the control usable.
        <span className="font-bold text-primary" style={{ fontSize: Math.round(size * 0.45) }}>S</span>
      ) : (
        // eslint-disable-next-line @next/next/no-img-element -- fixed, tiny, same-origin asset
        <img
          src="/sami/sami-avatar-96.png"
          srcSet="/sami/sami-avatar-96.png 1x, /sami/sami-avatar.png 2x"
          alt=""
          width={size}
          height={size}
          decoding="async"
          draggable={false}
          onError={() => setFailed(true)}
          className="h-full w-full object-cover"
        />
      )}
    </span>
  );
}
