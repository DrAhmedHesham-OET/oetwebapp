'use client';

import { useEffect, useState } from 'react';
import { BookOpen, Download, ExternalLink, Headphones, Megaphone } from 'lucide-react';
import {
  fetchTutorBookAudioScripts,
  fetchTutorBookUpdates,
  fetchTutorBookWhatsApp,
  isApiError,
  tutorBookDownloadUrl,
  type TutorBookAudioScript,
  type TutorBookUpdate,
} from '@/lib/api';
import { useAuth } from '@/contexts/auth-context';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import { buttonClassName } from '@/components/ui/button';
import { ErrorState } from '@/components/ui/empty-error';
import { Skeleton } from '@/components/ui/skeleton';

type Tab = 'reader' | 'audio' | 'updates';

export default function TutorBookPage() {
  const { user } = useAuth();
  const [tab, setTab] = useState<Tab>('reader');
  const [audio, setAudio] = useState<TutorBookAudioScript[]>([]);
  const [updates, setUpdates] = useState<TutorBookUpdate[]>([]);
  const [updatesFailed, setUpdatesFailed] = useState(false);
  const [whatsAppAccess, setWhatsAppAccess] = useState<{ number: string; url: string } | null>(null);
  const [forbidden, setForbidden] = useState(false);
  const [loadFailed, setLoadFailed] = useState(false);
  const [reloadKey, setReloadKey] = useState(0);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    if (!user) return;
    void (async () => {
      setLoading(true);
      setLoadFailed(false);
      try {
        const [audioRes, updatesRes, whatsAppRes] = await Promise.all([
          fetchTutorBookAudioScripts(),
          // Updates check access through a different plan join, so its failure must not lock the whole book.
          fetchTutorBookUpdates().then(
            (list) => ({ list, failed: false }),
            () => ({ list: [] as TutorBookUpdate[], failed: true }),
          ),
          fetchTutorBookWhatsApp(),
        ]);
        setAudio(audioRes);
        setUpdates(updatesRes.list);
        setUpdatesFailed(updatesRes.failed);
        setWhatsAppAccess(whatsAppRes);
        setForbidden(false);
      } catch (err) {
        if (isApiError(err) && err.status === 403) {
          setForbidden(true);
        } else {
          setLoadFailed(true);
        }
      } finally {
        setLoading(false);
      }
    })();
  }, [user, reloadKey]);

  if (!user) {
    return (
      <div className="page-safe-frame bg-background p-4 sm:p-12">
        <div className="mx-auto max-w-2xl rounded-2xl border border-border bg-surface p-5 text-center sm:p-8">
          <h1 className="text-xl font-bold text-navy">Sign in to read The Tutor Book</h1>
          <p className="mt-2 text-sm text-muted">This module is available only to buyers with an active enrolment.</p>
          <a href="/sign-in" className={buttonClassName({ className: 'mt-6' })}>
            Sign in
          </a>
        </div>
      </div>
    );
  }

  if (loadFailed) {
    return (
      <div className="page-safe-frame bg-background p-4 sm:p-12">
        <ErrorState
          className="mx-auto max-w-2xl"
          title="The Tutor Book could not be loaded"
          message="Check your connection and try again."
          onRetry={() => setReloadKey((key) => key + 1)}
          retryLabel="Try again"
        />
      </div>
    );
  }

  if (forbidden) {
    return (
      <div className="page-safe-frame bg-background p-4 sm:p-12">
        <div className="mx-auto max-w-2xl rounded-2xl border border-border bg-surface p-5 text-center sm:p-8">
          <BookOpen className="mx-auto h-12 w-12 text-muted opacity-50" aria-hidden="true" />
          <h1 className="mt-4 text-xl font-bold text-navy">The Tutor Book is locked</h1>
          <p className="mt-2 text-sm text-muted">
            Purchase The Tutor Book, or the discounted add-on alongside an eligible course, to unlock the reader, audio scripts and updates.
          </p>
          <a
            href="/marketplace/packages/tutor-book"
            className={buttonClassName({ className: 'mt-6' })}
          >
            View The Tutor Book
          </a>
        </div>
      </div>
    );
  }

  return (
    <div className="page-safe-frame bg-background text-navy">
      <header className="border-b border-border bg-oet-navy px-4 py-6 text-white sm:px-6 sm:py-8">
        <div className="mx-auto flex max-w-6xl flex-wrap items-end justify-between gap-4">
          <div>
            <p className="text-xs font-semibold uppercase tracking-[0.3em] text-gold">OET 2026 · Reader</p>
            <h1 className="mt-1 text-2xl font-bold sm:text-3xl">The Tutor Book: First Edition 2026</h1>
            <p className="mt-1 text-sm text-white/75">Personalised PDF, audio scripts and live updates.</p>
          </div>
          <a
            href={tutorBookDownloadUrl()}
            target="_blank"
            rel="noopener noreferrer"
            className="inline-flex min-h-11 items-center gap-2 rounded-lg bg-gold px-4 py-2 text-sm font-bold text-oet-navy transition-colors hover:bg-gold-dark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-white"
          >
            <Download className="h-4 w-4" aria-hidden="true" /> Download my copy
          </a>
        </div>
      </header>

      <nav className="border-b border-border bg-surface">
        <div className="mx-auto flex max-w-6xl gap-1 overflow-x-auto px-4 sm:px-6">
          <TabButton active={tab === 'reader'} onClick={() => setTab('reader')} icon={<BookOpen className="h-4 w-4" />} label="Reader" />
          <TabButton active={tab === 'audio'} onClick={() => setTab('audio')} icon={<Headphones className="h-4 w-4" />} label={`Audio Scripts (${audio.length})`} />
          <TabButton active={tab === 'updates'} onClick={() => setTab('updates')} icon={<Megaphone className="h-4 w-4" />} label={`Updates (${updates.length})`} />
        </div>
      </nav>

      <main className="mx-auto max-w-6xl px-4 py-8 sm:px-6">
        {loading ? (
          <Skeleton className="h-96 rounded-xl" />
        ) : tab === 'reader' ? (
          <ReaderTab buyerEmail={user.email ?? ''} buyerName={(user as { name?: string }).name ?? ''} whatsAppAccess={whatsAppAccess} />
        ) : tab === 'audio' ? (
          <AudioTab audio={audio} />
        ) : (
          <UpdatesTab updates={updates} failed={updatesFailed} />
        )}
      </main>
    </div>
  );
}

function TabButton({ active, onClick, icon, label }: { active: boolean; onClick: () => void; icon: React.ReactNode; label: string }) {
  return (
    <button
      type="button"
      onClick={onClick}
      aria-pressed={active}
      className={`inline-flex min-h-11 shrink-0 items-center gap-2 whitespace-nowrap border-b-2 px-4 py-3 text-sm font-medium transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary ${
        active ? 'border-gold text-navy' : 'border-transparent text-muted hover:text-navy'
      }`}
    >
      {icon} {label}
    </button>
  );
}

function ReaderTab({
  buyerEmail,
  buyerName,
  whatsAppAccess,
}: {
  buyerEmail: string;
  buyerName: string;
  whatsAppAccess: { number: string; url: string } | null;
}) {
  return (
    <div className="space-y-6">
      <div className="relative rounded-2xl border border-border bg-surface shadow-sm">
        {/* Server-side PDF served watermarked with buyer name + email + HMAC signature */}
        <iframe
          src={tutorBookDownloadUrl()}
          title="The Tutor Book PDF"
          className="h-[80vh] w-full rounded-2xl"
        />
        {/* Defense-in-depth: tiled CSS overlay watermark. Pointer-events disabled so it doesn't block scrolling. */}
        <div className="pointer-events-none absolute inset-0 select-none overflow-hidden rounded-2xl">
          <div className="absolute inset-0 grid grid-cols-3 grid-rows-6 gap-12 opacity-[0.05]">
            {Array.from({ length: 18 }).map((_, i) => (
              <span
                key={i}
                className="rotate-[-30deg] whitespace-nowrap text-center text-xs font-semibold text-oet-navy"
              >
                {buyerName || 'OET 2026'} · {buyerEmail || 'tutor-book'}
              </span>
            ))}
          </div>
        </div>
      </div>

      {whatsAppAccess && (
        <a
          href={whatsAppAccess.url}
          target="_blank"
          rel="noopener noreferrer"
          className={buttonClassName({ variant: 'outline', className: 'bg-surface' })}
        >
          <ExternalLink className="h-4 w-4" aria-hidden="true" />
          Access and updates through WhatsApp: +{whatsAppAccess.number}
        </a>
      )}
    </div>
  );
}

function AudioTab({ audio }: { audio: TutorBookAudioScript[] }) {
  if (audio.length === 0) {
    return (
      <div className="rounded-2xl border border-border bg-surface p-8 text-center text-sm text-muted">
        Audio scripts will appear here as soon as the content team publishes them.
      </div>
    );
  }
  return (
    <ul className="space-y-3">
      {audio.map((script, i) => (
        <li key={`${script.chapter}-${i}`} className="rounded-2xl border border-border bg-surface p-5">
          <div className="flex flex-wrap items-start justify-between gap-2">
            <div>
              <p className="text-3xs uppercase tracking-wider text-muted">Chapter {script.chapter}</p>
              <h3 className="text-base font-bold">{script.title}</h3>
            </div>
            {script.transcriptUrl && (
              <a href={script.transcriptUrl} className="text-xs font-medium text-primary hover:underline">
                Transcript
              </a>
            )}
          </div>
          <audio controls src={script.audioUrl} className="mt-3 w-full" preload="none" />
        </li>
      ))}
    </ul>
  );
}

function UpdatesTab({ updates, failed }: { updates: TutorBookUpdate[]; failed: boolean }) {
  const { formatLocale } = useLearnerTimeZone();
  if (failed) {
    return (
      <div role="alert" className="rounded-2xl border border-border bg-surface p-8 text-center text-sm text-muted">
        Updates could not be loaded. Reload the page to try again.
      </div>
    );
  }
  if (updates.length === 0) {
    return (
      <div className="rounded-2xl border border-border bg-surface p-8 text-center text-sm text-muted">
        No updates yet. New recalls and content amendments will appear here.
      </div>
    );
  }
  return (
    <ul className="space-y-4">
      {updates.map((update) => (
        <li key={update.id} className="rounded-2xl border border-border bg-surface p-5">
          <header className="flex flex-wrap items-baseline justify-between gap-2">
            <h3 className="text-base font-bold">{update.title}</h3>
            <time className="text-xs text-muted">{formatLocale(update.publishedAt, 'date')}</time>
          </header>
          <p className="mt-2 whitespace-pre-line text-sm text-navy/90">{update.bodyMarkdown}</p>
          <p className="mt-2 text-3xs uppercase tracking-wider text-muted">Audience: {update.audience}</p>
        </li>
      ))}
    </ul>
  );
}
