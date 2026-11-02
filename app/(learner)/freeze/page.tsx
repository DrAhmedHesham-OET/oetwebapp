import { redirect } from 'next/navigation';

/**
 * The standalone freeze page is gone: freezing and resuming live in Settings > My Subscriptions & Packages (owner
 * handover 2 Nov 2026). Old links, bookmarks and notification buttons keep working through this redirect.
 */
export default function FreezeRedirectPage() {
  redirect('/settings/subscriptions');
}
