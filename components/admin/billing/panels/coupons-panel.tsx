'use client';

import Link from 'next/link';
import { ArrowRight, Ticket } from 'lucide-react';

import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { NoBillingPermission } from '@/components/admin/billing/no-billing-permission';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';

/**
 * Pricing > Coupons. Discount codes moved to Admin > Marketing > Discount codes (owner handover 2 Nov 2026, Part C), where one
 * workspace creates, schedules, pauses, reports and exports every campaign. This tab only points there, so there is never a second,
 * divergent editor.
 */
export default function AdminCouponsPage() {
  const { user } = useAuth();
  const canRead = hasPermission(user?.adminPermissions, AdminPermission.BillingRead, AdminPermission.BillingWrite);

  if (!user) return null;
  if (!canRead) return <NoBillingPermission />;

  return (
    <Card>
      <CardHeader>
        <CardTitle className="flex items-center gap-2">
          <Ticket aria-hidden className="h-5 w-5" /> Coupons are now Discount codes
        </CardTitle>
      </CardHeader>
      <CardContent className="space-y-4">
        <p className="text-sm text-admin-fg-muted">
          Create a code, choose its products, set the UK start and end time, publish, pause or stop it, duplicate an old campaign and
          download what it earned, all in one place under Marketing. Your existing coupons are there too, unchanged.
        </p>
        <Button asChild>
          <Link href="/admin/marketing/discount-codes">
            Open Discount codes <ArrowRight aria-hidden className="ml-1.5 h-4 w-4" />
          </Link>
        </Button>
      </CardContent>
    </Card>
  );
}
