'use client';

import { Badge } from '@/components/admin/ui/badge';
import { aiccPlaygroundApi } from '@/lib/api/aicc-playground';
import { useAccData, usd } from './shared';

/** The included credit left on the API-credit grants an admin entered on AI Pipelines. Read-only; the figure is computed here, never read from a provider. */
export default function CreditBalanceLine() {
  const { data, error } = useAccData(() => aiccPlaygroundApi.creditBalance());

  if (error) return <p className="text-xs text-admin-fg-muted">Included credit: could not be read ({error}).</p>;
  if (!data) return null;

  return (
    <div className="space-y-1 text-xs">
      <div className="flex flex-wrap items-center gap-2">
        <Badge variant={data.grants.length === 0 ? 'muted' : data.remainingUsd > 0 ? 'success' : 'warning'}>
          included credit left {data.grants.length === 0 ? 'unknown' : usd(data.remainingUsd)}
        </Badge>
        <span className="text-admin-fg-muted">entered on AI Pipelines, not read from Anthropic</span>
      </div>
      {data.grants.length > 0 ? (
        <ul className="space-y-0.5 text-admin-fg-muted">
          {data.grants.map((g) => (
            <li key={g.provider}>
              {g.provider}: {usd(g.remainingUsd)} left of {usd(g.grantUsd)} (spent {usd(g.spentUsd)} since {new Date(g.startsAt).toLocaleDateString()}
              {g.expiresAt ? `, expires ${new Date(g.expiresAt).toLocaleDateString()}` : ''}){g.note ? ` ${g.note}` : ''}
            </li>
          ))}
        </ul>
      ) : null}
      <p className="text-admin-fg-muted">{data.note}</p>
    </div>
  );
}
