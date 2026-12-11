import type { Metadata } from 'next';

const PUBLIC_ORIGIN = 'https://app.oetwithdrhesham.co.uk';
const SITE_NAME = 'OET with Dr Ahmed Hesham';
// Existing brand image (1200x600, 2:1), already served publicly and used by the auth screens.
const SHARE_IMAGE_URL = `${PUBLIC_ORIGIN}/brand/oet-with-dr-hesham-logo.png`;

/**
 * Canonical, Open Graph and Twitter tags for an indexable public page of the app. A route that sets `openGraph` replaces the
 * root layout's whole `openGraph`, so each field is repeated here. The same absolute URL feeds the canonical and `og:url`.
 */
export function publicPageSocial({
  path,
  title,
  description,
}: {
  path: string;
  title: string;
  description: string;
}): Pick<Metadata, 'alternates' | 'openGraph' | 'twitter'> {
  const url = `${PUBLIC_ORIGIN}${path}`;
  return {
    alternates: { canonical: url },
    openGraph: {
      type: 'website',
      siteName: SITE_NAME,
      url,
      title,
      description,
      images: [{ url: SHARE_IMAGE_URL, width: 1200, height: 600, alt: SITE_NAME }],
    },
    twitter: {
      card: 'summary_large_image',
      title,
      description,
      images: [SHARE_IMAGE_URL],
    },
  };
}
