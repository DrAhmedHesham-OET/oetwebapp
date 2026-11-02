import { redirect } from 'next/navigation';

/**
 * The coupon editor now lives in Admin > Marketing > Discount codes (owner handover 2 Nov 2026, Part C). One editor only, so the
 * old address (bookmarks, links in notes and audit entries) sends the admin to the same campaign there. The new page finds a
 * campaign by its code or id, and `new` opens the create form.
 */
export default async function LegacyCouponEditorRedirect({ params }: { params: Promise<{ code: string }> }) {
  const { code } = await params;
  redirect(`/admin/marketing/discount-codes/${encodeURIComponent(decodeURIComponent(code))}`);
}
