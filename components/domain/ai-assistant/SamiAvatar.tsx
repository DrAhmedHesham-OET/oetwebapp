'use client';

import { useId } from 'react';

export interface SamiAvatarProps {
  /** Rendered edge length in px. The artwork is a square. */
  size?: number;
  className?: string;
  /** Accessible name. Pass `null` when the avatar sits next to the visible name "Sami". */
  title?: string | null;
}

/**
 * Sami, the OET AI Learning Companion: a friendly male doctor-robot — head mirror,
 * stethoscope and white coat — drawn on the platform's violet so it sits in the existing
 * interface instead of looking pasted on.
 *
 * One inline SVG rather than a raster file: it stays crisp at the 28–48 px sizes it is used
 * at, follows the theme through the `--color-*` tokens, and adds no request. When the final
 * brand artwork is supplied, replace the body of this component (or render an <img> of it);
 * every call site only depends on this component's props.
 */
export function SamiAvatar({ size = 40, className, title = 'Sami' }: SamiAvatarProps) {
  const uid = useId().replace(/:/g, '');
  const bg = `sami-bg-${uid}`;

  return (
    <svg
      viewBox="0 0 64 64"
      width={size}
      height={size}
      className={className}
      role={title === null ? 'presentation' : 'img'}
      aria-label={title === null ? undefined : title}
      aria-hidden={title === null ? true : undefined}
      focusable="false"
    >
      <defs>
        <linearGradient id={bg} x1="8" y1="4" x2="56" y2="60" gradientUnits="userSpaceOnUse">
          <stop offset="0" stopColor="#c4b5fd" />
          <stop offset="1" stopColor="#f0abfc" />
        </linearGradient>
      </defs>

      {/* Disc */}
      <circle cx="32" cy="32" r="32" fill={`url(#${bg})`} />

      {/* White coat */}
      <path d="M9 64c1-12 9-18 23-18s22 6 23 18z" fill="#ffffff" />
      <path d="M32 46l-6 8 6 4 6-4z" fill="#ede9fe" />
      {/* Coat pocket cross */}
      <path d="M45 54v6M42 57h6" stroke="#ec4899" strokeWidth="2" strokeLinecap="round" />

      {/* Stethoscope */}
      <path
        d="M23 47c-1 7 3 11 9 11s10-4 9-11"
        fill="none"
        stroke="#475569"
        strokeWidth="2"
        strokeLinecap="round"
      />
      <circle cx="32" cy="58" r="2.4" fill="#64748b" />

      {/* Neck */}
      <rect x="28" y="38" width="8" height="8" rx="2" fill="#cbd5e1" />

      {/* Ear bolts */}
      <circle cx="15.5" cy="26" r="2.6" fill="#a78bfa" />
      <circle cx="48.5" cy="26" r="2.6" fill="#a78bfa" />

      {/* Head */}
      <rect x="17" y="12" width="30" height="27" rx="11" fill="#ffffff" stroke="#ddd6fe" strokeWidth="1.5" />

      {/* Face plate */}
      <rect x="21" y="18" width="22" height="16" rx="6" fill="#faf5ff" />

      {/* Eyes */}
      <rect x="25" y="22" width="4.6" height="7" rx="2.3" fill="var(--color-primary, #7c3aed)" />
      <rect x="34.4" y="22" width="4.6" height="7" rx="2.3" fill="var(--color-primary, #7c3aed)" />
      <circle cx="26.9" cy="24.2" r="1" fill="#ffffff" />
      <circle cx="36.3" cy="24.2" r="1" fill="#ffffff" />

      {/* Smile */}
      <path d="M27 31.2c2.8 2.4 7.2 2.4 10 0" fill="none" stroke="#7c3aed" strokeWidth="1.8" strokeLinecap="round" />

      {/* Head mirror: band, then the reflector */}
      <path d="M18 18c3-7 9-9 14-9s11 2 14 9" fill="none" stroke="#94a3b8" strokeWidth="2" strokeLinecap="round" />
      <circle cx="32" cy="10.5" r="4.4" fill="#f1f5f9" stroke="#94a3b8" strokeWidth="1.6" />
      <circle cx="32" cy="10.5" r="1.6" fill="#ddd6fe" />
    </svg>
  );
}
