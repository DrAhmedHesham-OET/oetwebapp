import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { NextResponse } from 'next/server';

// Read the build's own manifest at request time, never at build time.
export const dynamic = 'force-dynamic';

// Staff and API surfaces are never learner destinations; they are not published.
const EXCLUDED_PREFIXES = ['/admin', '/expert', '/tutor', '/api', '/sponsor', '/_not-found', '/_global-error'];

/**
 * `/(learner)/recalls/words/page` -> `/recalls/words`. Route groups `(x)` and
 * parallel-route slots `@x` are not part of a URL. Anything that is not a page
 * (route handlers, metadata files) returns null.
 */
function toRoute(manifestKey: string): string | null {
  if (!manifestKey.endsWith('/page')) return null;
  const segments = manifestKey
    .slice(0, -'/page'.length)
    .split('/')
    .filter((segment) => segment.length > 0 && !/^\(.*\)$/.test(segment) && !segment.startsWith('@'));
  const route = `/${segments.join('/')}`;
  return EXCLUDED_PREFIXES.some((prefix) => route === prefix || route.startsWith(`${prefix}/`)) ? null : route;
}

/**
 * The page routes this web build was built with. Sami's server-side navigation
 * registry reads it so a link is withheld ("I cannot verify that page") rather
 * than sent to a 404, and so the admin self-check can report route drift.
 * Public and read-only: it lists learner page patterns, nothing else.
 */
export async function GET() {
  const root = process.cwd();
  try {
    const manifestPath = path.join(root, '.next', 'server', 'app-paths-manifest.json');
    const raw = await readFile(manifestPath, 'utf8');
    const manifest = JSON.parse(raw) as Record<string, string>;

    const routes = Array.from(
      new Set(Object.keys(manifest).map(toRoute).filter((route): route is string => route !== null)),
    ).sort();

    let buildId: string | null = null;
    try {
      buildId = (await readFile(path.join(root, '.next', 'BUILD_ID'), 'utf8')).trim() || null;
    } catch {
      buildId = null;
    }

    return NextResponse.json(
      { buildId, generatedAt: new Date().toISOString(), routes },
      { headers: { 'Cache-Control': 'public, max-age=300' } },
    );
  } catch {
    return NextResponse.json({ buildId: null, routes: [] }, { status: 503 });
  }
}
