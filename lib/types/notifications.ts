export type NotificationAudienceRole = 'learner' | 'expert' | 'admin';
export type NotificationChannel = 'in_app' | 'email' | 'push' | 'sms' | 'whatsapp';
export type NotificationConsentChannel = 'sms' | 'whatsapp';
export type NotificationSuppressibleChannel = 'email' | 'push' | 'sms' | 'whatsapp';
export type NotificationSeverity = 'info' | 'success' | 'warning' | 'critical';
export type NotificationEmailMode = 'off' | 'immediate' | 'daily_digest';
export type NotificationDeliveryStatus =
  | 'pending'
  | 'sent'
  | 'suppressed'
  | 'failed'
  | 'expired'
  | 'created'
  | 'queued'
  | 'delivered'
  | 'opened'
  | 'clicked'
  | 'bounced'
  | 'unsubscribed';

export interface NotificationFeedItem {
  id: string;
  eventKey: string;
  category: string;
  title: string;
  body: string;
  actionUrl: string | null;
  severity: NotificationSeverity;
  isRead: boolean;
  channels: NotificationChannel[];
  createdAt: string;
  readAt: string | null;
}

export interface NotificationEventPreferencePayload {
  inAppEnabled: boolean | null;
  emailEnabled: boolean | null;
  pushEnabled: boolean | null;
  emailMode: NotificationEmailMode | null;
}

/** The five candidate-facing notification groups. Event-level routing stays in `eventPreferences`; a group is a derived view. */
export type NotificationGroupKey = 'essential' | 'results' | 'classes' | 'motivation' | 'offers';

export interface NotificationGroupChannel {
  /** True when at least one event in the group delivers on this channel. */
  enabled: boolean;
  /** True when the candidate stored individual choices inside the group that disagree with the group state. */
  customised: boolean;
}

export interface NotificationGroupPreference {
  key: NotificationGroupKey;
  label: string;
  description: string;
  /** Plain-English example, for instance "Your writing feedback is ready". */
  example: string;
  /** Essential groups are always delivered and cannot be changed. */
  locked: boolean;
  note: string | null;
  defaultEnabled: boolean;
  eventCount: number;
  /** How many events in the group are always sent (policy-protected) whatever the switches say. */
  lockedEventCount: number;
  inApp: NotificationGroupChannel;
  email: NotificationGroupChannel;
  push: NotificationGroupChannel;
}

/** Only the channels that are present are changed, for every unlocked event in the group. */
export interface NotificationGroupPatch {
  inAppEnabled?: boolean;
  emailEnabled?: boolean;
  pushEnabled?: boolean;
}

export interface NotificationPreferencePayload {
  timezone: string;
  globalInAppEnabled: boolean;
  globalEmailEnabled: boolean;
  globalPushEnabled: boolean;
  quietHoursEnabled: boolean;
  quietHoursStartLocalTime: string | null;
  quietHoursEndLocalTime: string | null;
  eventPreferences: Record<string, NotificationEventPreferencePayload>;
  legacyLearnerSettings: Record<string, unknown>;
  /** Candidate accounts only: the five notification groups, derived from the stored per-event choices. */
  groups?: NotificationGroupPreference[] | null;
}

export interface NotificationPreferencePatchRequest {
  timezone?: string;
  globalInAppEnabled?: boolean;
  globalEmailEnabled?: boolean;
  globalPushEnabled?: boolean;
  quietHoursEnabled?: boolean;
  quietHoursStartLocalTime?: string | null;
  quietHoursEndLocalTime?: string | null;
  eventPreferences?: Record<string, NotificationEventPreferencePayload>;
  /** Candidate accounts only. Applied after `eventPreferences`; protected events and the locked group are never changed. */
  groupPreferences?: Partial<Record<NotificationGroupKey, NotificationGroupPatch>>;
}

export interface PushSubscriptionPayload {
  endpoint: string;
  p256dh: string;
  auth: string;
  expiresAt: string | null;
  userAgent: string | null;
}

export interface PushSubscriptionRegistrationResponse {
  subscriptionId: string;
}

export interface PushConfigurationResponse {
  enabled: boolean;
  publicKey: string;
}

export type NativePushPlatform = 'android' | 'ios' | 'web';

export interface NativePushTokenRegistrationRequest {
  token: string;
  platform: NativePushPlatform;
}

export interface NativePushTokenRegistrationResponse {
  tokenId: string;
}

export interface NotificationConsentItem {
  authAccountId: string;
  channel: NotificationConsentChannel;
  category: string;
  isGranted: boolean;
  requiresExplicitConsent: boolean;
  source: string;
  reason: string | null;
  grantedAt: string | null;
  revokedAt: string | null;
  updatedAt: string;
}

export interface NotificationConsentUpdateRequest {
  isGranted: boolean;
  source?: string | null;
  reason?: string | null;
  category?: string | null;
}

export interface AdminNotificationConsentResponse {
  items: NotificationConsentItem[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface NotificationSuppressionItem {
  id: string;
  authAccountId: string;
  channel: NotificationSuppressibleChannel;
  eventKey: string | null;
  isActive: boolean;
  reasonCode: string;
  reason: string | null;
  startsAt: string | null;
  expiresAt: string | null;
  createdAt: string;
  updatedAt: string;
  releasedAt: string | null;
  createdByAdminName: string;
  releasedByAdminName: string | null;
}

export interface AdminNotificationSuppressionCreateRequest {
  authAccountId: string;
  channel: NotificationSuppressibleChannel;
  eventKey?: string | null;
  reasonCode: string;
  reason?: string | null;
  startsAt?: string | null;
  expiresAt?: string | null;
}

export interface AdminNotificationSuppressionResponse {
  items: NotificationSuppressionItem[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface NotificationFeedResponse {
  items: NotificationFeedItem[];
  totalCount: number;
  unreadCount: number;
  page: number;
  pageSize: number;
}

export interface AdminNotificationCatalogEntry {
  eventKey: string;
  audienceRole: NotificationAudienceRole;
  category: string;
  label: string;
  description: string;
  defaultSeverity: NotificationSeverity;
  defaultInAppEnabled: boolean;
  defaultEmailEnabled: boolean;
  defaultPushEnabled: boolean;
  defaultSmsEnabled: boolean;
  defaultWhatsAppEnabled: boolean;
  defaultEmailMode: NotificationEmailMode;
  isPolicyProtected: boolean;
  /** The candidate-facing group of a learner event (null for expert and admin events). */
  group?: NotificationGroupKey | null;
}

export interface AdminNotificationPolicyRow {
  audienceRole: NotificationAudienceRole;
  eventKey: string;
  category: string;
  label: string;
  inAppEnabled: boolean;
  emailEnabled: boolean;
  pushEnabled: boolean;
  emailMode: NotificationEmailMode;
  maxDeliveriesPerHour: number | null;
  maxDeliveriesPerDay: number | null;
  isPolicyProtected: boolean;
  isOverride: boolean;
  updatedAt: string | null;
  updatedByAdminId: string | null;
  updatedByAdminName: string | null;
}

export interface AdminNotificationPoliciesResponse {
  globalEmailEnabledByAudience: Record<NotificationAudienceRole, boolean>;
  globalChannelEnabledByAudience?: Record<NotificationAudienceRole, AdminNotificationAudienceChannelPolicy>;
  rows: AdminNotificationPolicyRow[];
}

export interface AdminNotificationAudienceChannelPolicy {
  inAppEnabled: boolean;
  emailEnabled: boolean;
  pushEnabled: boolean;
}

export interface AdminNotificationHealthChannelSnapshot {
  channel: NotificationChannel;
  sentLast24Hours: number;
  failedLast24Hours: number;
  suppressedLast24Hours: number;
}

export interface AdminNotificationFailureQueueItem {
  eventId: string;
  eventKey: string;
  audienceRole: NotificationAudienceRole;
  channel: NotificationChannel;
  status: NotificationDeliveryStatus;
  errorCode: string | null;
  errorMessage: string | null;
  attemptedAt: string;
}

export interface AdminNotificationHealthSnapshot {
  generatedAt: string;
  queuedEvents: number;
  failedEvents: number;
  unreadInboxItems: number;
  failedDeliveriesLast24Hours: number;
  pendingDigestJobs: number;
  activePushSubscriptions: number;
  expiredPushSubscriptions: number;
  channels: AdminNotificationHealthChannelSnapshot[];
  failureQueue: AdminNotificationFailureQueueItem[];
}

export interface NotificationDeliveryAttemptItem {
  id: string;
  eventId: string;
  eventKey: string;
  audienceRole: NotificationAudienceRole;
  channel: NotificationChannel;
  status: NotificationDeliveryStatus;
  provider: string | null;
  errorCode: string | null;
  errorMessage: string | null;
  attemptedAt: string;
  completedAt: string | null;
}

export interface NotificationDeliveryAttemptResponse {
  items: NotificationDeliveryAttemptItem[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface NotificationRealtimeEnvelope {
  type: string;
  notification: NotificationFeedItem;
  unreadCount: number;
}

export interface AdminNotificationTestEmailRequest {
  recipientEmail: string;
  eventKey: string;
  audienceRole: NotificationAudienceRole;
}

export interface AdminEmailOtpDeliveryItem {
  challengeId: string;
  purpose: string;
  deliveryStatus: string | null;
  deliveryReason: string | null;
  createdAt: string;
  sentAt: string | null;
  deliveryUpdatedAt: string | null;
}

export interface AdminBrevoBlocklistItem {
  found: boolean;
  email: string | null;
  reasonCode: string | null;
  reasonMessage: string | null;
  senderEmail: string | null;
  blockedAt: string | null;
  lookupError: string | null;
}

export interface AdminEmailDeliveryInspectResponse {
  email: string;
  normalizedEmail: string;
  authAccountId: string | null;
  marketingOptIn: boolean | null;
  authOtpUnblocked: boolean;
  activeSuppressions: NotificationSuppressionItem[];
  latestOtp: AdminEmailOtpDeliveryItem | null;
  brevoBlocklist: AdminBrevoBlocklistItem;
}

export interface AdminEmailDeliveryUnblockResponse {
  email: string;
  normalizedEmail: string;
  authAccountId: string | null;
  brevoUnblocked: boolean;
  brevoWasBlocked: boolean;
  releasedSuppressionCount: number;
  releasedSuppressionIds: string[];
}
