import type { BadgeTone } from '@/components/admin/ui/badge';
import type {
  EmailCampaignAudienceMode,
  EmailCampaignDestinationKind,
  EmailCampaignInput,
  EmailCampaignRecipientStatus,
  EmailCampaignRoundState,
  EmailCampaignRoundView,
  EmailCampaignStatus,
  EmailCampaignTotals,
  EmailCampaignView,
} from '@/lib/api/admin-email-campaigns';
import { LONDON_TIME_ZONE, formatInTimeZone } from '@/lib/domain/local-time';

/** The route of Admin > Settings > All backend tunables (the server's `settingsPath` is only a placeholder). */
export const TUNABLES_PATH = '/admin/settings/tunables';
export const LIST_PATH = '/admin/marketing/email-campaigns';

/** The message every screen shows to the admin: the server's own wording where there is one. */
export function errorMessage(err: unknown, fallback: string): string {
  if (err && typeof err === 'object') {
    const record = err as { userMessage?: unknown; message?: unknown };
    if (typeof record.userMessage === 'string' && record.userMessage.trim()) return record.userMessage;
    if (typeof record.message === 'string' && record.message.trim()) return record.message;
  }
  return fallback;
}

/** The server error code (`audience_changed`, `campaign_has_sends` ...) when the failure came from the API. */
export function errorCode(err: unknown): string {
  if (err && typeof err === 'object') {
    const code = (err as { code?: unknown }).code;
    if (typeof code === 'string') return code;
  }
  return '';
}

/** UK date and time with GMT or BST, for example `27 Nov 2026, 00:00 GMT`. */
export function formatLondon(value: string | null | undefined): string {
  return formatInTimeZone(value, LONDON_TIME_ZONE, 'dateTimeZone', '-');
}

export function formatNumber(value: number | null | undefined): string {
  return typeof value === 'number' && Number.isFinite(value) ? value.toLocaleString('en-GB') : '-';
}

/** `a***@example.com`: enough to recognise your own address, nothing more. */
export function maskEmail(value: string | null | undefined): string {
  const text = (value ?? '').trim();
  const at = text.indexOf('@');
  if (at < 1) return text || '-';
  return `${text.slice(0, 1)}***${text.slice(at)}`;
}

// ── Statuses ──────────────────────────────────────────────────────────────

export const STATUS_LABEL: Record<EmailCampaignStatus, string> = {
  draft: 'Draft',
  scheduled: 'Scheduled',
  sending: 'Sending',
  paused: 'Paused',
  completed: 'Completed',
  cancelled: 'Cancelled',
};

export function statusLabel(status: string): string {
  return STATUS_LABEL[status as EmailCampaignStatus] ?? status;
}

export function statusTone(status: string): BadgeTone {
  switch (status) {
    case 'scheduled':
      return 'info';
    case 'sending':
      return 'primary';
    case 'paused':
      return 'warning';
    case 'completed':
      return 'success';
    case 'cancelled':
      return 'secondary';
    default:
      return 'default';
  }
}

export function roundStateLabel(state: EmailCampaignRoundState): string {
  return statusLabel(state);
}

export const RECIPIENT_STATUS_LABEL: Record<EmailCampaignRecipientStatus, string> = {
  queued: 'Queued',
  sending: 'Sending',
  sent: 'Sent',
  delivered: 'Delivered',
  failed: 'Failed',
  bounced: 'Bounced',
  skipped: 'Skipped',
  cancelled: 'Cancelled',
};

export function recipientStatusTone(status: string): BadgeTone {
  switch (status) {
    case 'sent':
      return 'info';
    case 'delivered':
      return 'success';
    case 'failed':
    case 'bounced':
      return 'danger';
    case 'skipped':
      return 'warning';
    case 'cancelled':
      return 'secondary';
    default:
      return 'default';
  }
}

/** What the sent / delivered numbers mean, shown wherever they appear. */
export const DELIVERY_LEGEND =
  'Sent = accepted by the mail provider. Delivered only appears when the provider confirms it. Clicks can include mail-security scanners.';

export function describeRound(round: EmailCampaignRoundView): string {
  if (round.mode !== 'resend') {
    return round.requestedBatchSize ? `Next ${formatNumber(round.requestedBatchSize)}` : 'All remaining';
  }
  if (round.resendScope === 'failed') return 'Send again: failed ones';
  if (round.resendScope === 'all') return 'Send again: everyone sent';
  return 'Send again: one earlier round';
}

export function totalsLine(totals: EmailCampaignTotals): string {
  return `${formatNumber(totals.sent)} sent, ${formatNumber(totals.delivered)} delivered, ${formatNumber(totals.failed)} failed, ${formatNumber(totals.clicked)} clicked`;
}

// ── The editor form ───────────────────────────────────────────────────────

export interface CampaignForm {
  name: string;
  subject: string;
  preheader: string;
  headline: string;
  body: string;
  imageAltText: string;
  ctaLabel: string;
  destinationKind: EmailCampaignDestinationKind;
  destinationValue: string;
  couponId: string;
  termsText: string;
  audienceMode: EmailCampaignAudienceMode;
  segmentJson: string;
  isTemplate: boolean;
}

export function emptyForm(audienceMode: EmailCampaignAudienceMode = 'all_registered'): CampaignForm {
  return {
    name: '',
    subject: '',
    preheader: '',
    headline: '',
    body: '',
    imageAltText: '',
    ctaLabel: '',
    destinationKind: 'none',
    destinationValue: '',
    couponId: '',
    termsText: '',
    audienceMode,
    segmentJson: '',
    isTemplate: false,
  };
}

export function formFromView(view: EmailCampaignView): CampaignForm {
  return {
    name: view.name ?? '',
    subject: view.subject ?? '',
    preheader: view.preheader ?? '',
    headline: view.headline ?? '',
    body: view.body ?? '',
    imageAltText: view.imageAltText ?? '',
    ctaLabel: view.ctaLabel ?? '',
    destinationKind: view.destinationKind ?? 'none',
    destinationValue: view.destinationValue ?? '',
    couponId: view.couponId ?? '',
    termsText: view.termsText ?? '',
    audienceMode: view.audienceMode ?? 'all_registered',
    segmentJson: !view.segmentJson || view.segmentJson.trim() === '{}' ? '' : view.segmentJson,
    isTemplate: Boolean(view.isTemplate),
  };
}

/**
 * The whole form as the server's input record. An empty text clears an optional field, so every field is sent each time.
 * Fields that do not apply (a web address on a "no button" campaign, the terms line without a code) are sent empty.
 */
export function toInput(form: CampaignForm): EmailCampaignInput {
  const needsValue = form.destinationKind === 'app_page' || form.destinationKind === 'custom_url';
  return {
    name: form.name.trim(),
    subject: form.subject.trim(),
    preheader: form.preheader.trim(),
    headline: form.headline.trim(),
    body: form.body,
    imageAltText: form.imageAltText.trim(),
    ctaLabel: form.ctaLabel.trim(),
    destinationKind: form.destinationKind,
    destinationValue: needsValue ? form.destinationValue.trim() : '',
    couponId: form.couponId,
    termsText: form.couponId ? form.termsText.trim() : '',
    audienceMode: form.audienceMode,
    segmentJson: form.segmentJson.trim(),
    isTemplate: form.isTemplate,
  };
}

/** Same payload, as text: two forms are "the same" when the server would receive the same thing. */
export function inputSignature(form: CampaignForm): string {
  return JSON.stringify(toInput(form));
}

// ── Message markup toolbar ────────────────────────────────────────────────

export type MarkupAction = 'bold' | 'italic' | 'heading' | 'bullet' | 'link';

export interface MarkupEdit {
  text: string;
  start: number;
  end: number;
}

function wrapSelection(text: string, start: number, end: number, open: string, close: string, placeholder: string): MarkupEdit {
  const selected = text.slice(start, end);
  const inner = selected || placeholder;
  const next = text.slice(0, start) + open + inner + close + text.slice(end);
  return { text: next, start: start + open.length, end: start + open.length + inner.length };
}

function mapLines(text: string, start: number, end: number, transform: (lines: string[]) => string[]): MarkupEdit {
  const lineStart = start === 0 ? 0 : text.lastIndexOf('\n', start - 1) + 1;
  const found = text.indexOf('\n', end);
  const lineEnd = found === -1 ? text.length : found;
  const block = text.slice(lineStart, lineEnd);
  const replaced = transform(block.split('\n')).join('\n');
  return { text: text.slice(0, lineStart) + replaced + text.slice(lineEnd), start: lineStart, end: lineStart + replaced.length };
}

/** Inserts the safe markup around the selection (or on the selected lines). Raw HTML is never produced. */
export function applyMarkup(action: MarkupAction, text: string, start: number, end: number): MarkupEdit {
  switch (action) {
    case 'bold':
      return wrapSelection(text, start, end, '**', '**', 'bold text');
    case 'italic':
      return wrapSelection(text, start, end, '*', '*', 'italic text');
    case 'link': {
      const label = text.slice(start, end) || 'link text';
      const url = 'https://';
      const insert = `[${label}](${url})`;
      const urlStart = start + label.length + 3;
      return { text: text.slice(0, start) + insert + text.slice(end), start: urlStart, end: urlStart + url.length };
    }
    case 'heading':
      return mapLines(text, start, end, (lines) =>
        lines.map((line, index) => {
          if (index > 0) return line;
          return line.startsWith('## ') ? line.slice(3) : `## ${line.replace(/^-\s+/, '')}`;
        }),
      );
    case 'bullet':
      return mapLines(text, start, end, (lines) => {
        const filled = lines.filter((line) => line.trim().length > 0);
        const allBullets = filled.length > 0 && filled.every((line) => line.startsWith('- '));
        return lines.map((line) => {
          if (allBullets) return line.startsWith('- ') ? line.slice(2) : line;
          if (line.trim().length === 0 && lines.length > 1) return line;
          return line.startsWith('- ') ? line : `- ${line.replace(/^##\s+/, '')}`;
        });
      });
    default:
      return { text, start, end };
  }
}

export const MARKUP_HELP =
  'Blank line = new paragraph. ## Heading. Lines starting "- " are bullets. **bold**, *italic*, [label](https://address). Raw HTML is not accepted.';

// ── Audience ──────────────────────────────────────────────────────────────

export const AUDIENCE_OPTIONS: ReadonlyArray<{ value: EmailCampaignAudienceMode; title: string; help: string }> = [
  {
    value: 'all_registered',
    title: 'Everyone registered (not unsubscribed)',
    help: 'Every verified account that has not unsubscribed or been suppressed, Google and Apple sign-ins included.',
  },
  {
    value: 'opted_in',
    title: 'Only people who ticked the marketing box',
    help: 'Only accounts that agreed to marketing email when they registered. The safer legal choice.',
  },
];

export const SEGMENT_HELP =
  '{} (or blank) means everyone in the audience above. Filters: roles (learner, expert, admin, sponsor), professions (for example nursing, medicine), subscriptionStatus (for example active, expired, cancelled) and plans (the plan code). People must match every filter. Example: {"professions":["nursing"],"subscriptionStatus":["active"]}. A segment that cannot be understood is refused when you save.';

export function newRequestKey(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID().replace(/-/g, '');
  }
  // Very old browsers only: 32 hex characters from Math.random is still unique enough for one admin's confirmations.
  let key = '';
  for (let i = 0; i < 32; i += 1) key += Math.floor(Math.random() * 16).toString(16);
  return key;
}
