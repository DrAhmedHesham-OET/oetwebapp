/**
 * Ads landing footer (owner spec v1.2 page 5): social icons only here, about 36 px, every external link in a
 * new tab, and the exact legal copy. No public navigation.
 */

const SOCIAL = [
  {
    label: 'Facebook',
    href: 'https://www.facebook.com/share/1EMpS7pDau/',
    className: 'bg-[#1877F2] text-white',
    path: 'M14 8.5V6.75c0-.84.2-1.25 1.4-1.25H17V2.6A20 20 0 0 0 14.6 2.5C12.2 2.5 10.6 3.97 10.6 6.6v1.9H8v3.1h2.6V21.5H14v-9.9h2.6l.4-3.1Z',
  },
  {
    label: 'Instagram',
    href: 'https://www.instagram.com/oetwith.drhesham',
    className: 'bg-gradient-to-br from-[#F58529] via-[#DD2A7B] to-[#8134AF] text-white',
    path: 'M12 7.3a4.7 4.7 0 1 0 0 9.4 4.7 4.7 0 0 0 0-9.4Zm0 7.7a3 3 0 1 1 0-6 3 3 0 0 1 0 6Zm6-7.9a1.1 1.1 0 1 1-2.2 0 1.1 1.1 0 0 1 2.2 0ZM21 8c-.1-1.5-.4-2.8-1.5-3.9S17.1 2.7 15.6 2.6C14 2.5 10 2.5 8.4 2.6 6.9 2.7 5.6 3 4.5 4.1S3.1 6.5 3 8c-.1 1.6-.1 6.4 0 8 .1 1.5.4 2.8 1.5 3.9s2.4 1.4 3.9 1.5c1.6.1 5.6.1 7.2 0 1.5-.1 2.8-.4 3.9-1.5s1.4-2.4 1.5-3.9c.1-1.6.1-6.4 0-8Zm-2 9.7a3 3 0 0 1-1.7 1.7c-1.2.5-4 .4-5.3.4s-4.1.1-5.3-.4a3 3 0 0 1-1.7-1.7c-.5-1.2-.4-4-.4-5.3s-.1-4.1.4-5.3A3 3 0 0 1 6.7 5c1.2-.5 4-.4 5.3-.4s4.1-.1 5.3.4A3 3 0 0 1 19 6.7c.5 1.2.4 4 .4 5.3s.1 4.1-.4 5.3Z',
  },
  {
    label: 'TikTok',
    href: 'https://www.tiktok.com/@dr.ahmedheshamuk',
    // The owner asked for TikTok's black square.
    className: 'bg-black text-white',
    path: 'M16.6 5.8A4.3 4.3 0 0 1 15.5 3h-3.1v12.4a2.6 2.6 0 1 1-2.6-2.6c.27 0 .53.04.78.12V9.75a5.7 5.7 0 0 0-.78-.05 5.7 5.7 0 1 0 5.7 5.7V9.1a7.4 7.4 0 0 0 4.3 1.37V7.4a4.3 4.3 0 0 1-3.2-1.6Z',
  },
  {
    label: 'WhatsApp',
    href: 'https://wa.me/447961725989',
    className: 'bg-[#25D366] text-white',
    path: 'M17.5 14.4c-.3-.15-1.75-.86-2-.96-.27-.1-.47-.15-.67.15-.2.3-.77.96-.94 1.16-.17.2-.35.22-.64.07-.3-.15-1.26-.46-2.4-1.48-.88-.79-1.48-1.77-1.66-2.07-.17-.3-.02-.46.13-.61.14-.13.3-.35.45-.52.15-.18.2-.3.3-.5.1-.2.05-.37-.02-.52-.08-.15-.67-1.62-.92-2.22-.24-.58-.49-.5-.67-.51h-.57c-.2 0-.52.07-.8.37-.27.3-1.04 1.02-1.04 2.48s1.07 2.88 1.21 3.08c.15.2 2.1 3.2 5.08 4.48.71.31 1.26.49 1.7.63.71.22 1.36.19 1.87.12.57-.09 1.75-.72 2-1.41.25-.7.25-1.29.17-1.41-.07-.13-.27-.2-.57-.35ZM12.05 21.8a9.8 9.8 0 0 1-5-1.37l-.36-.21-3.72.97 1-3.62-.24-.37a9.8 9.8 0 1 1 8.32 4.6Zm8.36-18.15A11.8 11.8 0 0 0 1.84 17.8L.17 23.9l6.25-1.64a11.8 11.8 0 0 0 5.63 1.43h.01A11.8 11.8 0 0 0 20.4 3.65Z',
  },
] as const;

const LEGAL = [
  { label: 'Privacy Policy', href: 'https://oetwithdrhesham.co.uk/privacy/' },
  { label: 'Terms & Conditions', href: 'https://oetwithdrhesham.co.uk/terms/' },
  { label: 'Refund Policy', href: 'https://oetwithdrhesham.co.uk/refund-policy/' },
] as const;

export function AdsFooter() {
  return (
    <footer className="border-t border-border bg-surface">
      <div className="mx-auto flex max-w-5xl flex-col items-center gap-5 px-4 py-8 text-center sm:px-6">
        <ul className="flex items-center gap-3" aria-label="Follow OET with Dr Hesham">
          {SOCIAL.map((item) => (
            <li key={item.label}>
              <a
                href={item.href}
                target="_blank"
                rel="noopener noreferrer"
                aria-label={`${item.label} (opens in a new tab)`}
                className={`flex h-11 w-11 items-center justify-center rounded-lg transition hover:opacity-90 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2 ${item.className}`}
              >
                <svg viewBox="0 0 24 24" className="h-5 w-5" fill="currentColor" aria-hidden="true" focusable="false">
                  <path d={item.path} />
                </svg>
              </a>
            </li>
          ))}
        </ul>
        <nav aria-label="Legal" className="flex flex-wrap items-center justify-center gap-x-2 gap-y-1 text-sm">
          {LEGAL.map((item, index) => (
            <span key={item.label} className="inline-flex items-center gap-2">
              {index > 0 ? <span aria-hidden="true" className="text-muted">·</span> : null}
              <a href={item.href} target="_blank" rel="noopener noreferrer" className="font-medium text-navy underline-offset-4 hover:underline">
                {item.label}
              </a>
            </span>
          ))}
        </nav>
        <div className="space-y-1 text-xs text-muted">
          <p>© 2026 OET with Dr Hesham. All rights reserved.</p>
          <p>Operated by ProHealth Digital LLC.</p>
        </div>
      </div>
    </footer>
  );
}
