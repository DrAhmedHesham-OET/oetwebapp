'use client';

import CountryCodeSelect from '@/components/auth/lazy-country-code-select';
import styles from '@/components/auth/auth-screen-shell.module.scss';
import { toAsciiDigits } from '@/lib/normalize-digits';

/** The mobile field and the two marketing choices, shared by the email signup and One Last Step so they can never drift apart. */
export function MobileNumberField({
  countryCode,
  onCountryCodeChange,
  localNumber,
  onLocalNumberChange,
  error,
  hint,
}: {
  countryCode: string;
  onCountryCodeChange: (value: string) => void;
  localNumber: string;
  onLocalNumberChange: (value: string) => void;
  error?: string | null;
  hint?: string;
}) {
  return (
    <div className={styles.field}>
      <label htmlFor="mobileNumberLocal">Mobile Number *</label>
      <div className={styles.inputGroup}>
        <CountryCodeSelect
          inputId="mobile-country-code"
          value={countryCode}
          onChange={(option) => onCountryCodeChange(option.value)}
        />
        <input
          id="mobileNumberLocal"
          className={styles.input}
          placeholder="Your mobile number"
          value={localNumber}
          autoComplete="tel-national"
          inputMode="numeric"
          required
          aria-required="true"
          aria-invalid={Boolean(error)}
          onChange={(event) => onLocalNumberChange(toAsciiDigits(event.target.value))}
        />
      </div>
      {hint ? <p className={styles.fieldHint}>{hint}</p> : null}
      {error ? <p className={styles.fieldHint} role="alert">{error}</p> : null}
    </div>
  );
}

export function MarketingChoices({
  email,
  whatsApp,
  onEmailChange,
  onWhatsAppChange,
}: {
  email: boolean;
  whatsApp: boolean;
  onEmailChange: (value: boolean) => void;
  onWhatsAppChange: (value: boolean) => void;
}) {
  return (
    <fieldset className={styles.field}>
      <legend className={styles.fieldHint}>Updates from Dr Hesham (optional)</legend>
      <label className={styles.checkbox} htmlFor="marketingEmail">
        <input id="marketingEmail" type="checkbox" checked={email} onChange={(event) => onEmailChange(event.target.checked)} />
        <span>Receive OET tips by email</span>
      </label>
      <label className={styles.checkbox} htmlFor="marketingWhatsApp">
        <input id="marketingWhatsApp" type="checkbox" checked={whatsApp} onChange={(event) => onWhatsAppChange(event.target.checked)} />
        <span>Receive OET offers on WhatsApp</span>
      </label>
    </fieldset>
  );
}
