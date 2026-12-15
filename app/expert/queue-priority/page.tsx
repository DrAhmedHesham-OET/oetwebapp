'use client';

import { useCallback, useEffect, useState } from 'react';
import Link from 'next/link';
import { AlertOctagon, AlertTriangle, ChevronRight, Clock, CheckCircle2, Inbox, RefreshCw } from 'lucide-react';
import { MotionSection, MotionItem } from '@/components/ui/motion-primitives';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { Badge } from '@/components/ui/badge';
import { Skeleton } from '@/components/ui/skeleton';
import { ExpertRouteHero, ExpertRouteWorkspace } from '@/components/domain/expert-route-surface';
import { analytics } from '@/lib/analytics';
import { apiClient, isApiError } from '@/lib/api';

interface QueueItem {
  assignmentId: string; reviewRequestId: string; attemptId: string; subtestCode: string;
  priority: string; reasons: string[]; daysToExam: number | null; slaRemainingHours: number;
  isResubmission: boolean; turnaround: string; hoursWaiting: number; createdAt: string;
}

interface QueueData {
  items: QueueItem[];
  summary: { total: number; critical: number; high: number; normal: number };
}

const apiRequest = apiClient.request;

const PRIORITY_CONFIG: Record<string, { icon: typeof AlertOctagon; color: string; bg: string }> = {
  critical: { icon: AlertOctagon, color: 'text-danger-strong', bg: 'bg-danger/10 dark:bg-danger/15 border-danger/30' },
  high: { icon: AlertTriangle, color: 'text-warning-strong', bg: 'bg-warning/10 dark:bg-warning/15 border-warning/30' },
  normal: { icon: CheckCircle2, color: 'text-muted', bg: 'border-border' },
};

export default function QueuePriorityPage() {
  const [data, setData] = useState<QueueData | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setData(await apiRequest<QueueData>('/v1/expert/queue-priority'));
    } catch (err) {
      setError(isApiError(err) ? err.userMessage : 'Failed to load the priority queue. Please try again.');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    analytics.track('expert_queue_priority_viewed');
    void load();
  }, [load]);

  return (
    <ExpertRouteWorkspace>
        <ExpertRouteHero
          title="Review Queue: Priority View"
          description="See why each review is prioritised and triage accordingly."
          icon={AlertTriangle}
        />

        {loading ? (
          <div className="space-y-3">{Array.from({ length: 5 }).map((_, i) => <Skeleton key={i} className="h-24 rounded-xl" />)}</div>
        ) : error ? (
          <Card className="p-8 text-center">
            <AlertTriangle className="w-8 h-8 mx-auto mb-3 text-warning-strong" />
            <p className="font-medium">{error}</p>
            <Button variant="outline" size="sm" className="mt-4" onClick={() => void load()}>
              <RefreshCw className="w-4 h-4 mr-1" /> Retry
            </Button>
          </Card>
        ) : !data || data.items.length === 0 ? (
          <Card className="p-8 text-center text-muted"><Inbox className="w-8 h-8 mx-auto mb-3 opacity-50" /><p>No assigned reviews in your queue.</p></Card>
        ) : (
          <MotionSection className="space-y-6">
            {/* Summary */}
            <div className="grid grid-cols-4 gap-3">
              <Card className="p-3 text-center"><p className="text-2xl font-bold">{data.summary.total}</p><p className="text-xs text-muted">Total</p></Card>
              <Card className="p-3 text-center bg-danger/10 dark:bg-danger/15"><p className="text-2xl font-bold text-danger-strong">{data.summary.critical}</p><p className="text-xs text-danger-strong">Critical</p></Card>
              <Card className="p-3 text-center bg-warning/10 dark:bg-warning/15"><p className="text-2xl font-bold text-warning-strong">{data.summary.high}</p><p className="text-xs text-warning-strong">High</p></Card>
              <Card className="p-3 text-center"><p className="text-2xl font-bold">{data.summary.normal}</p><p className="text-xs text-muted">Normal</p></Card>
            </div>

            {/* Queue items */}
            <div className="space-y-3">
              {data.items.map(item => {
                const cfg = PRIORITY_CONFIG[item.priority] ?? PRIORITY_CONFIG.normal;
                const Icon = cfg.icon;
                return (
                  <MotionItem key={item.assignmentId}>
                    <Link
                      href={
                        item.subtestCode?.toLowerCase() === 'writing'
                          ? `/expert/review/writing/${encodeURIComponent(item.attemptId || item.reviewRequestId)}`
                          : `/expert/review/${encodeURIComponent(item.reviewRequestId)}`
                      }
                      className="block rounded-xl focus:outline-none focus-visible:ring-2 focus-visible:ring-primary/40"
                      aria-label={`Open ${item.subtestCode} review ${item.reviewRequestId}`}
                    >
                      <Card className={`p-4 border transition-colors hover:border-primary/40 ${cfg.bg}`}>
                        <div className="flex items-start gap-3">
                          <Icon className={`w-5 h-5 mt-0.5 flex-shrink-0 ${cfg.color}`} />
                          <div className="flex-1">
                            <div className="flex items-center gap-2 flex-wrap">
                              <Badge variant={item.priority === 'critical' ? 'danger' : item.priority === 'high' ? 'default' : 'outline'} className="text-3xs capitalize">{item.priority}</Badge>
                              <span className="text-sm font-medium capitalize">{item.subtestCode}</span>
                              {item.isResubmission && <Badge variant="outline" className="text-3xs">Re-submission</Badge>}
                              {item.turnaround === 'express' && <Badge className="text-3xs bg-lavender text-primary dark:bg-primary/20 dark:text-primary">Express</Badge>}
                            </div>
                            <div className="mt-2 space-y-1">
                              {item.reasons.map((reason, i) => <p key={i} className="text-sm text-muted">• {reason}</p>)}
                            </div>
                            <div className="flex gap-4 mt-2 text-xs text-muted">
                              <span><Clock className="w-3 h-3 inline mr-1" />{item.slaRemainingHours}h SLA remaining</span>
                              <span>Waiting: {item.hoursWaiting}h</span>
                              {item.daysToExam !== null && <span>Exam: {item.daysToExam}d away</span>}
                            </div>
                          </div>
                          <ChevronRight className="w-5 h-5 mt-0.5 flex-shrink-0 text-muted" />
                        </div>
                      </Card>
                    </Link>
                  </MotionItem>
                );
              })}
            </div>
          </MotionSection>
        )}
    </ExpertRouteWorkspace>
  );
}
