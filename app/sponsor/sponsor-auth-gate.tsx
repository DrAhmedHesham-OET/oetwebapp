'use client';

import Link from 'next/link';
import { usePathname, useRouter } from 'next/navigation';
import { useState, type ReactNode } from 'react';
import { LogOut } from 'lucide-react';

import { PageSkeleton } from '@/components/ui';
import { Button } from '@/components/ui/button';
import { useAuth } from '@/contexts/auth-context';
import { useSponsorAuth } from '@/lib/hooks/use-sponsor-auth';
import { cn } from '@/lib/utils';

const SPONSOR_NAV = [
  { href: '/sponsor', label: 'Dashboard' },
  { href: '/sponsor/learners', label: 'Learners' },
  { href: '/sponsor/billing', label: 'Billing' },
];

export function SponsorAuthGate({ children }: { children: ReactNode }) {
  const { isAuthenticated, isLoading, role } = useSponsorAuth();
  const { signOut } = useAuth();
  const router = useRouter();
  const pathname = usePathname();
  const [signingOut, setSigningOut] = useState(false);

  if (isLoading) {
    return <PageSkeleton />;
  }

  if (!isAuthenticated || role !== 'sponsor') {
    return null;
  }

  const handleSignOut = async () => {
    setSigningOut(true);
    try {
      await signOut();
      router.push('/sign-in');
    } catch {
      setSigningOut(false);
    }
  };

  return (
    <div className="min-h-[var(--app-viewport-height,100dvh)] bg-background-light text-navy">
      <a
        href="#main-content"
        className="sr-only focus:not-sr-only focus:fixed focus:left-4 focus:top-4 focus:z-[100] focus:rounded-2xl focus:bg-primary focus:px-4 focus:py-2 focus:text-white dark:focus:bg-primary-700"
      >
        Skip to content
      </a>
      <header className="border-b border-border bg-surface pt-[var(--safe-area-inset-top)]">
        <div className="mx-auto flex w-full max-w-[1200px] flex-wrap items-center gap-x-6 gap-y-2 px-4 py-2 sm:px-6 lg:px-8">
          <p className="text-sm font-bold text-navy">Sponsor Portal</p>
          <nav aria-label="Sponsor portal" className="flex flex-1 flex-wrap items-center gap-1">
            {SPONSOR_NAV.map((item) => {
              const active = item.href === '/sponsor' ? pathname === '/sponsor' : pathname?.startsWith(item.href) ?? false;
              return (
                <Link
                  key={item.href}
                  href={item.href}
                  aria-current={active ? 'page' : undefined}
                  className={cn(
                    'inline-flex min-h-11 items-center rounded-lg px-3 text-sm font-semibold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary',
                    active ? 'bg-primary/10 text-primary' : 'text-muted hover:bg-background-light hover:text-navy',
                  )}
                >
                  {item.label}
                </Link>
              );
            })}
          </nav>
          <Button variant="ghost" size="sm" loading={signingOut} onClick={() => void handleSignOut()}>
            <LogOut className="h-4 w-4" aria-hidden="true" />
            Sign out
          </Button>
        </div>
      </header>
      <main id="main-content" tabIndex={-1} className="mx-auto w-full max-w-[1200px] px-4 py-6 pb-[max(1.5rem,var(--safe-area-inset-bottom))] sm:px-6 lg:px-8">
        {children}
      </main>
    </div>
  );
}
