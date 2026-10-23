import type { Metadata } from 'next';
import { TunablesClient } from './TunablesClient';

export const metadata: Metadata = {
  title: 'All backend tunables · Admin',
  description: 'Every backend switch, model, limit, interval and threshold, editable without a deploy. Changes apply within about 20 seconds.',
};

export default function TunablesPage() {
  return <TunablesClient />;
}
