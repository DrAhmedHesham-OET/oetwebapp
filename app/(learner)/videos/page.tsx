'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import {
  ArrowLeft,
  ChevronRight,
  Clock,
  FolderClosed,
  PlayCircle,
  Search,
  Video,
} from 'lucide-react';
import { LearnerPageHero, LearnerSurfaceSectionHeader } from '@/components/domain';
import { Skeleton } from '@/components/ui/skeleton';
import { InlineAlert } from '@/components/ui/alert';
import { MotionItem, MotionSection } from '@/components/ui/motion-primitives';
import { Card, cardClassName } from '@/components/ui/card';
import { Button } from '@/components/ui/button';
import { EmptyState } from '@/components/ui/empty-error';
import { cn } from '@/lib/utils';
import { fetchVideoLibraryHome, toggleVideoBookmark } from '@/lib/api/videos';
import { analytics } from '@/lib/analytics';
import { useRefreshWhenVisible } from '@/hooks/use-refresh-when-visible';
import { VideoCard, videoHasProgress } from '@/components/videos/video-card';
import { AppDownloadPromo } from '@/components/marketing/app-download-promo';
import type { VideoLibraryHome, VideoSummary } from '@/lib/types/videos';
import {
  groupVideoCategoriesByModule,
  subTitleOf,
  type VideoModuleTheme,
} from '@/lib/videos/video-library-modules';

type LibraryView = 'browse' | 'continue' | 'saved';
type LanguageKey = 'all' | 'en' | 'ar';

const LANGUAGE_TABS: Array<[LanguageKey, string]> = [
  ['all', 'All'],
  ['en', 'English'],
  ['ar', 'Arabic'],
];

type ModuleTheme = VideoModuleTheme;

function flattenVideos(home: VideoLibraryHome): VideoSummary[] {
  const byId = new Map<string, VideoSummary>();
  for (const list of [home.featured, home.continueWatching, home.uncategorized, ...home.categories.map((c) => c.videos)]) {
    for (const video of list) {
      if (!byId.has(video.id)) byId.set(video.id, video);
    }
  }
  return Array.from(byId.values());
}

function applyBookmark(home: VideoLibraryHome, videoId: string, bookmarked: boolean): VideoLibraryHome {
  const patch = (videos: VideoSummary[]) =>
    videos.map((video) => (video.id === videoId ? { ...video, bookmarked } : video));
  return {
    featured: patch(home.featured),
    continueWatching: patch(home.continueWatching),
    uncategorized: patch(home.uncategorized),
    categories: home.categories.map((category) => ({ ...category, videos: patch(category.videos) })),
  };
}

function newestFirst(a: VideoSummary, b: VideoSummary) {
  return (b.publishedAt ?? '').localeCompare(a.publishedAt ?? '');
}

export default function VideoLibraryPage() {
  const [home, setHome] = useState<VideoLibraryHome | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [query, setQuery] = useState('');
  const [language, setLanguage] = useState<LanguageKey>('all');
  const [view, setView] = useState<LibraryView>('browse');
  const [moduleKey, setModuleKey] = useState<string | null>(null);
  const [categoryId, setCategoryId] = useState<string | null>(null);

  useEffect(() => {
    analytics.track('videos_page_viewed');
  }, []);

  useEffect(() => {
    let cancelled = false;
    void (async () => {
      setLoading(true);
      setError(null);
      try {
        const data = await fetchVideoLibraryHome();
        if (!cancelled) setHome(data);
      } catch {
        if (!cancelled) {
          setHome(null);
          setError('Could not load the video library.');
        }
      } finally {
        if (!cancelled) setLoading(false);
      }
    })();
    return () => {
      cancelled = true;
    };
  }, []);

  const handleToggleBookmark = useCallback((videoId: string) => {
    setHome((current) => {
      if (!current) return current;
      const target = flattenVideos(current).find((video) => video.id === videoId);
      const next = !(target?.bookmarked ?? false);
      void toggleVideoBookmark(videoId).catch(() => {
        setHome((rollback) => (rollback ? applyBookmark(rollback, videoId, !next) : rollback));
      });
      return applyBookmark(current, videoId, next);
    });
  }, []);

  const matchesLanguage = useCallback(
    (video: VideoSummary) => language === 'all' || video.language === language,
    [language],
  );

  const allVideos = useMemo(() => (home ? flattenVideos(home) : []), [home]);

  // Quiet re-read (no skeleton, no error flash) when the app is reopened, and every 30 s while the library is empty:
  // a package fulfilled while this page was open appears without signing in again.
  const refreshQuietly = useCallback(() => {
    void fetchVideoLibraryHome()
      .then((data) => {
        setHome(data);
        setError(null);
      })
      .catch(() => undefined);
  }, []);
  useRefreshWhenVisible(refreshQuietly, !loading && allVideos.length === 0);
  const languageCounts = useMemo(
    () => ({
      en: allVideos.filter((video) => video.language === 'en').length,
      ar: allVideos.filter((video) => video.language === 'ar').length,
    }),
    [allVideos],
  );
  const hasLanguageTags = languageCounts.en > 0 || languageCounts.ar > 0;
  const scopedAll = useMemo(() => allVideos.filter(matchesLanguage), [allVideos, matchesLanguage]);
  const continueVideos = useMemo(
    () => (home ? home.continueWatching.filter(videoHasProgress).filter(matchesLanguage) : []),
    [home, matchesLanguage],
  );
  const savedVideos = useMemo(
    () => allVideos.filter((video) => video.bookmarked).filter(matchesLanguage),
    [allVideos, matchesLanguage],
  );

  // Module → its collections (language-scoped, non-empty), grouped for the drill-down.
  const modules = useMemo(() => {
    if (!home) return [];
    return groupVideoCategoriesByModule(home.categories, (category) =>
      language === 'all' ? category.videos : category.videos.filter(matchesLanguage),
    );
  }, [home, language, matchesLanguage]);

  const activeModule = moduleKey ? modules.find((m) => m.meta.key === moduleKey) ?? null : null;
  const activeCategory = useMemo(() => {
    if (!categoryId || !activeModule) return null;
    return activeModule.categories.find((c) => c.id === categoryId) ?? null;
  }, [activeModule, categoryId]);

  const searchQuery = query.trim().toLowerCase();
  const searchResults = useMemo(() => {
    if (!searchQuery) return [];
    return scopedAll
      .filter(
        (video) =>
          video.title.toLowerCase().includes(searchQuery) ||
          (video.description ?? '').toLowerCase().includes(searchQuery) ||
          video.tags.some((tag) => tag.toLowerCase().includes(searchQuery)),
      )
      .sort(newestFirst);
  }, [scopedAll, searchQuery]);

  const goToRoot = useCallback(() => {
    setModuleKey(null);
    setCategoryId(null);
  }, []);

  const switchView = useCallback((next: LibraryView) => {
    setView(next);
    setQuery('');
    setModuleKey(null);
    setCategoryId(null);
  }, []);

  const heroHighlights = [
    { icon: PlayCircle, label: 'Library', value: `${scopedAll.length} videos` },
    { icon: Clock, label: 'In progress', value: `${continueVideos.length} to resume` },
  ];

  const grid = (videos: VideoSummary[]) => (
    <div className="grid grid-cols-1 gap-4 md:grid-cols-2 lg:grid-cols-3">
      {videos.map((video, index) => (
        <MotionItem key={video.id} delayIndex={Math.min(index, 5)} className="h-full">
          <VideoCard video={video} onToggleBookmark={handleToggleBookmark} />
        </MotionItem>
      ))}
    </div>
  );

  const emptyCard = (title: string, hint: string, reset?: () => void) => (
    <EmptyState
      icon={<Video className="h-7 w-7" aria-hidden="true" />}
      title={title}
      description={hint}
      action={reset ? { label: 'Back to library', onClick: reset } : undefined}
    />
  );

  function renderBody() {
    if (loading) {
      return (
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          {Array.from({ length: 4 }).map((_, index) => (
            <Skeleton key={index} className="h-40 rounded-2xl" />
          ))}
        </div>
      );
    }
    if (!home || (allVideos.length === 0 && !home.categories.some((c) => c.showWhenEmpty))) {
      return emptyCard('No videos published yet.', 'New video lessons will appear here as soon as they are released.');
    }

    // Search overrides the drill-down.
    if (searchQuery) {
      return (
        <MotionSection className="space-y-4">
          <LearnerSurfaceSectionHeader
            eyebrow="Search"
            title={`${searchResults.length} result${searchResults.length === 1 ? '' : 's'}`}
            description="Matching your search across every subtest."
          />
          {searchResults.length === 0
            ? emptyCard('No videos match your search.', 'Try a different keyword or clear the search box.', () => setQuery(''))
            : grid(searchResults)}
        </MotionSection>
      );
    }

    if (view === 'continue') {
      return (
        <MotionSection className="space-y-4">
          <LearnerSurfaceSectionHeader
            eyebrow="Continue watching"
            title="Pick up where you stopped"
            description="Resume at the exact second you left — progress syncs across your devices."
          />
          {continueVideos.length === 0
            ? emptyCard('Nothing in progress.', 'Start a lesson and it will appear here to resume.', () => switchView('browse'))
            : grid(continueVideos)}
        </MotionSection>
      );
    }

    if (view === 'saved') {
      return (
        <MotionSection className="space-y-4">
          <LearnerSurfaceSectionHeader
            eyebrow="Saved"
            title="Your saved videos"
            description="Everything you have bookmarked, in one place."
          />
          {savedVideos.length === 0
            ? emptyCard('No saved videos yet.', 'Tap the heart on any video to save it for later.', () => switchView('browse'))
            : grid(savedVideos)}
        </MotionSection>
      );
    }

    // ── Drill-down: collection videos (level 3) ─────────────────────────────
    if (activeModule && activeCategory) {
      return (
        <MotionSection className="space-y-5">
          <Breadcrumb
            module={activeModule.meta}
            collection={subTitleOf(activeCategory.title)}
            onRoot={goToRoot}
            onModule={() => setCategoryId(null)}
          />
          {activeCategory.videos.length === 0
            ? emptyCard(
                activeModule.meta.key === 'basic-english'
                  ? 'Basic English Course videos are being prepared.'
                  : 'No videos in this collection.',
                activeCategory.showWhenEmpty
                  ? 'New sessions will appear here as soon as they are released.'
                  : 'Try another language or collection.',
                goToRoot,
              )
            : grid([...activeCategory.videos].sort(newestFirst))}
        </MotionSection>
      );
    }

    // ── Drill-down: a module's collections (level 2) ────────────────────────
    if (activeModule) {
      const Icon = activeModule.meta.icon;
      return (
        <MotionSection className="space-y-5">
          <Breadcrumb module={activeModule.meta} onRoot={goToRoot} />
          <div className="flex items-center gap-3">
            <span className={`flex h-12 w-12 shrink-0 items-center justify-center rounded-2xl ${activeModule.meta.iconWrap}`}>
              <Icon className="h-6 w-6" aria-hidden="true" />
            </span>
            <div className="min-w-0">
              <h2 className="text-2xl font-bold text-navy">{activeModule.meta.label}</h2>
              <p className="text-xs tabular-nums text-muted">
                {activeModule.categories.length} collection{activeModule.categories.length === 1 ? '' : 's'} ·{' '}
                {activeModule.videoCount} video{activeModule.videoCount === 1 ? '' : 's'}
              </p>
            </div>
          </div>
          {activeModule.categories.length === 0
            ? emptyCard(
                'Basic English Course videos are being prepared.',
                'Arabic foundation lessons for registered candidates will appear here as soon as they are published.',
                goToRoot,
              )
            : (
              <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3">
                {activeModule.categories.map((category, index) => (
                  <MotionItem key={category.id} delayIndex={Math.min(index, 5)} className="h-full">
                    <button
                      type="button"
                      onClick={() => setCategoryId(category.id)}
                      className={cn(
                        cardClassName({ hoverable: true, interactive: true }),
                        'group flex h-full w-full items-center justify-between gap-4 text-start',
                        activeModule.meta.hoverBorder,
                      )}
                    >
                      <span className="flex min-w-0 items-center gap-4">
                        <span className={`flex h-11 w-11 shrink-0 items-center justify-center rounded-xl ${activeModule.meta.iconWrap}`}>
                          <FolderClosed className="h-5 w-5" aria-hidden="true" />
                        </span>
                        <span className="min-w-0">
                          <span className="block truncate font-semibold text-navy">{subTitleOf(category.title)}</span>
                          <span className="text-xs tabular-nums text-muted">
                            {category.videos.length} video{category.videos.length === 1 ? '' : 's'}
                          </span>
                        </span>
                      </span>
                      <ChevronRight
                        className={`h-5 w-5 shrink-0 transition-transform group-hoverable:translate-x-0.5 rtl:rotate-180 rtl:group-hoverable:-translate-x-0.5 ${activeModule.meta.accentText}`}
                        aria-hidden="true"
                      />
                    </button>
                  </MotionItem>
                ))}
              </div>
            )}
        </MotionSection>
      );
    }

    // ── Drill-down: the four subtest cards plus Basic English Course ────────
    return (
      <MotionSection className="space-y-4">
        <LearnerSurfaceSectionHeader
          eyebrow="Browse by category"
          title="Choose a course area to start"
          description="Open Listening, Reading, Writing, Speaking, or the Basic English Course to see its video collections."
        />
        {modules.length === 0 ? (
          emptyCard('No videos for this language.', 'Switch the language filter to see more.', () => setLanguage('all'))
        ) : (
          <div className="grid grid-cols-1 gap-5 sm:grid-cols-2">
            {modules.map((mod, index) => {
              const Icon = mod.meta.icon;
              return (
                <MotionItem key={mod.meta.key} delayIndex={Math.min(index, 5)} className="h-full">
                  <button
                    type="button"
                    onClick={() => {
                      setModuleKey(mod.meta.key);
                      setCategoryId(null);
                    }}
                    className={cn(
                      cardClassName({ hoverable: true, interactive: true, padding: 'lg' }),
                      'group relative flex h-full w-full flex-col overflow-hidden text-start',
                      mod.meta.hoverBorder,
                    )}
                  >
                    <Icon
                      className={`pointer-events-none absolute -bottom-6 -end-4 h-32 w-32 opacity-[0.06] ${mod.meta.accentText}`}
                      aria-hidden="true"
                    />
                    <div className="flex items-center justify-between">
                      <span className={`flex h-14 w-14 items-center justify-center rounded-2xl ${mod.meta.iconWrap}`}>
                        <Icon className="h-7 w-7" aria-hidden="true" />
                      </span>
                      <ChevronRight
                        className={`h-6 w-6 transition-transform group-hoverable:translate-x-0.5 rtl:rotate-180 rtl:group-hoverable:-translate-x-0.5 ${mod.meta.accentText}`}
                        aria-hidden="true"
                      />
                    </div>
                    <h3 className="mt-6 text-2xl font-bold text-navy">{mod.meta.label}</h3>
                    <p className="mt-1 text-sm tabular-nums text-muted">
                      {mod.categories.length} collection{mod.categories.length === 1 ? '' : 's'} ·{' '}
                      {mod.videoCount} video{mod.videoCount === 1 ? '' : 's'}
                    </p>
                  </button>
                </MotionItem>
              );
            })}
          </div>
        )}
      </MotionSection>
    );
  }

  // Segmented toggles: a primary tint when pressed, never a solid fill.
  const segmentClass = (active: boolean) =>
    cn(
      'min-h-11 px-3 py-2 transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary',
      active ? 'bg-primary/10 text-primary' : 'hover-primary',
    );

  return (
    <>
      <LearnerPageHero
        eyebrow="Video Library"
        title="Learn from expert-led OET video lessons"
        description="Structured video teaching for every subtest — with resume, chapters, captions, and downloadable handouts. Playback is available in the OET desktop and mobile apps."
        icon={Video}
        highlights={heroHighlights}
      />

      {error && <InlineAlert variant="warning">{error}</InlineAlert>}

      {/* Slim toolbar: search · language · continue/saved */}
      <Card>
        <div className="flex flex-col gap-3 lg:flex-row lg:items-center lg:justify-between">
          <label className="relative w-full lg:max-w-sm">
            <Search className="pointer-events-none absolute start-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted" aria-hidden="true" />
            <input
              type="search"
              value={query}
              onChange={(event) => setQuery(event.target.value)}
              placeholder="Search all videos…"
              aria-label="Search videos"
              className="min-h-11 w-full rounded-lg border border-border bg-surface py-2.5 ps-9 pe-4 text-sm text-navy shadow-sm focus:outline-none focus:ring-2 focus:ring-primary focus:ring-offset-2"
            />
          </label>

          <div className="flex flex-wrap items-center gap-3">
            {hasLanguageTags && (
              <div
                role="group"
                aria-label="Filter by instruction language"
                className="inline-flex overflow-hidden rounded-lg border border-border bg-surface text-xs font-semibold text-muted"
              >
                {LANGUAGE_TABS.map(([key, label]) => (
                  <button
                    key={key}
                    type="button"
                    onClick={() => {
                      setLanguage(key);
                      setModuleKey(null);
                      setCategoryId(null);
                    }}
                    aria-pressed={language === key}
                    className={segmentClass(language === key)}
                  >
                    {label}
                  </button>
                ))}
              </div>
            )}

            <div className="inline-flex overflow-hidden rounded-lg border border-border bg-surface text-xs font-semibold tabular-nums text-muted">
              {([
                ['browse', 'Browse'],
                ['continue', `Continue (${continueVideos.length})`],
                ['saved', `Saved (${savedVideos.length})`],
              ] as const).map(([key, label]) => (
                <button
                  key={key}
                  type="button"
                  onClick={() => switchView(key)}
                  aria-pressed={view === key && !searchQuery}
                  className={segmentClass(view === key && !searchQuery)}
                >
                  {label}
                </button>
              ))}
            </div>
          </div>
        </div>
      </Card>

      {renderBody()}

      {/* An optional promotion: below the library, as on the dashboard, so it
          never pushes the videos out of the first viewport. */}
      <AppDownloadPromo variant="banner" />
    </>
  );
}

function Breadcrumb({
  module,
  collection,
  onRoot,
  onModule,
}: {
  module: ModuleTheme;
  collection?: string;
  onRoot: () => void;
  onModule?: () => void;
}) {
  const crumbClass = 'rounded font-medium text-muted transition-colors hover:text-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary';
  return (
    <div className="flex flex-wrap items-center gap-2">
      <Button variant="outline" size="sm" onClick={onRoot} className="bg-surface font-semibold">
        <ArrowLeft className="h-3.5 w-3.5 rtl:rotate-180" aria-hidden="true" />
        All subtests
      </Button>
      <nav aria-label="Breadcrumb" className="flex flex-wrap items-center gap-1.5 text-sm">
        <button type="button" onClick={onRoot} className={crumbClass}>
          Videos
        </button>
        <ChevronRight className="h-4 w-4 text-muted/60 rtl:rotate-180" aria-hidden="true" />
        {collection ? (
          <>
            <button type="button" onClick={onModule} className={crumbClass}>
              {module.label}
            </button>
            <ChevronRight className="h-4 w-4 text-muted/60 rtl:rotate-180" aria-hidden="true" />
            <span className="font-semibold text-navy" aria-current="page">{collection}</span>
          </>
        ) : (
          <span className="font-semibold text-navy" aria-current="page">{module.label}</span>
        )}
      </nav>
    </div>
  );
}
