#!/usr/bin/env node
/**
 * Static guard (not a test): the admin route registry (lib/admin/registry.tsx) must list
 * every static app/admin page, so a page can never be left out of the menu/search again.
 *
 * - every static `app/admin/**\/page.tsx` has a registry entry;
 * - every non-hidden registry entry points at a page that exists;
 * - no href is registered twice;
 * - no section has more than MAX_TABS labelled tabs (the strip must stay small).
 *
 * Run by `pnpm run ship:gate`. Standalone: node scripts/admin/verify-admin-registry.mjs
 */
import { existsSync, readFileSync, readdirSync, statSync } from 'node:fs';
import { join, relative, resolve, sep } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const MAX_TABS = 6;

function staticAdminRoutes(root) {
  const base = resolve(root, 'app/admin');
  const routes = [];
  const walk = (dir) => {
    for (const name of readdirSync(dir)) {
      const full = join(dir, name);
      if (statSync(full).isDirectory()) {
        if (!name.includes('[')) walk(full);
      } else if (name === 'page.tsx') {
        const rel = relative(base, dir).split(sep).join('/');
        routes.push(rel ? `/admin/${rel}` : '/admin');
      }
    }
  };
  walk(base);
  return routes;
}

function registryEntries(source) {
  const entries = [];
  const helper = /\b(ov|tab|more|page|hid)\(\s*'([a-z]+)'\s*,\s*'([^']+)'/g;
  for (const match of source.matchAll(helper)) entries.push({ kind: match[1], section: match[2], href: match[3] });
  // The owner-only entry is written as an object literal.
  const literal = /\{\s*section:\s*'([a-z]+)',\s*href:\s*'([^']+)',\s*kind:\s*'(\w+)'/g;
  for (const match of source.matchAll(literal)) entries.push({ kind: match[3] === 'hidden' ? 'hid' : match[3], section: match[1], href: match[2] });
  return entries;
}

export function adminRegistryFailures(root) {
  const registryPath = resolve(root, 'lib/admin/registry.tsx');
  if (!existsSync(registryPath)) return ['lib/admin/registry.tsx is missing'];
  const entries = registryEntries(readFileSync(registryPath, 'utf8'));
  const failures = [];

  const seen = new Set();
  for (const entry of entries) {
    if (seen.has(entry.href)) failures.push(`registered twice: ${entry.href}`);
    seen.add(entry.href);
  }

  // An href with a query (`/admin/ai/sami?view=usage`) is a deep link into a hub tab: it is
  // searchable but never resolves a section, so it cannot stand in for the page's own entry.
  const routes = staticAdminRoutes(root);
  for (const route of routes) {
    if (!seen.has(route)) failures.push(`page has no registry entry (add it to lib/admin/registry.tsx): ${route}`);
  }

  const routeSet = new Set(routes);
  for (const entry of entries) {
    const path = entry.href.split('?')[0];
    if (entry.kind !== 'hid' && !routeSet.has(path)) failures.push(`registry entry has no page: ${entry.href}`);
  }

  const tabsPerSection = new Map();
  for (const entry of entries) {
    if (entry.kind === 'tab') tabsPerSection.set(entry.section, (tabsPerSection.get(entry.section) ?? 0) + 1);
  }
  for (const [section, count] of tabsPerSection) {
    if (count > MAX_TABS) failures.push(`section "${section}" has ${count} tabs (max ${MAX_TABS}); move some to "more"`);
  }

  return failures;
}

const invoked = process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href;
if (invoked) {
  const root = resolve(fileURLToPath(import.meta.url), '../../..');
  const failures = adminRegistryFailures(root);
  for (const failure of failures) console.error(`admin-registry: ${failure}`);
  if (failures.length) process.exit(1);
  console.log('admin-registry OK');
}
