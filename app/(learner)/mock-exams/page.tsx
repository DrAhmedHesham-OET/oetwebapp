'use client';

import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { useCallback, useEffect, useState } from 'react';
import { ClipboardList } from 'lucide-react';
import { LearnerPageHero, LearnerSurfaceSectionHeader } from '@/components/domain/learner-surface';
import {
  ACTIVE_SITTING_STATES,
  BALANCE_LABEL,
  CandidateRoutePicker,
  ROUTE_LABEL,
  SITTING_STATE_LABEL,
  errorText,
  heldCount,
} from '@/components/mock-exams/candidate-mock-ui';
import { CandidateScoreChart } from '@/components/mock-exams/candidate-score-chart';
import { InlineAlert } from '@/components/ui/alert';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { ErrorState } from '@/components/ui/empty-error';
import { Checkbox } from '@/components/ui/form-controls';
import { Skeleton } from '@/components/ui/skeleton';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import { isApiError } from '@/lib/api/client';
import {
  acknowledgeMockExamComputerBased,
  createMockExamSitting,
  fetchMockExamCatalogue,
  fetchMockExamDashboard,
  fetchMockExamStatus,
  type MockExamCatalogue,
  type MockExamDashboard,
  type MockExamProduct,
  type MockExamSpeakingRoute,
  type MockExamWritingRoute,
} from '@/lib/api/mock-exams';
import { useAddToCart } from '@/lib/cart/use-add-to-cart';
import { formatMoney } from '@/lib/money';

type Load = 'loading' | 'soon' | 'ready' | 'error';

const SKILL_KEYS = [
  ['listening', 'Listening', 'targetListeningScore'],
  ['reading', 'Reading', 'targetReadingScore'],
  ['writing', 'Writing', 'targetWritingScore'],
  ['speaking', 'Speaking', 'targetSpeakingScore'],
] as const;

/** Mock Examination Centre: balances, open Mocks, results, targets, the catalogue and "Start a new Mock". */
export default function MockExamsPage() {
  const router = useRouter();
  const { timeZone, format } = useLearnerTimeZone();
  const { addToCart, pending: cartPending } = useAddToCart();
  const [load, setLoad] = useState<Load>('loading');
  const [loadError, setLoadError] = useState<string | null>(null);
  const [dashboard, setDashboard] = useState<MockExamDashboard | null>(null);
  const [catalogue, setCatalogue] = useState<MockExamCatalogue | null>(null);
  const [acknowledging, setAcknowledging] = useState(false);
  const [ackError, setAckError] = useState<string | null>(null);
  const [writingRoute, setWritingRoute] = useState<MockExamWritingRoute>('standard');
  const [speakingRoute, setSpeakingRoute] = useState<MockExamSpeakingRoute>('virtual');
  const [creating, setCreating] = useState(false);
  const [createError, setCreateError] = useState<string | null>(null);

  const refresh = useCallback(async () => {
    try {
      const status = await fetchMockExamStatus();
      if (!status.available) {
        setLoad('soon');
        return;
      }
      const [nextDashboard, nextCatalogue] = await Promise.all([fetchMockExamDashboard(), fetchMockExamCatalogue()]);
      setDashboard(nextDashboard);
      setCatalogue(nextCatalogue);
      setLoad('ready');
    } catch (err) {
      if (isApiError(err) && err.code === 'mock_exams_coming_soon') {
        setLoad('soon');
        return;
      }
      setLoadError(errorText(err, 'The Mock Examination Centre could not be loaded.'));
      setLoad('error');
    }
  }, []);

  useEffect(() => {
    void refresh();
  }, [refresh]);

  if (load === 'soon') {
    return (
      <div className="space-y-6">
        <LearnerPageHero
          title="Mock Examination Centre - coming soon"
          description="Full computer-based OET Mock Exams with Listening, Reading, Writing and Speaking in one sitting are on their way. This page will open here when they are ready."
          icon={ClipboardList}
        />
      </div>
    );
  }

  if (load === 'error') {
    return (
      <ErrorState
        message={loadError ?? undefined}
        onRetry={() => {
          setLoad('loading');
          void refresh();
        }}
      />
    );
  }

  if (load === 'loading' || !dashboard || !catalogue) {
    return (
      <div className="space-y-4">
        <Skeleton className="h-32 w-full" />
        <Skeleton className="h-24 w-full" />
        <Skeleton className="h-48 w-full" />
      </div>
    );
  }

  const balances = dashboard.balances;
  const fullMocks = heldCount(balances, 'full_mock');
  const active = dashboard.sittings.filter((s) => ACTIVE_SITTING_STATES.includes(s.state));
  const acknowledged = Boolean(catalogue.acknowledgedAt);
  const upgradeFor = (field: 'writingPersonal' | 'speakingMentor') =>
    catalogue.products.find((p) => p.kind === 'upgrade' && p[field] > 0 && p.eligible) ?? null;
  const missingPersonal = writingRoute === 'personal' && heldCount(balances, 'writing_personal') < 1;
  const missingMentor = speakingRoute === 'mentor' && heldCount(balances, 'speaking_mentor') < 1;
  const latest = dashboard.history.length > 0 ? dashboard.history[dashboard.history.length - 1] : null;

  const acknowledge = async () => {
    setAcknowledging(true);
    setAckError(null);
    try {
      const ack = await acknowledgeMockExamComputerBased();
      setCatalogue({ ...catalogue, acknowledgedAt: ack.acknowledgedAt });
    } catch (err) {
      setAckError(errorText(err, 'Your confirmation could not be saved. Please try again.'));
    } finally {
      setAcknowledging(false);
    }
  };

  const purchaseBlock = (product: MockExamProduct): string | null => {
    if (!product.eligible) return 'Not available for your profession.';
    if (product.kind === 'bundle' && catalogue.purchasableFullMocks < product.fullMocks) {
      return catalogue.purchasableFullMocks === 0
        ? 'No new Full Mock is available for your profession right now.'
        : `Only ${catalogue.purchasableFullMocks} new Full Mock${catalogue.purchasableFullMocks === 1 ? ' is' : 's are'} available for your profession right now.`;
    }
    if (!acknowledged) return 'Tick the computer-based confirmation above first.';
    return null;
  };

  const add = (product: MockExamProduct) =>
    addToCart({ code: product.code, kind: 'addon', name: product.name, price: product.price, currency: product.currency });

  const startNew = async () => {
    setCreating(true);
    setCreateError(null);
    try {
      const sitting = await createMockExamSitting(writingRoute, speakingRoute, timeZone);
      router.push(`/mock-exams/sittings/${encodeURIComponent(sitting.id)}`);
    } catch (err) {
      setCreateError(errorText(err, 'Your Mock could not be prepared. Please try again.'));
      setCreating(false);
    }
  };

  const upgradeOffer = (field: 'writingPersonal' | 'speakingMentor', label: string) => {
    const product = upgradeFor(field);
    if (!product) return <p className="text-sm text-muted">You do not hold a {label}. It is not on sale right now.</p>;
    const blocked = purchaseBlock(product);
    return (
      <div className="flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-border bg-background-light px-4 py-3">
        <p className="text-sm text-navy">
          You do not hold a {label}. <span className="font-semibold">{product.name}</span> - {formatMoney(product.price, { currency: product.currency })}
          {blocked ? <span className="block text-xs text-muted">{blocked}</span> : null}
        </p>
        <Button size="sm" variant="outline" disabled={Boolean(blocked) || cartPending} onClick={() => add(product)}>
          Add to cart
        </Button>
      </div>
    );
  };

  return (
    <div className="space-y-8">
      <LearnerPageHero
        title="Mock Examination Centre"
        description="Full computer-based OET Mock Exams: Listening, Reading and Writing in one timed sitting, then Speaking. Results are practice Mock results, not official OET results."
        icon={ClipboardList}
      />

      <section className="space-y-3">
        <LearnerSurfaceSectionHeader title="Your Mock balances" />
        <div className="grid gap-3 sm:grid-cols-3">
          {balances.map((b) => (
            <Card key={b.kind} padding="md">
              <p className="text-sm font-semibold text-navy">{BALANCE_LABEL[b.kind] ?? b.kind}</p>
              <p className="mt-1 text-3xl font-bold text-navy tabular-nums">{b.available}</p>
              <p className="text-xs text-muted">
                available · {b.inUse} in use{b.nextExpiry ? ` · next expiry ${format(b.nextExpiry, 'date')}` : ''}
              </p>
            </Card>
          ))}
        </div>
      </section>

      {active.length > 0 ? (
        <section className="space-y-3">
          <LearnerSurfaceSectionHeader title="Your open Mocks" />
          {active.map((s) => (
            <Card key={s.id} padding="md" className="flex flex-wrap items-center justify-between gap-3">
              <div>
                <p className="font-semibold text-navy">{s.reference}</p>
                <p className="text-sm text-muted">
                  Writing: {ROUTE_LABEL[s.writingRoute]} · Speaking: {ROUTE_LABEL[s.speakingRoute]}
                </p>
                {s.startBy && s.state === 'selected' ? <p className="text-xs text-muted">Start by {format(s.startBy)}</p> : null}
              </div>
              <div className="flex items-center gap-3">
                <Badge variant="info">{SITTING_STATE_LABEL[s.state]}</Badge>
                <Button asChild size="sm">
                  <Link href={`/mock-exams/sittings/${encodeURIComponent(s.id)}`}>Continue</Link>
                </Button>
              </div>
            </Card>
          ))}
        </section>
      ) : null}

      <section className="space-y-3">
        <LearnerSurfaceSectionHeader
          title="Start a new Mock"
          description="Choose how your Writing and Speaking are assessed. You can change this until you start the timed exam."
        />
        <Card padding="lg" className="space-y-4">
          {active.length > 0 ? (
            <InlineAlert variant="info">Finish or cancel your open Mock before you start another one.</InlineAlert>
          ) : fullMocks < 1 ? (
            <InlineAlert variant="info">You do not have a Full Mock available. Choose a Mock bundle below.</InlineAlert>
          ) : (
            <>
              <CandidateRoutePicker
                policy={dashboard.policy}
                balances={balances}
                writingRoute={writingRoute}
                speakingRoute={speakingRoute}
                onWritingChange={setWritingRoute}
                onSpeakingChange={setSpeakingRoute}
              />
              {missingPersonal ? upgradeOffer('writingPersonal', 'Personal Writing upgrade') : null}
              {missingMentor ? upgradeOffer('speakingMentor', 'Real Speaking Mentor upgrade') : null}
              {createError ? <InlineAlert variant="error">{createError}</InlineAlert> : null}
              <Button onClick={() => void startNew()} loading={creating} disabled={creating || missingPersonal || missingMentor}>
                Prepare my Mock
              </Button>
            </>
          )}
        </Card>
      </section>

      {dashboard.history.length > 0 ? (
        <section className="space-y-3">
          <LearnerSurfaceSectionHeader title="Your Mock results" description="Practice Mock results only, not official OET results. Scores are on the 0-500 scale." />
          <Card padding="lg">
            <CandidateScoreChart results={dashboard.history} targets={dashboard.targets} />
          </Card>
          <ul className="space-y-2">
            {[...dashboard.history].reverse().map((r) => (
              <li key={r.sittingId}>
                <Card padding="md" className="flex flex-wrap items-center justify-between gap-3">
                  <div>
                    <p className="font-semibold text-navy">{r.reference}</p>
                    <p className="text-xs text-muted">{r.label}</p>
                    <p className="mt-1 text-sm text-navy tabular-nums">
                      {SKILL_KEYS.map(([key, label]) => `${label} ${r[key].scaled ?? 'Not scored'}${r[key].grade ? ` (${r[key].grade})` : ''}`).join(' · ')}
                    </p>
                  </div>
                  <Button asChild size="sm" variant="outline">
                    <Link href={`/mock-exams/results/${encodeURIComponent(r.sittingId)}`}>View result</Link>
                  </Button>
                </Card>
              </li>
            ))}
          </ul>
        </section>
      ) : null}

      {dashboard.targets ? (
        <section className="space-y-3">
          <LearnerSurfaceSectionHeader title="Progress to your targets" description="Your latest Mock score against the targets in your Goals." />
          <Card padding="md">
            <ul className="grid gap-2 sm:grid-cols-2">
              {SKILL_KEYS.map(([key, label, targetKey]) => {
                const target = dashboard.targets?.[targetKey] ?? null;
                const score = latest?.[key].scaled ?? null;
                const status = target == null ? 'No target set' : score == null ? 'No Mock score yet' : score >= target ? 'Target met' : 'Below target';
                return (
                  <li key={key} className="flex items-center justify-between gap-2 text-sm">
                    <span className="font-semibold text-navy">{label}</span>
                    <span className="text-muted tabular-nums">
                      {score ?? 'Not scored'} / {target ?? 'Not set'} · {status}
                    </span>
                  </li>
                );
              })}
            </ul>
          </Card>
        </section>
      ) : null}

      <section className="space-y-3">
        <LearnerSurfaceSectionHeader title="Mock bundles and upgrades" />
        <Checkbox
          label="I understand Mock Exams are computer-based only"
          checked={acknowledged}
          disabled={acknowledged || acknowledging}
          required
          onChange={(event) => {
            if (event.target.checked) void acknowledge();
          }}
        />
        {ackError ? <InlineAlert variant="error">{ackError}</InlineAlert> : null}
        <div className="grid gap-3 md:grid-cols-2">
          {catalogue.products.map((product) => {
            const blocked = purchaseBlock(product);
            const contents = [
              product.fullMocks > 0 ? `${product.fullMocks} Full Mock${product.fullMocks === 1 ? '' : 's'}` : null,
              product.writingPersonal > 0 ? `${product.writingPersonal} Personal Writing upgrade${product.writingPersonal === 1 ? '' : 's'}` : null,
              product.speakingMentor > 0 ? `${product.speakingMentor} Real Speaking Mentor upgrade${product.speakingMentor === 1 ? '' : 's'}` : null,
              product.validityDays > 0 ? `Valid for ${product.validityDays} days` : null,
            ].filter(Boolean);
            return (
              <Card key={product.code} padding="lg" className="flex flex-col gap-3">
                <div>
                  <p className="text-lg font-semibold text-navy">{product.name}</p>
                  {product.description ? <p className="mt-1 text-sm text-muted">{product.description}</p> : null}
                </div>
                <ul className="list-disc space-y-1 ps-5 text-sm text-navy">
                  {contents.map((line) => (
                    <li key={line}>{line}</li>
                  ))}
                </ul>
                <p className="text-xl font-bold text-navy tabular-nums">{formatMoney(product.price, { currency: product.currency })}</p>
                {blocked ? <p className="text-xs text-muted">{blocked}</p> : null}
                <Button className="mt-auto" disabled={Boolean(blocked) || cartPending} onClick={() => add(product)}>
                  Add to cart
                </Button>
              </Card>
            );
          })}
        </div>
      </section>
    </div>
  );
}
