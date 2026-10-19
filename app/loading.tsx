import { PageSkeleton } from '@/components/ui';

export default function Loading() {
  // Root fallback for routes without their own loading.tsx: padded so it never touches the screen edges
  // (the status bar / home indicator insets are 0 on the web, bridged on Android).
  return (
    <div className="px-4 pb-[calc(1rem+var(--safe-area-inset-bottom))] pt-[calc(1rem+var(--safe-area-inset-top))]">
      <PageSkeleton />
    </div>
  );
}
