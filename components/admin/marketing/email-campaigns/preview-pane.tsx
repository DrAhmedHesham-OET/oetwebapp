'use client';

import { useEffect, useMemo, useRef, useState } from 'react';
import { AlertTriangle, Monitor, Smartphone, XCircle } from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import {
  previewEmailCampaign,
  type EmailCampaignInput,
  type EmailCampaignIssue,
  type EmailCampaignPreview,
} from '@/lib/api/admin-email-campaigns';
import { errorMessage, inputSignature, type CampaignForm } from './shared';
import { usePosterDataUrl } from './use-poster-data-url';

const PREVIEW_DELAY_MS = 600;
const WIDTHS = { mobile: 375, desktop: 640 } as const;
type PreviewWidth = keyof typeof WIDTHS;

/** Links inside the preview must not navigate the little frame: it only shows the email. */
const FREEZE_LINKS = '<style>a{pointer-events:none;cursor:default}</style>';

function withFrozenLinks(html: string): string {
  const head = /<head[^>]*>/i.exec(html);
  if (!head) return FREEZE_LINKS + html;
  const at = head.index + head[0].length;
  return html.slice(0, at) + FREEZE_LINKS + html.slice(at);
}

/** The checks list: a blocking issue stops a real send (red), anything else is advice (amber). Saving a draft is never stopped. */
export function IssueList({ issues }: { issues: EmailCampaignIssue[] }) {
  if (issues.length === 0) {
    return <p className="text-sm text-admin-fg-muted">No problems found. Send a test email to check how it really looks.</p>;
  }
  return (
    <ul className="space-y-1.5" aria-label="Checks on this campaign">
      {issues.map((issue, index) => (
        <li
          key={`${issue.code}-${index}`}
          className={
            issue.blocking
              ? 'flex items-start gap-2 text-sm text-[var(--admin-danger)]'
              : 'flex items-start gap-2 text-sm text-[var(--admin-warning)]'
          }
        >
          {issue.blocking ? (
            <XCircle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
          ) : (
            <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
          )}
          <span>
            <span className="sr-only">{issue.blocking ? 'Blocks sending: ' : 'Advice: '}</span>
            {issue.message}
          </span>
        </li>
      ))}
    </ul>
  );
}

/**
 * The email as a recipient sees it, rebuilt by the server from the form as it is now (saved or not). The frame is sandboxed with no
 * permissions: it can show the email but run nothing. Calls are debounced so typing never spams the server.
 */
export function PreviewPane({
  campaignId,
  form,
  savedImageUrl,
}: {
  campaignId: string | null;
  form: CampaignForm;
  savedImageUrl: string | null;
}) {
  const [width, setWidth] = useState<PreviewWidth>('mobile');
  const [preview, setPreview] = useState<EmailCampaignPreview | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const ticketRef = useRef(0);

  const signature = inputSignature(form);
  const input = useMemo(() => JSON.parse(signature) as EmailCampaignInput, [signature]);
  const { dataUrl, failed } = usePosterDataUrl(savedImageUrl);

  useEffect(() => {
    ticketRef.current += 1;
    const ticket = ticketRef.current;
    const timer = setTimeout(async () => {
      setLoading(true);
      try {
        const result = await previewEmailCampaign(campaignId, input);
        if (ticket !== ticketRef.current) return;
        setPreview(result);
        setError(null);
      } catch (err) {
        if (ticket !== ticketRef.current) return;
        setError(errorMessage(err, 'The preview could not be built.'));
      } finally {
        if (ticket === ticketRef.current) setLoading(false);
      }
    }, PREVIEW_DELAY_MS);
    return () => clearTimeout(timer);
  }, [campaignId, input]);

  const srcDoc = useMemo(() => {
    if (!preview) return '';
    const html = savedImageUrl && dataUrl ? preview.html.split(savedImageUrl).join(dataUrl) : preview.html;
    return withFrozenLinks(html);
  }, [preview, savedImageUrl, dataUrl]);

  return (
    <Card>
      <CardHeader>
        <CardTitle>Preview</CardTitle>
        <div className="flex items-center gap-1.5">
          <Button
            type="button"
            size="sm"
            variant={width === 'mobile' ? 'primary' : 'secondary'}
            aria-pressed={width === 'mobile'}
            startIcon={<Smartphone className="h-3.5 w-3.5" />}
            onClick={() => setWidth('mobile')}
          >
            Mobile
          </Button>
          <Button
            type="button"
            size="sm"
            variant={width === 'desktop' ? 'primary' : 'secondary'}
            aria-pressed={width === 'desktop'}
            startIcon={<Monitor className="h-3.5 w-3.5" />}
            onClick={() => setWidth('desktop')}
          >
            Desktop
          </Button>
        </div>
      </CardHeader>
      <CardContent className="space-y-3">
        {preview ? (
          <div className="rounded-admin border border-admin-border bg-admin-bg-subtle px-3 py-2 text-sm">
            <p className="truncate font-semibold text-admin-fg-strong">{preview.subject || '(no subject yet)'}</p>
            {preview.preheader ? <p className="truncate text-xs text-admin-fg-muted">{preview.preheader}</p> : null}
          </div>
        ) : null}

        {preview && preview.sections.length > 0 ? (
          <div className="flex flex-wrap items-center gap-1.5" aria-label="Parts of this email">
            <span className="text-xs text-admin-fg-muted">In this email:</span>
            {preview.sections.map((section) => (
              <Badge key={section} variant="info" size="sm">
                {section}
              </Badge>
            ))}
          </div>
        ) : null}

        {error ? (
          <p role="alert" className="text-sm text-[var(--admin-danger)]">
            {error}
          </p>
        ) : null}
        {loading ? (
          <p role="status" className="text-xs text-admin-fg-muted">
            Updating the preview...
          </p>
        ) : null}

        <div className="overflow-x-auto rounded-admin border border-admin-border bg-admin-bg-subtle p-3">
          {preview ? (
            <iframe
              title={`Email preview at ${width === 'mobile' ? 'phone' : 'desktop'} width`}
              srcDoc={srcDoc}
              sandbox=""
              style={{ width: `${WIDTHS[width]}px`, maxWidth: '100%' }}
              className="mx-auto block h-[640px] rounded-admin bg-white"
            />
          ) : (
            <p className="py-10 text-center text-sm text-admin-fg-muted">{loading ? 'Building the preview...' : 'No preview yet.'}</p>
          )}
        </div>
        {savedImageUrl && failed ? (
          <p className="text-xs text-admin-fg-muted">The poster could not be loaded into this preview. It will still appear in the email.</p>
        ) : null}

        <div className="space-y-1.5">
          <h4 className="text-sm font-semibold text-admin-fg-strong">Checks</h4>
          {preview ? <IssueList issues={preview.issues} /> : <p className="text-sm text-admin-fg-muted">Checking...</p>}
        </div>

        {preview ? (
          <details className="rounded-admin border border-admin-border p-3">
            <summary className="cursor-pointer text-sm font-medium text-admin-fg-strong">Plain-text version</summary>
            <pre className="mt-2 max-h-64 overflow-auto whitespace-pre-wrap break-words text-xs text-admin-fg-default">{preview.text}</pre>
          </details>
        ) : null}
      </CardContent>
    </Card>
  );
}
