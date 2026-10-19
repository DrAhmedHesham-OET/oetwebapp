import { redirect } from 'next/navigation';

// Candidates never see or manage AI provider keys or routing: all AI is platform-managed
// (owner directive 2026-10-19). Old bookmarks to /settings/ai land on the settings home.
export default function AiSettingsRemovedPage() {
  redirect('/settings');
}
