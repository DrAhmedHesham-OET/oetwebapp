'use client';

import { useState, useEffect, useCallback } from 'react';
import Link from 'next/link';
import { MessageSquareText, CheckCircle2, Clock, Send, ChevronRight, RefreshCw } from 'lucide-react';
import { MotionSection, MotionItem } from '@/components/ui/motion-primitives';
import { Card } from '@/components/ui/card';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { InlineAlert } from '@/components/ui/alert';
import { analytics } from '@/lib/analytics';
import { apiClient } from '@/lib/api';

type AskThread = {
  id: string;
  title: string;
  authorDisplayName: string;
  replyCount: number;
  viewCount: number;
  hasExpertAnswer: boolean;
  createdAt: string;
  lastActivityAt: string;
};

type ThreadsResponse = {
  total: number;
  categoryId: string;
  threads: AskThread[];
};

const apiRequest = apiClient.request;

export default function AskAnExpertPage() {
  const [data, setData] = useState<ThreadsResponse | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [replyingTo, setReplyingTo] = useState<string | null>(null);
  const [replyBody, setReplyBody] = useState('');
  const [submitting, setSubmitting] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const d = await apiRequest<ThreadsResponse>('/v1/expert/community/ask-an-expert?page=1&pageSize=50');
      setData(d);
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Failed to load threads');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { load(); analytics.track('expert_ask_an_expert_viewed'); }, [load]);

  const submitReply = async (threadId: string) => {
    if (!replyBody.trim()) return;
    setSubmitting(true);
    try {
      await apiRequest<{ id: string }>(`/v1/expert/community/threads/${threadId}/verified-reply`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ body: replyBody }),
      });
      analytics.track('expert_verified_reply_posted', { threadId });
      setReplyBody('');
      setReplyingTo(null);
      await load();
    } catch {
      setError('Failed to post reply');
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div>
      <div className="max-w-4xl mx-auto px-4 py-8 space-y-6">
        <div className="flex items-center justify-between">
          <div>
            <h1 className="text-2xl font-bold text-navy flex items-center gap-2">
              <MessageSquareText className="w-7 h-7 text-primary" aria-hidden="true" /> Ask a Tutor
            </h1>
            <p className="text-muted mt-1">
              Answer learner questions with verified expert responses.
            </p>
          </div>
          <Button variant="outline" size="sm" onClick={load} disabled={loading}>
            <RefreshCw className={`w-4 h-4 mr-1 ${loading ? 'animate-spin' : ''}`} /> Refresh
          </Button>
        </div>

        {error && (
          <InlineAlert
            variant="error"
            action={<Button type="button" variant="outline" size="sm" onClick={() => void load()}>Retry</Button>}
          >
            {error}
          </InlineAlert>
        )}

        {loading && !data && (
          <div className="space-y-3">{Array.from({ length: 5 }).map((_, i) => <Skeleton key={i} className="h-20 rounded-lg" />)}</div>
        )}

        {data && (
          <MotionSection className="space-y-3">
            <div className="flex gap-3 mb-4">
              <Badge variant="muted">{data.total} questions</Badge>
              <Badge variant="outline">{data.threads.filter(t => !t.hasExpertAnswer).length} unanswered</Badge>
            </div>

            {/* Unanswered first */}
            {[...data.threads].sort((a, b) => (a.hasExpertAnswer === b.hasExpertAnswer ? 0 : a.hasExpertAnswer ? 1 : -1)).map(thread => (
              <MotionItem key={thread.id}>
                <Card className={`p-4 ${!thread.hasExpertAnswer ? 'border-warning/40 bg-warning/5' : ''}`}>
                  <div className="flex items-start justify-between gap-3">
                    <div className="flex-1">
                      <div className="flex items-center gap-2 mb-1">
                        {thread.hasExpertAnswer ? (
                          <Badge variant="default" className="gap-1"><CheckCircle2 className="w-3 h-3" /> Answered</Badge>
                        ) : (
                          <Badge variant="warning" className="gap-1"><Clock className="w-3 h-3" aria-hidden="true" /> Needs Answer</Badge>
                        )}
                        <span className="text-xs text-muted">{thread.replyCount} replies · {thread.viewCount} views</span>
                      </div>
                      <h3 className="font-semibold">{thread.title}</h3>
                      <p className="text-xs text-muted mt-1">
                        by {thread.authorDisplayName} · {new Date(thread.createdAt).toLocaleDateString()}
                      </p>
                    </div>
                    {!thread.hasExpertAnswer && (
                      <Button size="sm" variant="primary" onClick={() => { setReplyingTo(replyingTo === thread.id ? null : thread.id); setReplyBody(''); }}>
                        <Send className="w-4 h-4 mr-1" /> Reply
                      </Button>
                    )}
                    {thread.hasExpertAnswer && (
                      <Link
                        href={`/community/threads/${encodeURIComponent(thread.id)}`}
                        className="flex flex-shrink-0 items-center gap-1 text-sm font-medium text-primary hover:underline"
                        aria-label={`Open thread: ${thread.title}`}
                      >
                        View thread <ChevronRight className="w-4 h-4" />
                      </Link>
                    )}
                  </div>

                  {replyingTo === thread.id && (
                    <div className="mt-4 space-y-3 border-t border-border pt-3">
                      <textarea
                        aria-label="Expert answer"
                        className="w-full rounded-md border border-border bg-surface p-3 text-sm text-navy resize-none focus:ring-2 focus:ring-primary focus:outline-none"
                        rows={4}
                        placeholder="Write your expert-verified answer..."
                        value={replyBody}
                        onChange={(e) => setReplyBody(e.target.value)}
                      />
                      <div className="flex items-center justify-between">
                        <p className="text-xs text-muted">Your reply will be marked as &quot;Expert Verified&quot;</p>
                        <div className="flex gap-2">
                          <Button variant="ghost" size="sm" onClick={() => setReplyingTo(null)}>Cancel</Button>
                          <Button size="sm" onClick={() => submitReply(thread.id)} disabled={submitting || !replyBody.trim()}>
                            {submitting ? 'Posting...' : 'Post Verified Reply'}
                          </Button>
                        </div>
                      </div>
                    </div>
                  )}
                </Card>
              </MotionItem>
            ))}

            {data.threads.length === 0 && (
              <Card className="p-8 text-center text-muted">
                <MessageSquareText className="w-12 h-12 mx-auto mb-3 opacity-30" />
                <p>No questions yet. Learners will post questions in the &quot;Ask a Tutor&quot; forum category.</p>
              </Card>
            )}
          </MotionSection>
        )}
      </div>
    </div>
  );
}
