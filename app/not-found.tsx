import Link from 'next/link';
import { Button } from '@/components/ui/button';

export default function NotFound() {
  return (
    <div className="flex min-h-[var(--app-viewport-height,100dvh)] items-center justify-center p-6 pt-[calc(1.5rem+var(--safe-area-inset-top))] pb-[calc(1.5rem+var(--safe-area-inset-bottom))]">
      <div className="text-center max-w-md space-y-4">
        <div className="text-6xl font-bold text-primary/30 dark:text-primary/20" aria-hidden="true">404</div>
        <h1 className="text-xl font-semibold text-navy">Page not found</h1>
        <p className="text-muted text-sm">
          The page you&apos;re looking for doesn&apos;t exist or has been moved.
        </p>
        <Button asChild>
          <Link href="/">Go to Dashboard</Link>
        </Button>
      </div>
    </div>
  );
}
