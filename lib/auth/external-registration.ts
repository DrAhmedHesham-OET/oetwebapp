import type { ExternalRegistrationPrompt } from '@/lib/types/auth';

const KEY = 'oet.external-registration';

/** Held for this tab only, so the registration token and the email never sit in a URL. */
export function saveExternalRegistration(prompt: ExternalRegistrationPrompt) {
  try {
    window.sessionStorage.setItem(KEY, JSON.stringify(prompt));
  } catch {
    // A blocked store sends the candidate back to the email form, which still works.
  }
}

export function readExternalRegistration(): ExternalRegistrationPrompt | null {
  try {
    const raw = window.sessionStorage.getItem(KEY);
    return raw ? (JSON.parse(raw) as ExternalRegistrationPrompt) : null;
  } catch {
    return null;
  }
}

export function clearExternalRegistration() {
  try {
    window.sessionStorage.removeItem(KEY);
  } catch {
    // Nothing to clear.
  }
}
