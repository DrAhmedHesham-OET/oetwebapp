---
name: "Admin Hallmark"
description: "Use when touching app/admin, components/domain/admin, components/admin, admin panel UX, admin dashboards, admin content management, or admin visual design."
applyTo: "app/admin/**,components/domain/admin/**,components/admin/**"
---

# Admin Hallmark

Admin is an operational control surface, not a marketing page. Keep it dense, restrained, accessible,
and fast to scan.

## Source of guidance

- If a dedicated Hallmark/admin design system is present in the workspace, follow it.
- Otherwise follow `docs/admin-redesign/` (including the Axelit study) and `DESIGN.md`.

## Principles

- **Everything the backend does is configurable here (owner directive 2026-10-23, no exceptions).** Every backend switch,
  model, effort, list, limit and interval gets a clearly labelled field with its default and valid range in the hint,
  validated and audited. Group it with its hub (AI Gateway, AI Pipelines, ...), never a code-only knob. See AGENTS.md.
- Favor information density and clarity over decoration. Tables, filters, and forms over hero banners.
- Reuse existing admin primitives in `components/domain/admin/**` and `components/admin/**` before
  building new UI.
- Maintain consistent spacing, type scale, and color tokens; support light and dark via the standard
  class-based `dark:` theming (see `frontend.instructions.md`).
- Keep destructive and high-impact admin actions explicit, confirmable, and clearly labeled.
- Meet accessibility basics: keyboard navigation, focus states, sufficient contrast, and labeled controls.
- Do not apply generic landing-page treatment to admin tools.
- Admin structure: six menu items with a tab strip, one registry (`lib/admin/registry.tsx`) for every page, and hubs that
  render related pages as tabs. A new page needs a registry entry (enforced by `ship:gate`); a hub route needs an explicit
  entry in `adminRoutePermissionMap`. See `docs/admin-redesign/ADMIN-STRUCTURE.md`.

Admin endpoints and permissions are high-risk — see `security-ai.instructions.md`.
