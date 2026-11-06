import { COUNTRY_OPTIONS } from '@/lib/countries';

// shortcut: the time zones of the countries most candidates come from; any other zone falls through to the browser language, then the admin fallback.
const TIME_ZONE_COUNTRY: Record<string, string> = {
  'Africa/Cairo': 'eg',
  'Asia/Karachi': 'pk',
  'Asia/Kolkata': 'in',
  'Asia/Calcutta': 'in',
  'Asia/Dubai': 'ae',
  'Asia/Muscat': 'om',
  'Asia/Qatar': 'qa',
  'Asia/Bahrain': 'bh',
  'Asia/Kuwait': 'kw',
  'Asia/Riyadh': 'sa',
  'Asia/Amman': 'jo',
  'Asia/Baghdad': 'iq',
  'Asia/Beirut': 'lb',
  'Asia/Dhaka': 'bd',
  'Asia/Manila': 'ph',
  'Asia/Kathmandu': 'np',
  'Asia/Colombo': 'lk',
  'Asia/Singapore': 'sg',
  'Asia/Kuala_Lumpur': 'my',
  'Africa/Lagos': 'ng',
  'Africa/Nairobi': 'ke',
  'Africa/Accra': 'gh',
  'Africa/Khartoum': 'sd',
  'Africa/Johannesburg': 'za',
  'Europe/London': 'gb',
  'Europe/Dublin': 'ie',
  'Australia/Sydney': 'au',
  'Australia/Melbourne': 'au',
  'Australia/Brisbane': 'au',
  'Australia/Perth': 'au',
  'Australia/Adelaide': 'au',
  'Pacific/Auckland': 'nz',
  'America/New_York': 'us',
  'America/Chicago': 'us',
  'America/Denver': 'us',
  'America/Los_Angeles': 'us',
  'America/Toronto': 'ca',
  'America/Vancouver': 'ca',
};

function known(iso: string | undefined | null): string | null {
  const value = iso?.toLowerCase();
  return value && COUNTRY_OPTIONS.some((option) => option.value === value) ? value : null;
}

/**
 * A suggestion for the mobile field from what the browser already knows: time zone, then language region, then the admin fallback
 * (built in: UK +44). Never a fixed country for everyone, and the candidate can always change it.
 */
export function suggestPhoneCountry(fallback: string): string {
  if (typeof window !== 'undefined') {
    try {
      const fromZone = known(TIME_ZONE_COUNTRY[Intl.DateTimeFormat().resolvedOptions().timeZone]);
      if (fromZone) return fromZone;
    } catch {
      // Older WebViews can throw here; the language below still works.
    }
    for (const language of window.navigator.languages ?? []) {
      const fromLanguage = known(language.split('-')[1]);
      if (fromLanguage) return fromLanguage;
    }
  }
  return known(fallback) ?? 'gb';
}

/** First check before the server's full number parsing: digits only and a plausible length once the dial code is on. */
export function looksLikeInternationalNumber(value: string): boolean {
  return /^\+[1-9]\d{6,14}$/.test(value);
}
