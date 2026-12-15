'use client';

import { useEffect, useMemo, useRef, useState } from 'react';
import Link from 'next/link';
import { motion } from 'motion/react';
import { Bookmark, BookOpen, Check, ChevronDown, Circle, Heart, Lock, Star, Volume2 } from 'lucide-react';
import { LearnerPageHero, LearnerSurfaceSectionHeader } from '@/components/domain';
import { Skeleton } from '@/components/ui/skeleton';
import { Badge, CategoryBadge, RecallTierBadge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, cardClassName } from '@/components/ui/card';
import { EmptyState, ErrorState } from '@/components/ui/empty-error';
import { Modal } from '@/components/ui/modal';
import { MotionItem, MotionSection } from '@/components/ui/motion-primitives';
import { cn } from '@/lib/utils';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import {
  fetchRecallsToday,
  fetchRecallsQueue,
  fetchRecallsLibrary,
  starRecall,
  fetchRecallsAudio,
  fetchVocabularyTerms,
  fetchVocabularyRecallSets,
  isApiError,
  type RecallsTodayResponse,
  type RecallsQueueItem,
  type RecallsStarReason,
  type RecallSetSummary,
} from '@/lib/api';
import { analytics } from '@/lib/analytics';
import { playTransientAudio } from '@/lib/recalls-audio';
import { cleanExampleSentencesForList } from '@/lib/vocabulary-example-sentence';
import { categoryLabel, subcategoryParams, withCount, wordListFilter, wordListLabel } from '@/lib/recall-word-lists';
import { PracticeSpelling } from '@/components/domain/recalls/practice-spelling';
import { SpellingTest } from '@/components/domain/recalls/spelling-test';
import { ReviewMistakesList } from '@/components/domain/recalls/review-mistakes-list';
import { RecallProgressCard, RecallSyncStatus } from '@/components/domain/recalls/recall-progress-card';
import { useAuth } from '@/contexts/auth-context';
import { activeRecallSet, useRecallProgress } from '@/hooks/use-recall-progress';
import { toast } from 'sonner';
import type { RecallFacets, VocabularyTerm } from '@/lib/types/vocabulary';
import { Pagination } from '@/components/ui/pagination';

const STAR_REASONS: { key: RecallsStarReason; label: string }[] = [
  { key: 'spelling', label: 'Spelling' },
  { key: 'pronunciation', label: 'Pronunciation' },
  { key: 'meaning', label: 'Meaning' },
  { key: 'hearing', label: 'Hearing' },
  { key: 'confused', label: 'Confused' },
];

interface VocabularyTermsPage {
  total: number;
  terms?: VocabularyTerm[];
  items?: VocabularyTerm[];
  facets?: RecallFacets | null;
}

/**
 * Animated three-bar equalizer shown while a term's pronunciation is playing.
 * Falls back to a static volume glyph when idle (handled by the caller).
 * Bars scale (transform only) and stop with the audio; reduced motion keeps
 * them still.
 */
function PlayingBars() {
  return (
    <span className="flex h-3.5 items-end gap-0.5" aria-hidden="true">
      {[0, 1, 2].map((bar) => (
        <motion.span
          key={bar}
          className="h-full w-0.5 origin-bottom rounded-full bg-current"
          initial={{ scaleY: 0.3 }}
          animate={{ scaleY: [0.3, 1, 0.45, 0.85, 0.3] }}
          transition={{
            duration: 0.9,
            repeat: Infinity,
            ease: 'easeInOut',
            delay: bar * 0.15,
          }}
        />
      ))}
    </span>
  );
}

// Toggle pills: a tint plus a border when pressed, never a solid fill; 44px
// tall on touch layouts.
const CHIP_BASE =
  'inline-flex min-h-11 items-center gap-1.5 rounded-full border px-3 py-1 text-xs font-semibold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary';

function chipClass(active: boolean) {
  return cn(
    CHIP_BASE,
    active
      ? 'border-primary/30 bg-primary/10 text-primary'
      : 'border-border bg-surface text-muted hover:border-primary/30 hover:text-primary',
  );
}

/**
 * /recalls/words — vocabulary-side card list.
 *
 * Surfaces the queued cards (vocab + review) with a star toggle and audio button.
 */
export default function RecallsWordsPage() {
  const { timeZone } = useLearnerTimeZone();
  const [today, setToday] = useState<RecallsTodayResponse | null>(null);
  const [items, setItems] = useState<RecallsQueueItem[] | null>(null);
  const [catalogTerms, setCatalogTerms] = useState<VocabularyTerm[]>([]);
  const [catalogTotal, setCatalogTotal] = useState(0);
  const [catalogLoading, setCatalogLoading] = useState(true);
  const [catalogError, setCatalogError] = useState<string | null>(null);
  const [catalogReloadKey, setCatalogReloadKey] = useState(0);
  // The numbers and category chips beside the filters, from the same response as the list.
  const [facets, setFacets] = useState<RecallFacets | null>(null);
  // 'all', a category, or 'list:<code>' for Compound Words / Hyphenated Words.
  const [selectedCategory, setSelectedCategory] = useState('all');
  const [catalogPage, setCatalogPage] = useState(1);
  const [catalogPageSize, setCatalogPageSize] = useState(24);
  const [recallSets, setRecallSets] = useState<RecallSetSummary[]>([]);
  const [selectedRecallSet, setSelectedRecallSet] = useState('');
  // "Free Preview Recalls" filter — shows only admin-flagged free-preview terms.
  // Fully usable by every logged-in learner regardless of subscription.
  const [freePreviewOnly, setFreePreviewOnly] = useState(false);
  const [freePreviewCount, setFreePreviewCount] = useState(0);
  // When active, the catalog shows only the learner's favourited words (sourced
  // from the per-user `starred` library bucket) instead of the full catalog.
  const [favouritesOnly, setFavouritesOnly] = useState(false);
  // Set of term ids the learner has favourited, so the catalog grid can render
  // a filled/empty heart per card. Hydrated from the `starred` library bucket.
  const [favTermIds, setFavTermIds] = useState<Set<string>>(new Set());
  const catalogPageCount = Math.max(1, Math.ceil(catalogTotal / catalogPageSize));
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [starOpenFor, setStarOpenFor] = useState<string | null>(null);
  // Tracks the term/item id whose pronunciation is currently playing so the
  // audio button can render an animated equalizer instead of the static glyph.
  const [playingId, setPlayingId] = useState<string | null>(null);
  // Per PRD Phase 2 §2 the click-to-hear feature is paid-only. The backend is
  // authoritative (returns 402/403 for free learners) — we surface that as an
  // upgrade modal instead of a silent failure so candidates understand why.
  const [showUpgradeModal, setShowUpgradeModal] = useState(false);
  // Free-preview locking: the backend redacts non-preview terms for
  // non-subscribed learners (`term.isLocked === true`). Clicking a locked term
  // opens this modal with the canonical subscribe prompt.
  const [showLockedModal, setShowLockedModal] = useState(false);
  // §3B — the card whose Practice Spelling panel is open. While it is open that
  // card hides its target word and its example sentence, so the only cue is the
  // audio. Only one panel is open at a time.
  const [spellingOpenFor, setSpellingOpenFor] = useState<string | null>(null);
  // Bumped after every graded answer so the Review Mistakes list re-fetches and a
  // word spelled correctly disappears immediately.
  const [mistakesVersion, setMistakesVersion] = useState(0);

  // Resume Learning: the saved place and studied words per recall set. Nothing
  // here moves the page on its own; only the card's button jumps.
  const { user } = useAuth();
  const progress = useRecallProgress(user?.userId ?? null);
  const [resuming, setResuming] = useState(false);
  // Counts the learner's own browsing, so a slow "Resume" never jumps someone
  // who has meanwhile moved elsewhere.
  const browseCountRef = useRef(0);
  // The card to scroll to once its page has loaded, then the card kept ringed.
  const [focusTermId, setFocusTermId] = useState<string | null>(null);
  const [highlightTermId, setHighlightTermId] = useState<string | null>(null);
  const progressSets = progress.enabled ? (progress.overview?.sets ?? []) : [];
  // The recall set being browsed; "All", Free Preview and Favourites browse none.
  const browsingSet = favouritesOnly || freePreviewOnly ? null : selectedRecallSet || null;
  const cardSet =
    favouritesOnly || freePreviewOnly
      ? null
      : browsingSet
        ? (progressSets.find((set) => set.setCode === browsingSet) ?? null)
        : activeRecallSet(progressSets);
  const studiedTermIds = progress.studiedIds(browsingSet);
  const bookmarkedTerms = progress.bookmarksIn(browsingSet);
  // Position numbers mean something only in one set's full, unfiltered order.
  const showPositions = Boolean(browsingSet) && selectedCategory === 'all';
  // No number is shown while the list it describes is loading or failed, or when the admin hides them.
  const counts = facets?.showCounts && !catalogLoading && !catalogError ? facets : null;
  const setLabels = useMemo(
    () => Object.fromEntries(recallSets.map((set) => [set.code, set.shortLabel])),
    [recallSets],
  );
  const categoryFilters = [
    { key: 'all', label: withCount('All categories', counts?.allCategories) },
    ...(facets?.categories ?? []).map((item) => ({
      key: item.category,
      label: withCount(categoryLabel(item.category), counts?.categories.find((c) => c.category === item.category)?.termCount),
    })),
    ...(facets?.wordLists ?? []).map((item) => ({
      key: wordListFilter(item.category),
      label: withCount(wordListLabel(item.category), counts?.wordLists.find((c) => c.category === item.category)?.termCount),
    })),
  ];

  // §3A — example sentences are shown only when they actually demonstrate the
  // word. Template/filler text ("The term X was reviewed as part of OET
  // vocabulary practice.") is suppressed here rather than in the database, so
  // the fix covers every existing row and any future generator, and the card
  // simply loses the line instead of showing noise. Sentences shared verbatim
  // by several different words are treated as filler too.
  const catalogExampleSentences = useMemo(() => {
    const cleaned = cleanExampleSentencesForList(catalogTerms);
    return new Map(catalogTerms.map((term, index) => [term.id, cleaned[index] ?? '']));
  }, [catalogTerms]);

  function loadQueue() {
    setLoading(true);
    setError(null);
    Promise.all([fetchRecallsToday(), fetchRecallsQueue(40)])
      .then(([t, q]) => {
        setToday(t);
        setItems(q);
      })
      .catch(() => setError('Your recall queue could not be loaded.'))
      .finally(() => setLoading(false));
  }

  useEffect(() => {
    analytics.track('recalls_words_viewed');
    loadQueue();

    fetchVocabularyRecallSets({ examTypeCode: 'oet' })
      .then((data) => {
        setRecallSets(data.sets ?? []);
        setFreePreviewCount(data.freePreviewCount ?? 0);
      })
      .catch(() => {
        // Non-fatal: recall set filter will simply not render.
      });

    fetchRecallsLibrary({ bucket: 'starred' })
      .then((r) => setFavTermIds(new Set(r.items.map((it) => it.termId))))
      .catch(() => {
        // Non-fatal: hearts default to empty until the learner favourites.
      });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // Favourite/unfavourite a catalog term directly from the grid. Works even for
  // terms the learner has no card for yet (the backend creates one on first
  // favourite). Optimistic with rollback on failure.
  async function handleToggleFavTerm(term: VocabularyTerm) {
    const next = !favTermIds.has(term.id);
    setFavTermIds((prev) => {
      const copy = new Set(prev);
      if (next) copy.add(term.id);
      else copy.delete(term.id);
      return copy;
    });
    try {
      await starRecall('term', term.id, next);
      analytics.track(next ? 'recalls_term_favourited' : 'recalls_term_unfavourited', { termId: term.id });
    } catch {
      setFavTermIds((prev) => {
        const copy = new Set(prev);
        if (next) copy.delete(term.id);
        else copy.add(term.id);
        return copy;
      });
      toast.error('Could not update favourite');
    }
  }

  useEffect(() => {
    let active = true;

    if (favouritesOnly) {
      // Favourites are the learner's per-user starred cards. Source them from
      // the library `starred` bucket and map into the catalog card shape so the
      // existing rich card (play, definition) renders unchanged.
      fetchRecallsLibrary({ bucket: 'starred' })
        .then((response) => {
          if (!active) return;
          const mapped = response.items.map(
            (it) =>
              ({
                id: it.termId,
                term: it.term,
                definition: it.definition,
                category: it.category,
                exampleSentence: undefined,
                recallSetCodes: it.recallSetCodes ?? [],
                isLocked: false,
              }) as unknown as VocabularyTerm,
          );
          setCatalogTerms(mapped);
          setCatalogTotal(mapped.length);
        })
        .catch(() => {
          if (!active) return;
          setCatalogTerms([]);
          setCatalogTotal(0);
          setCatalogError('Your favourites could not be loaded.');
        })
        .finally(() => {
          if (active) setCatalogLoading(false);
        });

      return () => {
        active = false;
      };
    }

    fetchVocabularyTerms({
      examTypeCode: 'oet',
      ...subcategoryParams(selectedCategory),
      recallSet: freePreviewOnly ? undefined : selectedRecallSet || undefined,
      freePreviewOnly: freePreviewOnly || undefined,
      includeFacets: true,
      page: catalogPage,
      pageSize: catalogPageSize,
    })
      .then((response) => {
        if (!active) return;
        const page = response as VocabularyTermsPage;
        setCatalogTerms(page.terms ?? page.items ?? []);
        setCatalogTotal(page.total ?? 0);
        setFacets(page.facets ?? null);
      })
      .catch(() => {
        if (!active) return;
        setCatalogTerms([]);
        setCatalogTotal(0);
        setCatalogError('The word list could not be loaded.');
      })
      .finally(() => {
        if (active) setCatalogLoading(false);
      });

    return () => {
      active = false;
    };
  }, [favouritesOnly, selectedCategory, selectedRecallSet, freePreviewOnly, catalogPage, catalogPageSize, catalogReloadKey]);

  function retryCatalog() {
    setCatalogLoading(true);
    setCatalogError(null);
    setCatalogReloadKey((key) => key + 1);
  }

  // After "Resume Learning": once the target's page has rendered, scroll to the
  // word and focus it. Never plays audio.
  useEffect(() => {
    if (!focusTermId || catalogLoading) return;
    const card = document.getElementById(`recall-card-${focusTermId}`);
    if (card) {
      const reduceMotion = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
      card.scrollIntoView({ block: 'center', behavior: reduceMotion ? 'auto' : 'smooth' });
      card.focus({ preventScroll: true });
      setHighlightTermId(focusTermId);
    }
    setFocusTermId(null);
  }, [focusTermId, catalogLoading, catalogTerms]);

  // The learner moved on their own: drop the ring and any pending "Resume" jump.
  function noteBrowsing() {
    browseCountRef.current += 1;
    setHighlightTermId(null);
  }

  async function handleResume(setCode: string) {
    setResuming(true);
    const browsedBefore = browseCountRef.current;
    try {
      const { set, target, page } = await progress.resume(setCode, catalogPageSize);
      if (browseCountRef.current !== browsedBefore) return;
      if (!target) {
        toast.info('There is no word to resume in this set yet.');
        return;
      }
      // Restore the set and clear any filter that would hide the word. Change the
      // loading flag only when something changes, or no reload would clear it.
      const needsReload =
        favouritesOnly ||
        freePreviewOnly ||
        selectedCategory !== 'all' ||
        selectedRecallSet !== setCode ||
        catalogPage !== page;
      if (needsReload) {
        setCatalogLoading(true);
        setCatalogError(null);
        setFavouritesOnly(false);
        setFreePreviewOnly(false);
        setSelectedCategory('all');
        setSelectedRecallSet(setCode);
        setCatalogPage(page);
      }
      setSpellingOpenFor(null);
      setFocusTermId(target.termId);
      analytics.track('recalls_resume_learning', { setCode, state: set.state });
    } catch {
      toast.error('Could not open your next word. Check your connection and try again.');
    } finally {
      setResuming(false);
    }
  }

  async function handleResetProgress(setCode: string) {
    await progress.reset(setCode);
    setHighlightTermId(null);
    analytics.track('recalls_progress_reset', { setCode });
  }

  function handleMarkStudied(term: VocabularyTerm) {
    progress.record(term.id, 'marked', browsingSet);
    analytics.track('recalls_word_marked_studied', { termId: term.id });
  }

  // "Stop here": move the saved place to this word. A second tap, or Undo on the
  // toast, puts the previous place back.
  function handleToggleBookmark(term: VocabularyTerm) {
    if (bookmarkedTerms.has(term.id)) {
      progress.record(term.id, 'bookmark_undo', bookmarkedTerms.get(term.id) ?? browsingSet);
      return;
    }
    const setCode = browsingSet;
    progress.record(term.id, 'bookmark', setCode);
    analytics.track('recalls_word_bookmarked', { termId: term.id });
    toast('Stopped here. Resume will continue from the next word.', {
      action: { label: 'Undo', onClick: () => progress.record(term.id, 'bookmark_undo', setCode) },
    });
  }

  // Only a full playback counts as study: a failed or interrupted one never
  // fires "ended".
  function recordWhenPlayed(audio: HTMLAudioElement, termId: string) {
    const setCode = browsingSet;
    audio.addEventListener?.('ended', () => progress.record(termId, 'audio', setCode), { once: true });
  }

  function handleFavouritesToggle() {
    noteBrowsing();
    setCatalogLoading(true);
    setCatalogError(null);
    setCatalogPage(1);
    setFavouritesOnly((prev) => !prev);
  }

  function handleCategoryChange(nextCategory: string) {
    if (nextCategory === selectedCategory) return;
    noteBrowsing();
    setCatalogLoading(true);
    setCatalogError(null);
    setSelectedCategory(nextCategory);
    setCatalogPage(1);
  }

  function handleRecallSetChange(nextSet: string) {
    // Selecting a recall set (incl. "All") always clears the free-preview filter,
    // so clicking "All" while free-preview is active still resets the view.
    if (nextSet === selectedRecallSet && !freePreviewOnly) return;
    noteBrowsing();
    setCatalogLoading(true);
    setCatalogError(null);
    setFreePreviewOnly(false);
    setSelectedRecallSet(nextSet);
    setCatalogPage(1);
  }

  function handleFreePreviewChange() {
    if (freePreviewOnly) return;
    noteBrowsing();
    setCatalogLoading(true);
    setCatalogError(null);
    setFreePreviewOnly(true);
    setSelectedRecallSet('');
    setCatalogPage(1);
  }

  function goToCatalogPage(nextPage: number) {
    const clamped = Math.min(catalogPageCount, Math.max(1, nextPage));
    if (clamped === catalogPage) return;
    noteBrowsing();
    setCatalogLoading(true);
    setCatalogError(null);
    setCatalogPage(clamped);
    if (typeof window !== 'undefined') {
      window.scrollTo({ top: window.scrollY, behavior: 'instant' as ScrollBehavior });
    }
  }

  function bindPlaybackState(audio: HTMLAudioElement, id: string) {
    setPlayingId(id);
    const clear = () => setPlayingId((current) => (current === id ? null : current));
    if (typeof audio.addEventListener === 'function') {
      audio.addEventListener('ended', clear, { once: true });
      audio.addEventListener('pause', clear, { once: true });
      audio.addEventListener('error', clear, { once: true });
    }
  }

  async function playTerm(term: VocabularyTerm) {
    try {
      const url = (await fetchRecallsAudio(term.id, 'normal')).url;
      const audio = playTransientAudio(url);
      bindPlaybackState(audio, term.id);
      recordWhenPlayed(audio, term.id);
      analytics.track('recalls_word_audio_played', { termId: term.id });
    } catch (err) {
      setPlayingId((current) => (current === term.id ? null : current));
      if (isApiError(err) && (err.status === 402 || err.status === 403)) {
        analytics.track('recalls_word_audio_blocked', { termId: term.id, status: err.status });
        setShowUpgradeModal(true);
      } else {
        toast.error('Audio not available for this term');
      }
    }
  }

  // Favourite a card. The reason is OPTIONAL difficulty metadata — a plain
  // favourite (tap the heart) needs none; the reason menu is a secondary,
  // optional affordance for learners who want to record *why* they saved it.
  async function handleStar(it: RecallsQueueItem, reason?: RecallsStarReason) {
    setStarOpenFor(null);
    setItems((prev) =>
      prev ? prev.map((p) => (p.id === it.id ? { ...p, starred: true, starReason: reason ?? null } : p)) : prev,
    );
    try {
      await starRecall(it.kind, it.id, true, reason);
    } catch {
      setItems((prev) =>
        prev ? prev.map((p) => (p.id === it.id ? { ...p, starred: it.starred, starReason: it.starReason } : p)) : prev,
      );
    }
  }

  async function handleUnstar(it: RecallsQueueItem) {
    setItems((prev) =>
      prev ? prev.map((p) => (p.id === it.id ? { ...p, starred: false, starReason: null } : p)) : prev,
    );
    try {
      await starRecall(it.kind, it.id, false);
    } catch {
      setItems((prev) =>
        prev ? prev.map((p) => (p.id === it.id ? { ...p, starred: true, starReason: it.starReason } : p)) : prev,
      );
    }
  }

  async function handlePlay(it: RecallsQueueItem) {
    if (it.kind !== 'vocab' || !it.termId) return;
    const termId = it.termId;
    try {
      const url = (await fetchRecallsAudio(termId, 'normal')).url;
      const audio = playTransientAudio(url);
      bindPlaybackState(audio, termId);
      recordWhenPlayed(audio, termId);
      analytics.track('recalls_word_audio_played', { termId });
    } catch (err) {
      setPlayingId((current) => (current === termId ? null : current));
      // Backend gates audio behind an active subscription. Surface 402/403 as
      // an upgrade prompt; treat anything else as a quiet best-effort failure.
      if (isApiError(err) && (err.status === 402 || err.status === 403)) {
        analytics.track('recalls_word_audio_blocked', { termId, status: err.status });
        setShowUpgradeModal(true);
      }
    }
  }

  return (
    <>
      <LearnerPageHero
        eyebrow="Recalls / Words"
        title="Your active vocabulary"
        description="Every term you've added and every card from your drills, in one list you can favourite and practise."
        icon={Star}
        highlights={[
          // "Not available" until today's counts have loaded, never 0.
          { icon: Heart, label: 'Favourites', value: today ? `${today.starred}` : 'Not available' },
          { icon: Star, label: 'Due today', value: today ? `${today.dueToday}` : 'Not available' },
          { icon: Star, label: 'Mastered', value: today ? `${today.mastered}` : 'Not available' },
        ]}
      />

      <MotionSection className="space-y-4">
        <LearnerSurfaceSectionHeader
          eyebrow="Catalog matrix"
          title="Browse active vocabulary by category"
          description="Filter the recall words by set and category, including Compound Words and Hyphenated Words."
        />

        <Card className="space-y-3">
          <fieldset>
            <legend className="mb-2 eyebrow text-muted">Saved</legend>
            <button
              type="button"
              aria-pressed={favouritesOnly}
              onClick={handleFavouritesToggle}
              className={cn(
                CHIP_BASE,
                favouritesOnly
                  ? 'border-warning bg-warning/10 text-warning-strong'
                  : 'border-border bg-surface text-muted hover:border-warning hover:text-warning-strong',
              )}
            >
              <Heart size={13} className={favouritesOnly ? 'fill-current' : undefined} aria-hidden="true" />
              Favourites only
            </button>
          </fieldset>
          {!favouritesOnly && (recallSets.length > 0 || freePreviewCount > 0) && (
            <fieldset>
              <legend className="mb-2 eyebrow text-muted">Recall set</legend>
              <div className="flex flex-wrap gap-2">
                <button
                  type="button"
                  aria-pressed={selectedRecallSet === '' && !freePreviewOnly}
                  onClick={() => handleRecallSetChange('')}
                  className={chipClass(selectedRecallSet === '' && !freePreviewOnly)}
                >
                  All
                </button>
                {/* Free Preview Recalls — the admin-flagged free subset, fully
                    usable (view + audio + drill) on ANY plan. Success accent so
                    it reads as "the free set", distinct from the violet chips.
                    Only shown when the team has actually marked terms as free. */}
                {freePreviewCount > 0 && (
                  <button
                    type="button"
                    aria-pressed={freePreviewOnly}
                    onClick={handleFreePreviewChange}
                    title="Recalls marked Free by the team: fully usable on any plan"
                    className={cn(
                      CHIP_BASE,
                      freePreviewOnly
                        ? 'border-success bg-success/15 text-success-strong'
                        : 'border-success/40 bg-surface text-success-strong hover:border-success',
                    )}
                  >
                    <BookOpen size={12} aria-hidden="true" />
                    {withCount('Free Preview Recalls', counts?.freePreview)}
                  </button>
                )}
                {recallSets.map((s) => (
                  <button
                    key={s.code}
                    type="button"
                    aria-pressed={selectedRecallSet === s.code}
                    onClick={() => handleRecallSetChange(s.code)}
                    title={s.description}
                    className={chipClass(selectedRecallSet === s.code)}
                  >
                    {withCount(s.shortLabel, counts ? (counts.sets[s.code] ?? 0) : undefined)}
                  </button>
                ))}
              </div>
            </fieldset>
          )}
        </Card>

        {/* Resume Learning sits between the recall-set selector and the category
            filters, with the one primary action of the set on show. */}
        {cardSet ? (
          <RecallProgressCard
            key={cardSet.setCode}
            set={cardSet}
            allowReset={Boolean(browsingSet)}
            maskedTermId={spellingOpenFor}
            resuming={resuming}
            syncState={progress.syncState}
            pendingCount={progress.pendingCount}
            onResume={() => void handleResume(cardSet.setCode)}
            onReset={() => handleResetProgress(cardSet.setCode)}
          />
        ) : (
          // Free Preview and Favourites have no card, but saves still report here.
          progress.syncState !== 'idle' && (
            <RecallSyncStatus state={progress.syncState} pendingCount={progress.pendingCount} />
          )
        )}

        {!favouritesOnly && (
          <Card>
            <fieldset>
              <legend className="mb-2 eyebrow text-muted">Category</legend>
              <div className="flex flex-wrap gap-2">
                {categoryFilters.map((filter) => (
                  <button
                    key={filter.key}
                    type="button"
                    aria-pressed={selectedCategory === filter.key}
                    onClick={() => handleCategoryChange(filter.key)}
                    className={chipClass(selectedCategory === filter.key)}
                  >
                    {filter.label}
                  </button>
                ))}
              </div>
            </fieldset>
          </Card>
        )}

        {catalogLoading ? (
          <div className="grid grid-cols-1 gap-3 md:grid-cols-2">
            {Array.from({ length: 4 }).map((_, i) => (
              <Skeleton key={i} className="h-24 rounded-2xl" />
            ))}
          </div>
        ) : catalogError ? (
          <ErrorState
            title={catalogError}
            message="Check your connection and try again."
            onRetry={retryCatalog}
            retryLabel="Try again"
          />
        ) : catalogTerms.length > 0 ? (
          <>
            <div className="grid grid-cols-1 gap-3 md:grid-cols-2">
              {catalogTerms.map((term, termIndex) => {
                const definitionText =
                  term.definition && !/^\s*\(\s*pending\b/i.test(term.definition) ? term.definition : null;
                const exampleText = catalogExampleSentences.get(term.id) ?? '';
                const spellingPracticeOpen = spellingOpenFor === term.id;
                const nextTerm = catalogTerms[termIndex + 1];
                if (term.isLocked) {
                  return (
                    <MotionItem key={term.id} delayIndex={Math.min(termIndex, 5)} className="h-full">
                      <article
                        className={cn(cardClassName({ hoverable: true, interactive: true }), 'group relative h-full overflow-hidden')}
                      >
                        <div className="pointer-events-none select-none blur-sm" aria-hidden="true">
                          <div className="flex flex-wrap items-center gap-2">
                            <h3 className="text-base font-bold text-navy">{term.term}</h3>
                          </div>
                          <div className="mt-2 flex flex-wrap items-center gap-1.5">
                            <CategoryBadge category={term.category} size="sm" />
                          </div>
                          <p className="mt-3 text-sm leading-relaxed text-muted">
                            Definition hidden. Subscribe to reveal the full recall entry, audio and examples.
                          </p>
                        </div>
                        {/* The whole card is one real button that opens the subscribe prompt. */}
                        <button
                          type="button"
                          onClick={() => setShowLockedModal(true)}
                          aria-label={`${term.term}: locked. Subscribe to unlock the full Recall Vocabulary Bank.`}
                          className="absolute inset-0 flex flex-col items-center justify-center gap-2 bg-surface/80 text-center focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary"
                        >
                          <span className="inline-flex h-9 w-9 items-center justify-center rounded-full bg-primary/10 text-primary">
                            <Lock size={16} strokeWidth={2} aria-hidden="true" />
                          </span>
                          <span className="px-4 text-xs font-semibold text-navy">
                            Subscribe to unlock the full Recall Vocabulary Bank.
                          </span>
                        </button>
                      </article>
                    </MotionItem>
                  );
                }
                // Study controls only on words the learner can access and that belong to a recall set
                // (favourites are already limited to accessible words).
                const canStudy =
                  progress.enabled &&
                  (term.recallSetCodes?.length ?? 0) > 0 &&
                  (favouritesOnly || term.isFreePreview || progress.overview?.fullAccess === true);
                const isStudied = studiedTermIds.has(term.id);
                const isBookmarked = bookmarkedTerms.has(term.id);
                const isLastStudied = cardSet?.lastStudied?.termId === term.id;
                const isNextToStudy = cardSet?.next?.termId === term.id;
                const wordName = spellingPracticeOpen ? 'this word' : term.term;
                return (
                  <MotionItem key={term.id} delayIndex={Math.min(termIndex, 5)} className="h-full">
                    <article
                      id={`recall-card-${term.id}`}
                      role="group"
                      tabIndex={0}
                      onKeyDown={(event) => {
                        // Space replays the audio only when the card itself has
                        // focus: the buttons and the spelling input inside it
                        // keep their own Space behaviour.
                        if (event.target !== event.currentTarget) return;
                        if (event.key === ' ' || event.code === 'Space') {
                          event.preventDefault();
                          playTerm(term);
                        }
                      }}
                      className={cn(
                        cardClassName({}),
                        'h-full focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2',
                        isNextToStudy && 'border-primary/30 bg-primary-50 dark:bg-primary/10',
                        highlightTermId === term.id && 'ring-2 ring-primary ring-offset-2',
                      )}
                    >
                      <div className="flex flex-wrap items-center gap-2">
                        {/* §3B: while Practice Spelling is open the target word is
                            hidden, so the learner has to produce it from the audio. */}
                        {spellingPracticeOpen ? (
                          <h3 className="text-base font-bold text-navy">
                            Listen and spell the word
                          </h3>
                        ) : (
                          <h3 className="text-base font-bold text-navy">
                            {showPositions && `${(catalogPage - 1) * catalogPageSize + termIndex + 1}. `}
                            {term.term}
                          </h3>
                        )}
                        <button
                          type="button"
                          onClick={() => playTerm(term)}
                          aria-label={spellingPracticeOpen ? 'Play pronunciation' : `Play pronunciation of ${term.term}`}
                          aria-pressed={playingId === term.id}
                          title="Play pronunciation"
                          className="pressable inline-flex size-11 items-center justify-center rounded-full bg-primary/10 text-primary transition-colors hover:bg-primary/20 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
                        >
                          {playingId === term.id ? (
                            <PlayingBars />
                          ) : (
                            <Volume2 size={14} strokeWidth={2} className="h-3.5 w-3.5" aria-hidden="true" />
                          )}
                        </button>
                        {/* Repeat tag: N = how many times this word appeared
                            across recall exams (ExamFrequencyCount). The word is
                            shown once and counted, rather than repeating in the
                            list — and its audio is reused, not regenerated. */}
                        {/* In one recall set the badge counts that set's occurrences; elsewhere, all of them. */}
                        <RecallTierBadge
                          count={term.examFrequencyCount ?? 0}
                          occurrences={term.recallSetOccurrences}
                          setCode={browsingSet}
                          setLabels={setLabels}
                        />
                        <button
                          type="button"
                          onClick={() => handleToggleFavTerm(term)}
                          aria-pressed={favTermIds.has(term.id)}
                          aria-label={
                            spellingPracticeOpen
                              ? favTermIds.has(term.id)
                                ? 'Remove from favourites'
                                : 'Favourite this word'
                              : favTermIds.has(term.id)
                                ? `Remove ${term.term} from favourites`
                                : `Favourite ${term.term}`
                          }
                          title={favTermIds.has(term.id) ? 'Remove from favourites' : 'Favourite'}
                          className={cn(
                            'pressable ms-auto inline-flex size-11 items-center justify-center rounded-full transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary',
                            favTermIds.has(term.id)
                              ? 'bg-warning/10 text-warning-strong'
                              : 'text-muted hover:bg-warning/10 hover:text-warning-strong',
                          )}
                        >
                          <Heart size={15} className={favTermIds.has(term.id) ? 'fill-current' : undefined} aria-hidden="true" />
                        </button>
                      </div>
                      <div className="mt-2 flex flex-wrap items-center gap-1.5">
                        <CategoryBadge category={term.category} size="sm" />
                        {isLastStudied && <span className="text-xs font-semibold text-muted">Last studied</span>}
                        {isNextToStudy && <span className="text-xs font-semibold text-primary">Next to study</span>}
                      </div>
                      {/* §3B: the definition and example are masked while Practice
                          Spelling is open — the example almost always contains the
                          answer, and the definition usually identifies the word. */}
                      {!spellingPracticeOpen && definitionText && (
                        <p className="mt-3 text-sm leading-relaxed text-muted">{definitionText}</p>
                      )}
                      {!spellingPracticeOpen && exampleText && (
                        <p className="mt-2 text-xs italic leading-relaxed text-muted">{exampleText}</p>
                      )}
                      {canStudy && (
                        <div className="mt-2 flex items-center gap-2">
                          {isStudied ? (
                            <span className="inline-flex items-center gap-1 text-xs font-semibold text-success-strong">
                              Studied
                              <Check className="h-3.5 w-3.5" aria-hidden="true" />
                            </span>
                          ) : (
                            // For studying by reading (audio and spelling save by themselves): one small control.
                            <button
                              type="button"
                              onClick={() => handleMarkStudied(term)}
                              aria-label={`Mark as studied: ${wordName}`}
                              title="Mark as studied"
                              className="pressable -ms-3 inline-flex size-11 items-center justify-center rounded-full text-muted transition-colors hover:bg-primary/10 hover:text-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
                            >
                              <Circle size={16} aria-hidden="true" />
                            </button>
                          )}
                          {/* The saved place. Separate from the heart (favourites). */}
                          <Button
                            variant="ghost"
                            size="xs"
                            onClick={() => handleToggleBookmark(term)}
                            aria-pressed={isBookmarked}
                            aria-label={
                              isBookmarked
                                ? `Bookmarked: ${wordName}. Remove the bookmark`
                                : `Stop here: mark ${wordName} as your last studied word`
                            }
                            title={isBookmarked ? 'Remove the bookmark' : 'Mark this as your last studied word'}
                            className={cn('ms-auto text-primary', isBookmarked && 'bg-primary/10')}
                          >
                            <Bookmark
                              className={cn('h-3.5 w-3.5', isBookmarked && 'fill-current')}
                              aria-hidden="true"
                            />
                            {isBookmarked ? 'Bookmarked' : 'Stop here'}
                          </Button>
                        </div>
                      )}
                      <PracticeSpelling
                        termId={term.id}
                        open={spellingPracticeOpen}
                        onOpenChange={(open) => setSpellingOpenFor(open ? term.id : null)}
                        onAnswered={() => {
                          setMistakesVersion((v) => v + 1);
                          progress.record(term.id, 'spelling', browsingSet);
                        }}
                        onNext={nextTerm ? () => setSpellingOpenFor(nextTerm.id) : undefined}
                      />
                    </article>
                  </MotionItem>
                );
              })}
            </div>
            {!favouritesOnly && catalogPageCount > 1 && (
              <Pagination
                page={catalogPage}
                pageSize={catalogPageSize}
                total={catalogTotal}
                onPageChange={(p) => goToCatalogPage(p)}
                onPageSizeChange={(size) => { noteBrowsing(); setCatalogPageSize(size); setCatalogPage(1); setCatalogLoading(true); }}
                pageSizeOptions={[10, 24, 50, 100, 500]}
                itemLabel="term"
                resetOnPageSizeChange={false}
              />
            )}
          </>
        ) : (
          <EmptyState
            icon={favouritesOnly ? <Heart className="h-7 w-7" aria-hidden="true" /> : <Star className="h-7 w-7" aria-hidden="true" />}
            title={
              favouritesOnly
                ? 'No favourites yet. Tap the heart on any word to save it here.'
                : freePreviewOnly
                  ? 'No free preview recalls are available yet. Check back soon.'
                  : 'No active terms match this category yet.'
            }
          />
        )}
      </MotionSection>

      {/* §3C / §3D — the mini spelling test and the persisted Review Mistakes
          list. Both reuse the stored recall audio and grade server-side against
          the canonical word, so neither consumes AI credits. */}
      <MotionSection>
        <section className="space-y-4" aria-label="Spelling">
          <LearnerSurfaceSectionHeader
            eyebrow="Spelling"
            title="Spelling test and review mistakes"
            description="Hear a word, type it, get an instant result. Missed words are saved to your account so you can review them on any device."
          />
          <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
            <SpellingTest
              onMistakesChanged={() => setMistakesVersion((v) => v + 1)}
              onAnswered={(termId) => progress.record(termId, 'spelling_test', browsingSet)}
            />
            <ReviewMistakesList
              refreshToken={mistakesVersion}
              onPlayed={(termId) => progress.record(termId, 'audio', browsingSet)}
            />
          </div>
        </section>
      </MotionSection>

      <MotionSection className="space-y-4">
        <LearnerSurfaceSectionHeader
          eyebrow="Queue"
          title="Today's recall queue"
          description="Favourited cards float to the top. Click play to hear the British pronunciation."
        />

        {loading ? (
          <div className="space-y-2">
            {Array.from({ length: 6 }).map((_, i) => (
              <Skeleton key={i} className="h-16 rounded-xl" />
            ))}
          </div>
        ) : error ? (
          <ErrorState
            title={error}
            message="Check your connection and try again."
            onRetry={loadQueue}
            retryLabel="Try again"
          />
        ) : items && items.length > 0 ? (
          <Card padding="none">
            <ul className="divide-y divide-border">
              {items.map((it, i) => (
                <li key={`${it.kind}:${it.id}`}>
                  <MotionItem delayIndex={Math.min(i, 5)} className="flex items-center gap-3 p-3 sm:px-4">
                    {it.kind === 'vocab' ? (
                      <Button
                        type="button"
                        variant="primary"
                        onClick={() => handlePlay(it)}
                        aria-label={`Play ${it.title}`}
                        aria-pressed={playingId === it.termId}
                        className="size-11 shrink-0 rounded-full p-0"
                      >
                        {playingId === it.termId ? <PlayingBars /> : <Volume2 className="h-4 w-4" aria-hidden="true" />}
                      </Button>
                    ) : (
                      <div className="flex size-11 shrink-0 items-center justify-center rounded-full bg-info/10 text-info">
                        <Star className="h-4 w-4" aria-hidden="true" />
                      </div>
                    )}
                    <div className="min-w-0 flex-1">
                      <div className="flex flex-wrap items-center gap-2">
                        {it.kind === 'vocab' ? (
                          // PRD Phase 2 §2: clicking the word itself plays audio.
                          <button
                            type="button"
                            onClick={() => handlePlay(it)}
                            className="rounded font-semibold text-navy hover:text-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
                            aria-label={`Play pronunciation of ${it.title}`}
                          >
                            {it.title}
                          </button>
                        ) : (
                          <span className="font-semibold text-navy">{it.title}</span>
                        )}
                        {it.kind === 'vocab' && (
                          <RecallTierBadge
                            count={it.examFrequencyCount ?? 0}
                            occurrences={it.recallSetOccurrences}
                            lastUpdatedAt={it.updatedAt}
                            timeZone={timeZone}
                          />
                        )}
                        <Badge variant={it.kind === 'vocab' ? 'info' : 'default'}>{it.kind}</Badge>
                        {it.starred && (
                          <Badge variant="warning">
                            {it.starReason ? `Favourite · ${it.starReason}` : 'Favourite'}
                          </Badge>
                        )}
                      </div>
                      {it.subtitle && <div className="text-xs text-muted">{it.subtitle}</div>}
                    </div>
                    <div className="relative shrink-0">
                      {it.starred ? (
                        <button
                          type="button"
                          onClick={() => handleUnstar(it)}
                          aria-label={`Remove ${it.title} from favourites`}
                          className={cn(CHIP_BASE, 'border-warning/40 bg-warning/10 text-warning-strong hover:border-warning')}
                        >
                          <Heart size={13} className="fill-current" aria-hidden="true" />
                          Favourited
                        </button>
                      ) : (
                        <div className="inline-flex items-center overflow-hidden rounded-full border border-border bg-surface">
                          {/* Primary action: one tap favourites with no reason. */}
                          <button
                            type="button"
                            onClick={() => handleStar(it)}
                            aria-label={`Favourite ${it.title}`}
                            className="inline-flex min-h-11 items-center gap-1 px-3 py-1 text-xs font-semibold text-muted transition-colors hover:bg-warning/10 hover:text-warning-strong focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary"
                          >
                            <Heart size={13} aria-hidden="true" />
                            Favourite
                          </button>
                          {/* Optional: add a difficulty reason. */}
                          <button
                            type="button"
                            onClick={() => setStarOpenFor((cur) => (cur === it.id ? null : it.id))}
                            onKeyDown={(event) => {
                              if (event.key === 'Escape') setStarOpenFor(null);
                            }}
                            aria-expanded={starOpenFor === it.id}
                            aria-controls={`star-reason-menu-${it.id}`}
                            aria-label={`Add a reason for favouriting ${it.title}`}
                            title="Add a reason (optional)"
                            className="inline-flex min-h-11 items-center border-s border-border px-2 py-1 text-muted transition-colors hover:bg-warning/10 hover:text-warning-strong focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary"
                          >
                            <ChevronDown size={13} aria-hidden="true" />
                          </button>
                        </div>
                      )}
                      {starOpenFor === it.id && (
                        <motion.div
                          initial={{ opacity: 0, y: -4 }}
                          animate={{ opacity: 1, y: 0 }}
                          id={`star-reason-menu-${it.id}`}
                          // Plain buttons in a labelled group: Tab moves through them, Escape closes.
                          role="group"
                          aria-label={`Reasons for favouriting ${it.title}`}
                          onKeyDown={(event) => {
                            if (event.key === 'Escape') setStarOpenFor(null);
                          }}
                          className="absolute end-0 top-full z-10 mt-1 w-44 overflow-hidden rounded-xl border border-border bg-surface shadow-md"
                        >
                          {STAR_REASONS.map((r) => (
                            <button
                              key={r.key}
                              type="button"
                              onClick={() => handleStar(it, r.key)}
                              className="hover-primary block w-full px-3 py-2 text-start text-sm text-navy focus-visible:bg-primary/10 focus-visible:outline-none"
                            >
                              {r.label}
                            </button>
                          ))}
                        </motion.div>
                      )}
                    </div>
                  </MotionItem>
                </li>
              ))}
            </ul>
          </Card>
        ) : (
          <EmptyState
            icon={<Star className="h-7 w-7" aria-hidden="true" />}
            title="Nothing in your recall queue yet."
            description="Add words from the vocabulary library or complete a Listening drill; wrong free-text answers seed cards automatically."
          />
        )}
      </MotionSection>

      <Modal
        open={showUpgradeModal}
        onClose={() => setShowUpgradeModal(false)}
        title="Unlock click-to-hear pronunciation"
        size="sm"
      >
        <div className="space-y-4">
          <div className="flex h-12 w-12 items-center justify-center rounded-full bg-primary/10 text-primary">
            <Lock className="h-5 w-5" aria-hidden="true" />
          </div>
          <p className="text-sm text-muted">
            Pronunciation audio for recall words is part of the paid plan. Upgrade to listen to every term in your recall
            list, hear British clinical pronunciation, and unlock the full Recalls drill set.
          </p>
          <div className="flex flex-col gap-2 sm:flex-row sm:justify-end">
            <Button variant="secondary" onClick={() => setShowUpgradeModal(false)}>
              Not now
            </Button>
            <Button asChild>
              <Link href="/catalog" onClick={() => setShowUpgradeModal(false)}>
                View upgrade options
              </Link>
            </Button>
          </div>
        </div>
      </Modal>

      <Modal
        open={showLockedModal}
        onClose={() => setShowLockedModal(false)}
        title="Locked recall word"
        size="sm"
      >
        <div className="space-y-4">
          <div className="flex h-12 w-12 items-center justify-center rounded-full bg-primary/10 text-primary">
            <Lock className="h-5 w-5" aria-hidden="true" />
          </div>
          <p className="text-sm font-semibold text-navy">
            Subscribe to unlock the full Recall Vocabulary Bank.
          </p>
          <p className="text-sm text-muted">
            Free learners can preview a curated selection of recall words. Subscribe to reveal every term, with
            definitions, examples, British clinical pronunciation, and the full Recalls drill set.
          </p>
          <div className="flex flex-col gap-2 sm:flex-row sm:justify-end">
            <Button variant="secondary" onClick={() => setShowLockedModal(false)}>
              Not now
            </Button>
            <Button asChild>
              <Link href="/catalog" onClick={() => setShowLockedModal(false)}>
                View upgrade options
              </Link>
            </Button>
          </div>
        </div>
      </Modal>
    </>
  );
}
