'use client';

import { useState } from 'react';
import { usePathname, useRouter } from 'next/navigation';
import { useAuth } from '@/contexts/auth-context';
import { AddonPurchaseModal } from './addon-purchase-modal';

/**
 * Single entry point for buying The Tutor Book from anywhere in the
 * storefront. Eligibility, and therefore the enrolled-student price versus the
 * £45 package, is resolved server-side inside AddonPurchaseModal. The exact
 * amount comes from the live package prices at checkout (Admin > Billing >
 * Pricing), never from a number written here (owner brief 8 Dec 2026).
 */
export function BuyTutorBookButton({ className, children }: { className?: string; children: React.ReactNode }) {
  const router = useRouter();
  const pathname = usePathname();
  const { isAuthenticated, loading } = useAuth();
  const [open, setOpen] = useState(false);

  return (
    <>
      <button
        type="button"
        className={className}
        onClick={() => {
          if (loading) return;
          if (!isAuthenticated) {
            router.push(`/sign-in?next=${encodeURIComponent(pathname || '/')}`);
            return;
          }
          setOpen(true);
        }}
      >
        {children}
      </button>
      <AddonPurchaseModal
        open={open}
        addOnCode="tutor-book-addon"
        addOnLabel="The Tutor Book"
        addOnPriceGbp={null}
        onClose={() => setOpen(false)}
      />
    </>
  );
}
