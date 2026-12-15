'use client';

import { useEffect, useState } from 'react';
import { Users, PoundSterling, UserCheck, Clock } from 'lucide-react';
import { fetchSponsorDashboard, isApiError, type SponsorDashboardData } from '@/lib/api';
import { ErrorState } from '@/components/ui/empty-error';
import { StatCard } from '@/components/ui/stat-card';

const NOT_AVAILABLE = 'Not available';

export default function SponsorDashboardPage() {
  const [data, setData] = useState<SponsorDashboardData | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [reloadKey, setReloadKey] = useState(0);

  useEffect(() => {
    let cancelled = false;

    async function load() {
      try {
        const result = await fetchSponsorDashboard();
        if (!cancelled) {
          setData(result);
        }
      } catch (err) {
        if (!cancelled) {
          setError(isApiError(err) ? err.userMessage : 'Failed to load dashboard.');
        }
      } finally {
        if (!cancelled) {
          setLoading(false);
        }
      }
    }

    void load();
    return () => { cancelled = true; };
  }, [reloadKey]);

  if (loading) {
    return (
      <div className="space-y-6">
        <h1 className="text-2xl font-bold text-navy">Sponsor Dashboard</h1>
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          {[1, 2, 3, 4].map((i) => (
            <div key={i} className="h-28 animate-pulse rounded-2xl border border-border bg-surface shadow-sm" />
          ))}
        </div>
      </div>
    );
  }

  if (error) {
    return (
      <div className="space-y-6">
        <h1 className="text-2xl font-bold text-navy">Sponsor Dashboard</h1>
        <ErrorState
          title="Dashboard could not be loaded"
          message={error}
          onRetry={() => {
            setError(null);
            setLoading(true);
            setReloadKey((key) => key + 1);
          }}
        />
      </div>
    );
  }

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-2xl font-bold text-navy">Sponsor Dashboard</h1>
        {data?.organizationName && (
          <p className="mt-1 text-sm text-muted">{data.organizationName}</p>
        )}
      </div>

      <div className="grid gap-2 grid-cols-2 sm:grid-cols-2 lg:grid-cols-4">
        <StatCard
          label="Learners Sponsored"
          value={data?.learnersSponsored ?? NOT_AVAILABLE}
          icon={<Users />}
          tone="info"
        />
        <StatCard
          label="Active Sponsorships"
          value={data?.activeSponsorships ?? NOT_AVAILABLE}
          icon={<UserCheck />}
          tone="success"
        />
        <StatCard
          label="Pending Invites"
          value={data?.pendingSponsorships ?? NOT_AVAILABLE}
          icon={<Clock />}
          tone="warning"
        />
        <StatCard
          label="Total Spend"
          value={typeof data?.totalSpend === 'number' ? `£${data.totalSpend.toFixed(0)}` : NOT_AVAILABLE}
          icon={<PoundSterling />}
        />
      </div>
    </div>
  );
}
