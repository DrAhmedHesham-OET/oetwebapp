import type { MetadataRoute } from 'next';

const PUBLIC_ORIGIN = 'https://app.oetwithdrhesham.co.uk';

// Only the indexable pages (see the robots default in app/layout.tsx).
const PUBLIC_PATHS = ['/sign-in', '/register', '/get-app', '/webinars'] as const;

export default function sitemap(): MetadataRoute.Sitemap {
  return PUBLIC_PATHS.map((path) => ({
    url: `${PUBLIC_ORIGIN}${path}`,
    changeFrequency: 'weekly',
    priority: path === '/get-app' ? 0.5 : 0.8,
  }));
}
