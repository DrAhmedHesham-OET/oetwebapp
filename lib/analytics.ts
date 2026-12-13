import { ensureFreshAccessToken } from './auth-client';
import { env } from './env';
import { createEventBatcher, type EventBatcher } from './telemetry/event-batcher';

export type EventProperties = Record<string, string | number | boolean | null | undefined>;

const TRACKED_EVENTS = [
  'onboarding_started',
  'onboarding_completed',
  'goals_saved',
  'diagnostic_started',
  'diagnostic_completed',
  'diagnostic_subtest_started',
  'diagnostic_subtest_completed',
  'task_started',
  'task_submitted',
  'evaluation_viewed',
  'revision_started',
  'revision_submitted',
  'mock_started',
  'mock_completed',
  'mock_booking_created',
  'writing_pdf_download_requested',
  'writing_pdf_download_succeeded',
  'writing_pdf_download_failed',
  'review_requested',
  'readiness_viewed',
  'progress_viewed',
  'plan_item_completed',
  'plan_item_skipped',
  'plan_item_rescheduled',
  'subscription_started',
  'subscription_changed',
  'module_entry',
  'free_sample_click',
  'content_view',
  // Expert Console events
  'review_queue_viewed',
  'expert_dashboard_viewed',
  'expert_learners_viewed',
  'review_started',
  'review_draft_saved',
  'review_submitted',
  'peer_review_submitted',
  'calibration_viewed',
  'calibration_case_started',
  'calibration_case_completed',
  'expert_calibration_case_viewed',
  'expert_calibration_draft_saved',
  'expert_calibration_case_submitted',
  'expert_schedule_saved',
  'expert_metrics_viewed',
  'learner_profile_viewed',
  'expert_tutor_sessions_viewed',
  'expert_tutor_session_brief_viewed',
  // Admin / CMS events
  'admin_content_created',
  'admin_content_updated',
  'admin_content_published',
  'admin_content_archived',
  'admin_revision_restored',
  'admin_taxonomy_changed',
  'admin_criteria_changed',
  'admin_ai_config_changed',
  'admin_flag_changed',
  'admin_user_role_changed',
  'admin_billing_action',
  'admin_audit_log_viewed',
  'admin_review_ops_action',
  'admin_quality_analytics_viewed',
  // Learner feature events
  'achievements_viewed',
  'leaderboard_viewed',
  'review_page_viewed',
  'vocabulary_home_viewed',
  'recalls_home_viewed',
  'recalls_words_viewed',
  'recalls_favourites_viewed',
  'recalls_term_favourited',
  'recalls_term_unfavourited',
  'recalls_word_audio_played',
  'recalls_word_audio_blocked',
  // Resume Learning (Listening Recalls)
  'recalls_resume_learning',
  'recalls_progress_reset',
  'recalls_word_marked_studied',
  'recalls_word_bookmarked',
  // Spelling practice / mini spelling test (brief §3B, §3C). Grading is a direct
  // comparison on the server — these events exist for product visibility only and
  // never carry an AI cost.
  'recalls_spelling_practised',
  'recalls_spelling_test_started',
  'recalls_spelling_test_completed',
  'flashcards_viewed',
  'vocab_quiz_viewed',
  'vocab_browse_viewed',
  'vocab_term_detail_viewed',
  'vocab_added',
  'vocab_removed',
  'flashcard_rated',
  'vocab_quiz_started',
  'vocab_quiz_submitted',
  'vocab_daily_set_completed',
  'vocab_saved_from_reading',
  'vocab_saved_from_writing',
  'vocab_saved_from_speaking',
  'vocab_saved_from_listening',
  'vocab_saved_from_mock',
  'vocab_gloss_requested',
  'vocab_quiz_history_viewed',
  'grammar_page_viewed',
  'grammar_lesson_viewed',
  'grammar_topic_viewed',
  'grammar_recommendation_clicked',
  'grammar_recommendation_dismissed',
  'grammar_lesson_started',
  'grammar_lesson_completed',
  'grammar_lesson_mastered',
  'grammar_exercise_submitted',
  'grammar_paywall_shown',
  'grammar_paywall_upgrade_clicked',
  'grammar_draft_generated',
  'grammar_draft_rejected',
  'lessons_page_viewed',
  'video_lesson_viewed',
  'videos_page_viewed',
  'video_detail_viewed',
  'strategies_page_viewed',
  'strategy_guide_viewed',
  'community_page_viewed',
  'forum_thread_viewed',
  'new_thread_page_viewed',
  'study_groups_viewed',
  'pronunciation_page_viewed',
  'pronunciation_drill_viewed',
  'pronunciation_attempt_scored',
  'pronunciation_discrimination_started',
  'pronunciation_discrimination_completed',
  'tutoring_page_viewed',
  'exam_booking_page_viewed',
  // AI Conversation events
  'conversation_page_viewed',
  'conversation_started',
  'conversation_active',
  'conversation_ended',
  'conversation_results_viewed',
  'conversation_transcript_exported',
  // Writing Coach events
  'writing_coach_enabled',
  'writing_coach_suggestion_accepted',
  'writing_coach_suggestion_dismissed',
  // Writing module phase events
  'writing_reading_window_ended',
  'writing_paper_uploaded',
  // Writing drills (case-note selection trainer + letter-building practice)
  'writing_drill_index_viewed',
  'writing_drill_type_viewed',
  'writing_drill_started',
  'writing_drill_graded',
  // Writing revision — rewrite improvement scoring
  'writing_revision_score_computed',
  'writing_revision_submitted',
  // Writing expert review — criterion-tagged inline annotations
  'writing_expert_annotation_added',
  'writing_voice_note_added',
  // Writing weakness analytics dashboard
  'writing_analytics_viewed',
  // Speaking module — CBT at-home exam environment events
  'speaking_cbt_environment_confirmed',
  'speaking_cbt_paper_acknowledged',
  'speaking_cbt_paper_destroyed',
  'speaking_cbt_device_probe_result',
  'speaking_recording_consent_accepted',
  // Speaking module — strict exam-mode time enforcement
  // (Wave 2 of docs/SPEAKING-MODULE-PLAN.md). Fires once per attempt
  // when the audible 30-second warning plays.
  'speaking_time_warning',
  // Speaking module — mock-set orchestrator events (Wave 3 of
  // docs/SPEAKING-MODULE-PLAN.md). Two role-plays attempted as one mock.
  'speaking_mock_set_card_opened',
  'speaking_mock_set_started_orchestrator',
  'speaking_pdf_download_requested',
  'speaking_pdf_download_succeeded',
  'speaking_pdf_download_failed',
  // Marketplace events
  'marketplace_page_viewed',
  'marketplace_submission_created',
  // Content discovery & hierarchy events
  'discover_page_viewed',
  'program_browser_viewed',
  'packages_page_viewed',
  // Admin analytics events
  'admin_cohort_analysis_viewed',
  'admin_content_analytics_viewed',
  'admin_content_effectiveness_viewed',
  'admin_credit_lifecycle_viewed',
  'admin_expert_efficiency_viewed',
  'admin_flag_toggled',
  'admin_free_tier_saved',
  'admin_free_tier_viewed',
  'admin_permissions_updated',
  'admin_playbook_viewed',
  'admin_roles_viewed',
  'admin_sla_health_viewed',
  'admin_subscription_health_viewed',
  'admin_view',
  // Billing events
  'billing_upgrade_path_viewed',
  // Certificate events
  'certificate_downloaded',
  'certificates_viewed',
  // Comparative analytics
  'comparative_analytics_viewed',
  // Exam & feedback events
  'exam_guide_viewed',
  'exam_simulation_viewed',
  'feedback_guide_viewed',
  // Expert extended events
  'expert_ai_prefill_applied',
  'expert_ai_prefill_viewed',
  'expert_ask_an_expert_viewed',
  'expert_mobile_review_opened',
  'expert_mobile_review_submitted',
  'expert_queue_priority_viewed',
  'expert_rubric_reference_viewed',
  'expert_verified_reply_posted',
  // Fluency events
  'fluency_timeline_viewed',
  // Interleaved practice
  'interleaved_practice_viewed',
  // Learner ask-an-expert events
  'learner_ask_an_expert_viewed',
  'learner_expert_question_posted',
  // Onboarding tour events
  'onboarding_tour_completed',
  'onboarding_tour_started',
  // Anchored product-tour + checklist + first-milestone events (onboarding/tour system)
  'tour_started',
  'tour_replayed',
  'tour_step_viewed',
  'tour_step_completed',
  'tour_completed',
  'tour_skipped',
  'tour_dismissed',
  'checklist_item_completed',
  'help_center_opened',
  'welcome_exam_mode_set',
  'welcome_confidence_set',
  'first_practice_started',
  'first_mock_started',
  'first_submission_completed',
  'first_feedback_viewed',
  // Peer review events
  'peer_review_claimed',
  'peer_review_viewed',
  'peer_review_feedback_submitted',
  // Practice events
  'practice_page_viewed',
  // Phrase suggestions events
  'phrase_suggestion_resolved',
  'phrase_suggestions_check',
  // Private speaking events
  'private_speaking_booking_created',
  'private_speaking_booking_rescheduled',
  'private_speaking_page_viewed',
  // Quick session events
  'quick_session_completed',
  'quick_session_started',
  // Referral events
  'referral_code_copied',
  'referral_code_generated',
  'referral_page_viewed',
  'referral_shared_native',
  // Study & reminders events
  'reminders_preferences_saved',
  'score_calculator_viewed',
  'score_guarantee_activated',
  'score_guarantee_claim_submitted',
  'study_commitment_set',
  'study_plan_drift_viewed',
  'study_plan_regenerate_clicked',
  'score_calculator_target_set',
  // Test day events
  'test_day_checklist_toggle',
  // Community events
  'community_threads_viewed',
  'community_thread_viewed',
  'community_thread_created',
  'community_thread_updated',
  'community_thread_deleted',
  'community_reply_posted',
  'community_my_threads_viewed',
  'community_new_thread_viewed',
  'community_edit_thread_viewed',
  'admin_community_thread_deleted',
  // Expert console extended events
  'expert_onboarding_started',
  'expert_onboarding_completed',
  'expert_onboarding_profile_saved',
  'expert_onboarding_qualifications_saved',
  'expert_onboarding_schedule_saved',
  'expert_onboarding_rates_saved',
  'expert_schedule_exception_created',
  // Escalation events
  'escalation_submitted',
  // Achievements extended
  'streak_freeze_used',
  // Expert review extras
  'speaking_voice_note_added',
  'speaking_voice_note_deleted',
  'writing_ai_pre_fill_applied',
  // Admin writing-task authoring workflow (spec §1C / §1E / §19)
  'admin_writing_task_authoring_started',
  'admin_writing_task_draft_saved',
  'admin_writing_task_submitted_for_review',
  'admin_writing_task_approved',
  'admin_writing_task_rejected',
  'admin_writing_task_integrity_ack_blocked',
  // Learner analytics recommendation deep-link (spec §14)
  'writing_analytics_recommendation_clicked',
  // Dual AI + Tutor assessment (spec §12.E)
  'writing_dual_assessment_viewed',
  'writing_tutor_score_received',
  'writing_dual_divergence_wide_observed',
  // Expert auto-assign "Assigned to me" queue (Phase 4)
  'expert_assigned_queue_viewed',
  'expert_assigned_review_opened',
  'expert_review_sla_warning_shown',
  // Generic page view
  'page_viewed',
  // Materials library
  'materials_page_viewed',
  'materials_searched',
  'material_file_downloaded',
  'material_folder_downloaded',
  // A download that failed on a real device: reason code, raw device error (no link), runtime and size. Read on the admin side.
  'material_download_failed',
  // Free Practice Campaign limit state (owner brief 11 Nov 2026): shown, and its packages button pressed. Aggregated on the admin page.
  'free_practice_cta_impression',
  'free_practice_cta_click',
  // One-time Free Practice Trial (owner specification 8 Dec 2026): a trial message shown, and its upgrade button pressed.
  'free_trial_message_impression',
  'free_trial_upgrade_click',
  // Incident hotfix 11 Dec 2026: redacted diagnostics only (route, error code, status), never a token or credential.
  'free_trial_claim_failed',
  'free_trial_catalog_failed',
  // Desktop app (plan 14 Dec 2026): time from launch to the first painted page, app version and OS. No personal data.
  'desktop_startup',
] as const;

export type AnalyticsEvent = typeof TRACKED_EVENTS[number];

type AnalyticsProvider = (event: string, properties?: EventProperties) => Promise<void> | void;

const MAX_BUFFER_SIZE = 1000;
const ANALYTICS_EVENTS_PATH = '/v1/analytics/events';
const ANALYTICS_BATCH_PATH = '/v1/analytics/events/batch';

/**
 * Cookie value exactly as stored. Deliberately not decoded: the CSRF token is
 * compared byte-for-byte against the raw Cookie header server-side, so a
 * decoded value would fail to match.
 */
function readRawCookie(name: string): string | null {
  if (typeof document === 'undefined') {
    return null;
  }

  const match = document.cookie.match(new RegExp(`(?:^|;\\s*)${name}=([^;]+)`));
  return match ? match[1] : null;
}

type QueuedAnalyticsEvent = { eventName: string; properties?: EventProperties };

/** Events waiting this long, or this many, are sent together as one request. */
const ANALYTICS_BATCH_SIZE = 20;
const ANALYTICS_FLUSH_INTERVAL_MS = 3000;
/** The API ignores a batch body larger than 64 KiB, so a bigger one is split before it is sent. */
const MAX_BATCH_BODY_BYTES = 48 * 1024;

/** Set once the API answers the batch route with "no such route": this page load then sends single events. */
let batchEndpointUnavailable = false;

async function postAnalyticsBody(path: string, body: string, keepalive: boolean): Promise<Response | null> {
  const send = async () => {
    const accessToken = await ensureFreshAccessToken();
    if (!accessToken) {
      return null;
    }

    // Send the cookie value verbatim: the proxy compares it byte-for-byte
    // against the raw Cookie header without decoding, so a decoded token
    // would never match.
    const csrfToken = readRawCookie('oet_csrf');

    return fetch(`${env.apiBaseUrl}${path}`, {
      method: 'POST',
      headers: {
        Authorization: `Bearer ${accessToken}`,
        'Content-Type': 'application/json',
        'X-OET-Client-Platform': 'web',
        ...(csrfToken ? { 'x-csrf-token': csrfToken } : {}),
      },
      body,
      // Lets the request outlive the page when the batch is flushed on hide / unload.
      ...(keepalive ? { keepalive: true } : {}),
    });
  };

  let response = await send();

  // A token refresh rotates the CSRF cookie, so an event fired while that
  // was in flight can carry a superseded token and be rejected. Both
  // credentials are re-read on the retry. Without this the event is lost
  // silently, because callers discard transport rejections.
  if (response && (response.status === 401 || response.status === 403)) {
    response = await send();
  }

  return response;
}

async function sendSingleAnalyticsEvent(event: QueuedAnalyticsEvent, keepalive: boolean): Promise<void> {
  const response = await postAnalyticsBody(
    ANALYTICS_EVENTS_PATH,
    JSON.stringify({ eventName: event.eventName, properties: event.properties }),
    keepalive,
  );

  if (response && !response.ok) {
    throw new Error(`Analytics event submission failed with status ${response.status}.`);
  }
}

async function sendEachAnalyticsEvent(events: QueuedAnalyticsEvent[], keepalive: boolean): Promise<void> {
  for (const event of events) {
    // One bad event must not cost the rest of the batch.
    await sendSingleAnalyticsEvent(event, keepalive).catch(() => undefined);
  }
}

async function sendAnalyticsBatchBody(events: QueuedAnalyticsEvent[], keepalive: boolean): Promise<void> {
  const body = JSON.stringify({ events });
  if (events.length > 1 && new TextEncoder().encode(body).length > MAX_BATCH_BODY_BYTES) {
    const middle = Math.ceil(events.length / 2);
    await sendAnalyticsBatchBody(events.slice(0, middle), keepalive);
    await sendAnalyticsBatchBody(events.slice(middle), keepalive);
    return;
  }

  const response = await postAnalyticsBody(ANALYTICS_BATCH_PATH, body, keepalive);

  // An older API that has no batch route: stop batching for this page load and replay singly.
  if (response && (response.status === 404 || response.status === 405 || response.status === 501)) {
    batchEndpointUnavailable = true;
    await sendEachAnalyticsEvent(events, keepalive);
    return;
  }

  if (response && !response.ok) {
    throw new Error(`Analytics batch submission failed with status ${response.status}.`);
  }
}

/** One event goes to the single-event route; two or more share one request. */
async function sendAnalyticsBatch(events: QueuedAnalyticsEvent[], context: { keepalive: boolean }): Promise<void> {
  if (events.length === 1 || batchEndpointUnavailable) {
    await sendEachAnalyticsEvent(events, context.keepalive);
    return;
  }

  await sendAnalyticsBatchBody(events, context.keepalive);
}

class AnalyticsService {
  private enabled = true;
  private provider: AnalyticsProvider | null = null;
  private buffer: Array<{ event: AnalyticsEvent; properties: EventProperties }> = [];
  private transportInitialized = false;
  private batcher: EventBatcher<QueuedAnalyticsEvent> | null = null;

  setProvider(provider: AnalyticsProvider) {
    this.provider = provider;
    // Flush buffered events
    for (const entry of this.buffer) {
      void Promise.resolve(provider(entry.event, entry.properties)).catch(() => undefined);
    }
    this.buffer = [];
  }

  initializeBrowserTransport() {
    if (this.transportInitialized || typeof window === 'undefined') {
      return;
    }

    this.transportInitialized = true;
    // One authenticated request per event (246 call sites) is what this replaces: events
    // are collected for a few seconds and sent together, and flushed when the page is hidden.
    const batcher = createEventBatcher<QueuedAnalyticsEvent>({
      send: sendAnalyticsBatch,
      maxBatchSize: ANALYTICS_BATCH_SIZE,
      flushIntervalMs: ANALYTICS_FLUSH_INTERVAL_MS,
    });
    this.batcher = batcher;
    this.setProvider((event, properties) => {
      batcher.enqueue({ eventName: event, properties });
    });
  }

  /** Sends whatever is queued now. Resolves once it has been sent; never rejects. */
  flush(): Promise<void> {
    return this.batcher?.flush() ?? Promise.resolve();
  }

  track(event: AnalyticsEvent, properties?: EventProperties) {
    if (!this.enabled) return;

    const enriched: EventProperties = {
      ...properties,
      timestamp: new Date().toISOString(),
      deviceType: typeof window !== 'undefined' && window.innerWidth < 768 ? 'mobile' : 'desktop',
    };

    if (this.provider) {
      void Promise.resolve(this.provider(event, enriched)).catch(() => undefined);
    } else {
      // Buffer events until a provider is set
      if (this.buffer.length < MAX_BUFFER_SIZE) {
        this.buffer.push({ event, properties: enriched });
      }
    }
  }

  identify(userId: string, traits?: EventProperties) {
    void userId;
    void traits;
  }

  disable() { this.enabled = false; }
  enable() { this.enabled = true; }
}

export const analytics = new AnalyticsService();

export function initializeAnalyticsTransport() {
  analytics.initializeBrowserTransport();
}

/**
 * Sends whatever analytics is still queued. Called at sign-out while the session is still valid:
 * events are batched for a few seconds, and once the session is gone there is no token to send
 * them with. Never rejects. `maxWaitMs` bounds how long the caller waits for the send to finish
 * (the send itself carries on); without it the promise settles when everything queued is sent.
 */
export function flushAnalytics(maxWaitMs?: number): Promise<void> {
  const flushed = Promise.resolve(analytics.flush());
  if (maxWaitMs === undefined) return flushed;

  return new Promise<void>((resolve) => {
    const timer = setTimeout(resolve, maxWaitMs);
    const finish = () => {
      clearTimeout(timer);
      resolve();
    };
    void flushed.then(finish, finish);
  });
}
