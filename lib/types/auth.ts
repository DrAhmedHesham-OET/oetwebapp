export type UserRole = 'learner' | 'expert' | 'admin' | 'sponsor';
export type ExternalAuthProvider = 'google' | 'apple' | 'facebook' | 'linkedin';

export interface CurrentUser {
  userId: string;
  email: string;
  role: UserRole;
  displayName: string | null;
  isEmailVerified: boolean;
  isAuthenticatorEnabled: boolean;
  requiresEmailVerification: boolean;
  requiresMfa: boolean;
  emailVerifiedAt: string | null;
  authenticatorEnabledAt: string | null;
  adminPermissions?: string[] | null;
  activeProfessionId?: string | null;
  activeProfessionLabel?: string | null;
  /** Relative path of the form `/v1/media/{id}/content`; bearer-authenticated, never load directly in an <img>. */
  avatarUrl?: string | null;
  /** Server flag, omitted for ordinary candidates: the account is exempt from the Writing result-release window and the copy/paste lock. */
  writingUnrestricted?: boolean | null;
  /** Ads funnel: a quiet account made at checkout whose registration is not finished yet (docs/ADS-FUNNEL-2026-12-01.md). */
  accountSetupPending?: boolean | null;
  /** Set only inside an admin-issued recording session. */
  isRecording?: boolean | null;
  recordingExpiresAt?: string | null;
}

export interface AuthSession {
  accessToken: string;
  refreshToken?: string | null;
  accessTokenExpiresAt: string;
  refreshTokenExpiresAt: string;
  currentUser: CurrentUser;
}

export interface OtpChallenge {
  challengeId: string;
  purpose: string;
  deliveryChannel: string;
  destinationHint: string;
  expiresAt: string;
  retryAfterSeconds: number;
}

export interface AuthenticatorSetup {
  secretKey: string;
  otpAuthUri: string;
  qrCodeDataUrl: string;
  recoveryCodes: string[];
}

export interface PendingMfaChallenge {
  email: string;
  challengeToken: string;
  rememberMe: boolean;
}

export interface DeviceSummary {
  id: string;
  maskedDeviceId: string;
  deviceName: string | null;
  platform: string | null;
  trustedAt: string;
  lastSeenAt: string | null;
}

/** Security spec §3.2: mirrors `PendingMfaChallenge` for the device-binding
 * email-OTP challenge (`device_verification_required`). Extended for the
 * two-device default with explicit replacement selection and cooldown evidence. */
export interface PendingDeviceChallenge {
  email: string;
  challengeToken: string;
  rememberMe: boolean;
  mode?: string;
  registeredDevices?: DeviceSummary[];
  activeDeviceCount?: number;
  maxDevices?: number;
  cooldownUntil?: string | null;
  secondsRemaining?: number | null;
  changeWindowDays?: number | null;
  changeMaxPerWindow?: number | null;
  countdown?: string | null;
  selectedDeviceId?: string | null;
  /** Set to `challengeToken` once an OTP has actually been requested for this
   * exact (challenge, selection) pair. Persisted alongside the challenge so
   * the "already sent" guard survives a component remount — e.g. Android
   * backgrounding/killing the WebView while the learner checks their email —
   * instead of living only in a `useRef` that resets on every fresh mount. */
  otpRequestedForToken?: string | null;
}

export interface SignupExamType {
  id: string;
  label: string;
  code: string;
  description: string;
}

export interface SignupProfession {
  id: string;
  label: string;
  countryTargets: string[];
  examTypeIds: string[];
  description: string;
}

export interface SignupCatalog {
  examTypes: SignupExamType[];
  professions: SignupProfession[];
  externalAuthProviders: ExternalAuthProvider[];
  /** Admin tunable: one-page signup on, or the previous three-step form. */
  candidateSignupEnabled?: boolean;
  /** Admin tunable: country for the mobile field when none can be worked out. */
  defaultPhoneCountry?: string;
  targetCountryOptions: string[];
}

export interface RegisterLearnerInput {
  email: string;
  /** Omitted only for a new Google or Apple candidate, who has no site password. */
  password?: string | null;
  displayName?: string | null;
  firstName: string;
  lastName: string;
  mobileNumber: string;
  /** Required for the standard signup; omitted for placement signups. */
  examTypeId?: string | null;
  /** Required for the standard signup; omitted for placement signups. */
  professionId?: string | null;
  /** Required for the standard signup; omitted for placement signups. */
  countryTarget?: string | null;
  /** Required for the standard signup; omitted for placement signups. */
  targetExamDate?: string | null;
  agreeToTerms: boolean;
  agreeToPrivacy: boolean;
  marketingOptIn: boolean;
  externalRegistrationToken?: string | null;
  /** "placement" = minimal signup for the free General-English placement test. */
  registrationPurpose?: 'placement' | 'candidate' | null;
  marketingEmailOptIn?: boolean;
  marketingWhatsAppOptIn?: boolean;
  mobileCountryIso?: string | null;
  utmSource?: string | null;
  utmMedium?: string | null;
  utmCampaign?: string | null;
  utmTerm?: string | null;
  utmContent?: string | null;
  referrerUrl?: string | null;
  landingPath?: string | null;
}

export interface ExternalRegistrationPrompt {
  registrationToken: string;
  provider: ExternalAuthProvider;
  email: string;
  firstName: string | null;
  lastName: string | null;
  nextPath: string | null;
}

export type ExternalAuthExchangeResult =
  | { status: 'authenticated'; session: AuthSession; registration: null }
  | { status: 'registration_required'; session: null; registration: ExternalRegistrationPrompt };

export type SignInResult =
  | { status: 'authenticated'; session: AuthSession }
  | { status: 'mfa_required'; challenge: PendingMfaChallenge }
  | { status: 'device_verification_required'; challenge: PendingDeviceChallenge };

/** Narrower than `SignInResult`: completing an MFA challenge/recovery code
 * can never re-request MFA, only succeed outright or (security spec §3.2)
 * bounce into device verification if the account also has a pending device
 * change. Keeping this distinct from `SignInResult` lets callers narrow
 * without an unreachable `mfa_required` branch. */
export type MfaCompletionResult =
  | { status: 'authenticated'; session: AuthSession }
  | { status: 'device_verification_required'; challenge: PendingDeviceChallenge };
