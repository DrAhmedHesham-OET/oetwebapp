import { redirect } from 'next/navigation';

/**
 * The old per-subscription list (with its separate admin-approved freeze) is replaced by Settings > My Subscriptions &
 * Packages, where every purchase, expiry clock, credit balance and the one-time freeze live together.
 */
export default function AccountSubscriptionsRedirectPage() {
  redirect('/settings/subscriptions');
}
