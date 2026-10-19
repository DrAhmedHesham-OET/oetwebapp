'use client';

/**
 * Phase 7 (C.3) of the OET Speaking module plan.
 *
 * Modal banner shown before any audio/video capture begins. The learner
 * MUST explicitly accept the relevant consent before they can record.
 * Captures the current consent version (`recording.v1` or
 * `live_video_with_tutor.v1` for live tutor rooms) by posting to
 * `/v1/speaking/consents` via `lib/api/speaking-compliance.ts`.
 *
 * Returns `null` after the learner accepts, freeing the wrapping page to
 * mount its recorder. Failure to post the consent keeps the modal open
 * and surfaces an error so the recorder never starts without a record.
 */

import { useCallback, useEffect, useId, useMemo, useState } from 'react';
import { AlertTriangle, Loader2, ShieldCheck } from 'lucide-react';

import { Button } from '@/components/ui/button';
import { apiClient } from '@/lib/api';
import {
  recordSpeakingConsent,
  type SpeakingConsentType,
} from '@/lib/api/speaking-compliance';
import { recordConsent } from '@/lib/api/speaking-sessions';

const FALLBACK_DISCLAIMER =
  'Practice estimate only. This is not an official OET score or result.';

const FALLBACK_RECORDING_BODY =
  'Your voice is processed during the session to provide AI-powered speaking practice and feedback. Recordings are kept for a limited period. A recording may be selected, with your identity hidden from the reviewer, as an example for quality assurance and calibration of our AI grader; selected recordings are kept for up to 365 days and may be listened to by qualified expert reviewers for that purpose only. You can delete a recording at any time, which also removes it from review.';

const FALLBACK_LIVE_VIDEO_BODY =
  'By joining a live tutor session you agree to share your audio and video with the tutor in real time. The session is recorded for review and stored securely until the retention period elapses.';

interface ComplianceCopy {
  consentText?: unknown;
  scoreDisclaimer?: unknown;
  speakingSimulationV11RetentionNotice?: unknown;
}

export type SpeakingSessionMode = 'ai' | 'live_tutor';

export interface SpeakingConsentBannerProps {
  sessionMode: SpeakingSessionMode;
  /** Speaking session whose recorder gate must be opened after compliance consent. */
  sessionId?: string;
  /** Invoked once the consent row has been written successfully. */
  onAccepted: () => void;
  /** Optional explicit consent version override (testing). */
  consentVersionOverride?: string;
  /** Test hook — replace the API call with an injected promise. */
  postConsent?: (input: {
    consentType: SpeakingConsentType;
    consentVersion?: string;
  }) => Promise<unknown>;
}

function resolveConsentType(mode: SpeakingSessionMode): SpeakingConsentType {
  return mode === 'live_tutor' ? 'live_video_with_tutor' : 'recording';
}

export function SpeakingConsentBanner({
  sessionMode,
  sessionId,
  onAccepted,
  consentVersionOverride,
  postConsent,
}: SpeakingConsentBannerProps) {
  const consentType = useMemo(() => resolveConsentType(sessionMode), [sessionMode]);
  const titleId = useId();
  const descId = useId();
  const [accepting, setAccepting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [accepted, setAccepted] = useState(false);
  const [serverDisclaimer, setServerDisclaimer] = useState<string>(FALLBACK_DISCLAIMER);
  const [serverConsentText, setServerConsentText] = useState<string | null>(null);
  const [serverRetentionNotice, setServerRetentionNotice] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    apiClient
      .request<ComplianceCopy>('/v1/speaking/compliance')
      .then((data) => {
        if (cancelled) return;
        if (typeof data.scoreDisclaimer === 'string' && data.scoreDisclaimer.trim().length > 0) {
          setServerDisclaimer(data.scoreDisclaimer);
        }
        if (typeof data.consentText === 'string' && data.consentText.trim().length > 0) {
          setServerConsentText(data.consentText);
        }
        if (typeof data.speakingSimulationV11RetentionNotice === 'string'
          && data.speakingSimulationV11RetentionNotice.trim().length > 0) {
          setServerRetentionNotice(data.speakingSimulationV11RetentionNotice);
        }
      })
      .catch(() => {
        // Silent — fall through to the static copy below.
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const bodyCopy =
    serverConsentText
      ?? (sessionMode === 'live_tutor' ? FALLBACK_LIVE_VIDEO_BODY : FALLBACK_RECORDING_BODY);

  const handleAccept = useCallback(async () => {
    setError(null);
    setAccepting(true);
    try {
      const post =
        postConsent ??
        ((input: { consentType: SpeakingConsentType; consentVersion?: string }) =>
          recordSpeakingConsent(input));
      if (sessionMode === 'live_tutor') {
        await post({ consentType: 'recording' });
        await post({ consentType: 'tutor_review' });
        await post({ consentType: 'retention' });
        await post({ consentType: 'live_video_with_tutor' });
      } else {
        await post({ consentType, consentVersion: consentVersionOverride });
        await post({ consentType: 'ai_processing' });
        await post({ consentType: 'retention' });
      }
      if (sessionId) {
        await recordConsent(sessionId, consentVersionOverride ?? 'recording.v1');
      }
      setAccepted(true);
      onAccepted();
    } catch (e) {
      const msg = e instanceof Error ? e.message : 'Could not record consent. Please try again.';
      setError(msg);
    } finally {
      setAccepting(false);
    }
  }, [consentType, consentVersionOverride, onAccepted, postConsent, sessionId, sessionMode]);

  if (accepted) {
    return null;
  }

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-labelledby={titleId}
      aria-describedby={descId}
      className="overlay-safe-area fixed inset-0 z-50 flex items-end justify-center bg-navy/60 sm:items-center"
      data-testid="speaking-consent-banner"
    >
      <div className="max-h-[calc(100dvh-2rem-var(--safe-area-inset-top)-var(--safe-area-inset-bottom))] w-full max-w-lg overflow-y-auto rounded-2xl bg-surface p-6 shadow-2xl">
        <div className="mb-4 flex items-start gap-3">
          <ShieldCheck className="mt-0.5 h-6 w-6 shrink-0 text-success-strong" aria-hidden />
          <div>
            <h2 id={titleId} className="text-lg font-semibold text-foreground">
              {sessionMode === 'live_tutor'
                ? 'Consent to record live tutor session'
                : 'Consent to record this practice session'}
            </h2>
            <p className="mt-1 text-sm text-muted">
              We need a one-time confirmation before recording starts.
            </p>
          </div>
        </div>

        <div id={descId} className="space-y-3 text-sm leading-relaxed text-foreground">
          <p>{bodyCopy}</p>
          {serverRetentionNotice ? (
            <p className="rounded-lg border border-border bg-background-light p-3 text-xs leading-relaxed text-muted">
              {serverRetentionNotice}
            </p>
          ) : null}
          <div className="flex items-start gap-2 rounded-lg border border-warning/30 bg-warning/10 p-3 text-warning-strong">
            <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />
            <p className="text-xs">{serverDisclaimer}</p>
          </div>
        </div>

        {error ? (
          <p
            role="alert"
            className="mt-3 rounded-md border border-danger/30 bg-danger/10 p-2 text-xs text-danger-strong"
          >
            {error}
          </p>
        ) : null}

        <div className="mt-5 flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          <Button
            type="button"
            variant="primary"
            disabled={accepting}
            onClick={() => void handleAccept()}
            data-testid="speaking-consent-accept"
          >
            {accepting ? (
              <>
                <Loader2 className="mr-2 h-4 w-4 animate-spin" aria-hidden />
                Saving consent…
              </>
            ) : (
              'I consent, start recording'
            )}
          </Button>
        </div>
      </div>
    </div>
  );
}

export default SpeakingConsentBanner;
