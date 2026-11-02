export interface DeviceLabel {
  /** One readable line, e.g. "OET app on Android 16" or "Chrome on Windows". */
  title: string;
  /** Hardware model when the user agent carries a real one, e.g. "SM-S928B". */
  detail: string | null;
}

/** Chrome's reduced user agent reports a one-letter model ("K"), which says nothing. */
function realAndroidModel(userAgent: string): string | null {
  const match = /Android[\s\d.]*;\s*([^;)]+)/.exec(userAgent);
  const model = match?.[1]?.replace(/\s+Build\/\S*/i, '').trim();
  return model && model.length > 2 ? model : null;
}

function operatingSystem(userAgent: string): string {
  const android = /Android\s+(\d+)/.exec(userAgent);
  if (android) return `Android ${android[1]}`;
  if (/iPhone|iPad|iPod/.test(userAgent)) return 'iOS';
  if (/Windows NT/.test(userAgent)) return 'Windows';
  if (/Mac OS X|Macintosh/.test(userAgent)) return 'macOS';
  if (/CrOS/.test(userAgent)) return 'ChromeOS';
  if (/Linux/.test(userAgent)) return 'Linux';
  return 'unknown device';
}

function browserName(userAgent: string): string {
  if (/Edg\//.test(userAgent)) return 'Edge';
  if (/OPR\//.test(userAgent)) return 'Opera';
  if (/SamsungBrowser\//.test(userAgent)) return 'Samsung Internet';
  if (/Firefox\//.test(userAgent)) return 'Firefox';
  if (/Chrome\/|CriOS\//.test(userAgent)) return 'Chrome';
  if (/Safari\//.test(userAgent)) return 'Safari';
  return 'Browser';
}

/**
 * Turns the stored device name (the raw browser user agent for most devices) into something a learner
 * can recognise at a glance. A name that is not a user agent is already human text and is kept as is.
 */
export function describeDevice(deviceName: string | null | undefined, platform: string | null | undefined): DeviceLabel {
  const raw = (deviceName ?? '').trim();
  const isUserAgent = /^Mozilla\/|AppleWebKit|OETPrep-/.test(raw);

  if (raw && !isUserAgent) {
    return { title: raw.length > 60 ? `${raw.slice(0, 57)}...` : raw, detail: null };
  }

  const isApp = /OETPrep-Capacitor/.test(raw) || /^capacitor/i.test(platform ?? '');
  const system = raw ? operatingSystem(raw) : (platform ?? 'unknown device');
  const model = raw && /Android/.test(raw) ? realAndroidModel(raw) : null;

  return {
    title: `${isApp ? 'OET app' : raw ? browserName(raw) : 'Web browser'} on ${system}`,
    detail: model,
  };
}
