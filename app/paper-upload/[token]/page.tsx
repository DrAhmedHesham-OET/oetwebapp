import type { Metadata } from 'next';
import { PaperUploadClient } from './paper-upload-client';

// Public phone page opened from the desktop QR code (Paper-Based Writing). The token is a bearer secret, so the
// page is never indexed and never sends the URL as a referrer.
export const metadata: Metadata = {
  title: 'Upload handwritten letter',
  robots: { index: false, follow: false },
  referrer: 'no-referrer',
};

export default async function PaperUploadPage({ params }: { params: Promise<{ token: string }> }) {
  const { token } = await params;
  return <PaperUploadClient token={token} />;
}
