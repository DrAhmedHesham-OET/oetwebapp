'use client';

import Image from 'next/image';
import Link from 'next/link';
import { CatalogStorefront } from '@/components/domain/catalog';
import { CartNavButton } from '@/components/cart';
import { Button } from '@/components/ui/button';

export default function CatalogPage() {
  return (
    <div className="min-h-[var(--app-viewport-height,100dvh)] bg-background-light text-navy">
      {/* The inset pads the sticky header itself so its surface extends behind the status bar in the native apps. */}
      <header className="safe-area-inset-top sticky top-0 z-10 border-b border-border bg-surface/90 backdrop-blur">
        <div className="mx-auto flex max-w-[1200px] items-center justify-between gap-2 ps-[max(1rem,var(--safe-area-inset-left))] pe-[max(1rem,var(--safe-area-inset-right))] py-2 sm:gap-3 sm:px-6 sm:py-3">
          {/* The logo (not the wrapped text brand) keeps the header on one row at 320-375px. */}
          <Link href="/" className="flex shrink-0 items-center" aria-label="OET with Dr. Ahmed Hesham home">
            <Image
              src="/brand/oet-with-dr-hesham-logo.png"
              alt="OET with Dr. Ahmed Hesham"
              width={1200}
              height={600}
              unoptimized
              priority
              className="h-10 w-auto object-contain sm:h-12"
            />
          </Link>
          <div className="flex items-center gap-1.5 sm:gap-2">
            <CartNavButton />
            <Button asChild variant="ghost" size="sm" className="whitespace-nowrap text-sm font-semibold">
              <Link href="/sign-in">Log in</Link>
            </Button>
            <Button asChild size="sm" className="whitespace-nowrap text-sm font-semibold">
              <Link href="/register">
                <span className="sm:hidden">Sign up</span>
                <span className="hidden sm:inline">Create account</span>
              </Link>
            </Button>
          </div>
        </div>
      </header>
      <main className="mx-auto max-w-[1200px] ps-[max(1rem,var(--safe-area-inset-left))] pe-[max(1rem,var(--safe-area-inset-right))] pb-[calc(2rem+var(--safe-area-inset-bottom))] pt-6 sm:px-6 lg:pb-10 lg:pt-10">
        <CatalogStorefront variant="public" />
      </main>
    </div>
  );
}
