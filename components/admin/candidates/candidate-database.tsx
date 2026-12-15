'use client';

import Link from 'next/link';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { Activity, Download, Search, Users, Wifi } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { CandidateExportWizard } from '@/components/admin/candidates/candidate-export-wizard';
import { InlineAlert, Toast } from '@/components/ui/alert';
import { DataTable, type Column } from '@/components/ui/data-table';
import { Input, Select } from '@/components/ui/form-controls';
import { Pagination } from '@/components/ui/pagination';
import {
  deleteCandidateView,
  fetchCandidateExportHistory,
  fetchCandidateLive,
  fetchCandidateOptions,
  fetchCandidateOverview,
  fetchCandidateViews,
  fetchSignInProviders,
  saveAppleSignIn,
  saveCandidateView,
  searchCandidates,
  type BreakdownRow,
  type CandidateExportHistoryRow,
  type CandidateFilter,
  type CandidateListItem,
  type CandidateLive,
  type CandidateOptions,
  type CandidateOverview,
  type CandidateView,
  type SignInProviders,
} from '@/lib/api/admin-candidates';
import { OET_PROFESSIONS } from '@/lib/auth/oet-professions';
import { readErrorMessage } from '@/lib/read-error-message';

type SubTab = 'candidates' | 'overview' | 'live' | 'views' | 'history' | 'providers';

const SUB_TABS: { id: SubTab; label: string }[] = [
  { id: 'candidates', label: 'Candidates' },
  { id: 'overview', label: 'Overview' },
  { id: 'live', label: 'Live Activity' },
  { id: 'views', label: 'Saved Views' },
  { id: 'history', label: 'Export History' },
  { id: 'providers', label: 'Sign-in providers' },
];

const yesNoOptions = [
  { value: 'true', label: 'Yes' },
  { value: 'false', label: 'No' },
];

function toBool(value: string): boolean | undefined {
  return value === 'true' ? true : value === 'false' ? false : undefined;
}

function toInt(value: string): number | undefined {
  const parsed = Number.parseInt(value, 10);
  return Number.isFinite(parsed) ? parsed : undefined;
}

function secondsAgo(iso: string | undefined, now: number): string {
  if (!iso) return '';
  const seconds = Math.max(0, Math.round((now - new Date(iso).getTime()) / 1000));
  return seconds < 90 ? `${seconds} seconds ago` : `${Math.round(seconds / 60)} minutes ago`;
}

function formatDate(iso: string | null): string {
  return iso ? new Date(iso).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' }) : 'Not provided';
}

function Breakdown({ title, rows }: { title: string; rows: BreakdownRow[] }) {
  const max = Math.max(1, ...rows.map((row) => row.count));
  return (
    <div className="rounded-md border border-admin-border p-3">
      <h4 className="mb-2 text-sm font-semibold text-admin-fg-strong">{title}</h4>
      {rows.length === 0 ? <p className="text-sm text-admin-fg-muted">No data in this period.</p> : null}
      <ul className="space-y-1.5">
        {rows.slice(0, 10).map((row) => (
          <li key={row.label} className="text-sm">
            <div className="flex justify-between gap-2">
              <span className="truncate">{row.label}</span>
              <span className="tabular-nums text-admin-fg-muted">{row.count.toLocaleString()}</span>
            </div>
            <div className="mt-0.5 h-1 rounded bg-admin-border">
              <div className="h-1 rounded bg-primary" style={{ width: `${(row.count / max) * 100}%` }} />
            </div>
          </li>
        ))}
      </ul>
    </div>
  );
}

export function CandidateDatabase() {
  const [subTab, setSubTab] = useState<SubTab>('candidates');
  const [options, setOptions] = useState<CandidateOptions | null>(null);
  const [views, setViews] = useState<CandidateView[]>([]);
  const [live, setLive] = useState<CandidateLive | null>(null);
  const [liveFailed, setLiveFailed] = useState(false);
  const [now, setNow] = useState(() => Date.now());
  const [filter, setFilter] = useState<CandidateFilter>({});
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(25);
  const [sort, setSort] = useState('registered');
  const [items, setItems] = useState<CandidateListItem[]>([]);
  const [total, setTotal] = useState(0);
  const [loading, setLoading] = useState(true);
  const [listError, setListError] = useState<string | null>(null);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [moreFilters, setMoreFilters] = useState(false);
  const [activeView, setActiveView] = useState<CandidateView | null>(null);
  const [wizardOpen, setWizardOpen] = useState(false);
  const [toast, setToast] = useState<string | null>(null);
  const [overview, setOverview] = useState<CandidateOverview | null>(null);
  const [overviewFrom, setOverviewFrom] = useState('');
  const [overviewTo, setOverviewTo] = useState('');
  const [history, setHistory] = useState<CandidateExportHistoryRow[] | null>(null);
  const [providers, setProviders] = useState<SignInProviders | null>(null);
  const [apple, setApple] = useState({ enabled: false, clientId: '', teamId: '', keyId: '', privateKey: '' });
  const [appleMessage, setAppleMessage] = useState<string | null>(null);
  const [newViewName, setNewViewName] = useState('');

  const [setupError, setSetupError] = useState(false);

  const loadViews = useCallback(() => {
    void fetchCandidateViews().then(setViews).catch(() => setSetupError(true));
  }, []);

  const loadOptions = useCallback(() => {
    void fetchCandidateOptions().then(setOptions).catch(() => setSetupError(true));
  }, []);

  useEffect(() => {
    loadOptions();
    loadViews();
  }, [loadOptions, loadViews]);

  // Near-live counters. A failed read shows Unavailable, never a false zero.
  useEffect(() => {
    let cancelled = false;
    const read = () => {
      fetchCandidateLive()
        .then((value) => {
          if (cancelled) return;
          setLive(value);
          setLiveFailed(false);
        })
        .catch(() => {
          if (!cancelled) setLiveFailed(true);
        });
    };
    read();
    const refresh = window.setInterval(read, 45_000);
    const tick = window.setInterval(() => setNow(Date.now()), 5_000);
    return () => {
      cancelled = true;
      window.clearInterval(refresh);
      window.clearInterval(tick);
    };
  }, []);

  const effectiveFilter = useMemo<CandidateFilter>(() => ({ ...filter, search: search.trim() || undefined }), [filter, search]);

  useEffect(() => {
    let cancelled = false;
    const handle = window.setTimeout(() => {
      setLoading(true);
      searchCandidates(effectiveFilter, page, pageSize, sort)
        .then((result) => {
          if (cancelled) return;
          setItems(result.items);
          setTotal(result.total);
          setListError(null);
        })
        .catch((error) => {
          if (!cancelled) setListError(readErrorMessage(error, 'Candidates could not be loaded.'));
        })
        .finally(() => {
          if (!cancelled) setLoading(false);
        });
    }, 250);
    return () => {
      cancelled = true;
      window.clearTimeout(handle);
    };
  }, [effectiveFilter, page, pageSize, sort]);

  useEffect(() => {
    if (subTab !== 'overview') return;
    void fetchCandidateOverview(overviewFrom || undefined, overviewTo || undefined).then(setOverview).catch(() => setOverview(null));
  }, [overviewFrom, overviewTo, subTab]);

  useEffect(() => {
    if (subTab !== 'history') return;
    void fetchCandidateExportHistory().then(setHistory).catch(() => setHistory([]));
  }, [subTab]);

  useEffect(() => {
    if (subTab !== 'providers') return;
    void fetchSignInProviders()
      .then((value) => {
        setProviders(value);
        setApple({
          enabled: value.apple.enabled,
          clientId: value.apple.clientId ?? '',
          teamId: value.apple.teamId ?? '',
          keyId: value.apple.keyId ?? '',
          privateKey: '',
        });
      })
      .catch(() => setProviders(null));
  }, [subTab]);

  const update = (patch: CandidateFilter) => {
    setFilter((current) => ({ ...current, ...patch }));
    setActiveView(null);
    setPage(1);
  };

  const applyView = (view: CandidateView) => {
    setFilter(view.filter ?? {});
    setSearch('');
    setActiveView(view);
    setPage(1);
    setSubTab('candidates');
  };

  const clearFilters = () => {
    setFilter({});
    setSearch('');
    setActiveView(null);
    setPage(1);
  };

  const columns = useMemo<Column<CandidateListItem>[]>(() => [
    {
      key: 'candidate',
      header: 'Candidate',
      render: (row) => (
        <div className="space-y-0.5">
          <Link href={`/admin/users/${row.id}`} className="font-medium text-primary hover:underline">{row.name}</Link>
          {row.online ? <Badge variant="success" className="ml-2">Online</Badge> : null}
          {row.flags.length > 0 ? <p className="text-xs text-admin-fg-muted">{row.flags.join(' · ')}</p> : null}
        </div>
      ),
    },
    { key: 'email', header: 'Email', render: (row) => row.email },
    { key: 'mobile', header: 'Mobile', render: (row) => row.mobile ?? 'Not provided' },
    { key: 'profession', header: 'Profession', render: (row) => row.profession ?? 'Not provided' },
    { key: 'exam', header: 'Exam', render: (row) => (row.examDate ? `${row.exam} · ${formatDate(row.examDate)}` : row.exam) },
    {
      key: 'access',
      header: 'Access',
      render: (row) => (
        <Badge variant={row.access === 'Paid' ? 'success' : row.access === 'Expired' ? 'warning' : 'default'}>{row.access}</Badge>
      ),
    },
    { key: 'registered', header: 'Registered', render: (row) => formatDate(row.registeredAt) },
  ], []);

  const values = options?.values;
  const liveValue = (value: number | undefined) => (liveFailed || value === undefined ? 'Unavailable' : value.toLocaleString());
  const presenceValue = (value: number | undefined) => (liveFailed || !live?.presenceAvailable || value === undefined ? 'Unavailable' : value.toLocaleString());

  const saveApple = async () => {
    setAppleMessage(null);
    try {
      await saveAppleSignIn({ ...apple, privateKey: apple.privateKey.trim() || null });
      const refreshed = await fetchSignInProviders();
      setProviders(refreshed);
      setApple((current) => ({ ...current, privateKey: '' }));
      setAppleMessage(refreshed.apple.configured ? 'Saved. The Apple button is now live.' : 'Saved. The Apple button stays hidden until every field is filled and it is switched on.');
    } catch (error) {
      setAppleMessage(readErrorMessage(error, 'Apple sign-in could not be saved.'));
    }
  };

  return (
    <div className="space-y-4 p-4 sm:p-5">
      {toast ? <Toast variant="success" message={toast} onClose={() => setToast(null)} /> : null}

      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h2 className="text-base font-semibold text-admin-fg-strong">Candidate Database</h2>
          <p className="text-sm text-admin-fg-muted">Learner accounts from the live tables. Staff accounts are not included.</p>
        </div>
        {options?.canExport ? (
          <Button onClick={() => setWizardOpen(true)} startIcon={<Download className="h-4 w-4" />}>Export Candidates</Button>
        ) : null}
      </div>

      {setupError ? (
        <InlineAlert
          variant="error"
          title="Filter options and saved views could not be loaded"
          action={
            <Button
              variant="outline"
              size="sm"
              onClick={() => {
                setSetupError(false);
                loadOptions();
                loadViews();
              }}
            >
              Retry
            </Button>
          }
        >
          Filters, export and saved views may be missing until this loads.
        </InlineAlert>
      ) : null}

      <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
        <KpiTile label="Online Now - Web App" value={presenceValue(live?.live?.onlineNow)} icon={<Wifi className="h-4 w-4" />} />
        <KpiTile label="Active Today" value={liveValue(live?.activeToday)} icon={<Activity className="h-4 w-4" />} />
        <KpiTile label="Total Registered" value={liveValue(live?.totalRegistered)} icon={<Users className="h-4 w-4" />} />
        <KpiTile label="Active Paid" value={liveValue(live?.activePaid)} icon={<Users className="h-4 w-4" />} />
      </div>
      <p className="text-xs text-admin-fg-muted">
        Online Now is an approximate live count of signed-in candidates with a visible tab
        {live?.live ? `, updated ${secondsAgo(live.live.updatedAt, now)}` : ''}. Active Paid counts current paid entitlements. Public website visitors are not included.
      </p>

      <div className="flex flex-wrap gap-1 border-b border-admin-border" role="tablist" aria-label="Candidate tools">
        {SUB_TABS.map((item) => (
          <button
            key={item.id}
            type="button"
            role="tab"
            aria-selected={subTab === item.id}
            onClick={() => setSubTab(item.id)}
            className={`border-b-2 px-3 py-2 text-sm font-medium transition-colors ${subTab === item.id ? 'border-primary text-primary' : 'border-transparent text-admin-fg-muted hover:text-admin-fg-strong'}`}
          >
            {item.label}
          </button>
        ))}
      </div>

      {subTab === 'candidates' ? (
        <div className="space-y-3">
          <div className="grid gap-3 md:grid-cols-[2fr_1fr_1fr_1fr_auto] md:items-end">
            <div className="relative">
              <Search className="pointer-events-none absolute left-3 top-[2.4rem] h-4 w-4 -translate-y-1/2 text-admin-fg-muted" />
              <Input label="Search" placeholder="Search name, email or phone..." className="pl-9" value={search} onChange={(event) => { setSearch(event.target.value); setActiveView(null); setPage(1); }} />
            </div>
            <Select
              label="Profession"
              placeholder="All"
              options={OET_PROFESSIONS.map((profession) => ({ value: profession.id, label: profession.label }))}
              value={filter.professions?.[0] ?? ''}
              onChange={(event) => update({ professions: event.target.value ? [event.target.value] : undefined })}
            />
            <Select
              label="Exam"
              placeholder="All"
              options={[{ value: 'computer', label: 'Computer-Based' }, { value: 'paper', label: 'Paper-Based' }, { value: 'home', label: 'OET@Home' }]}
              value={filter.examFormat ?? ''}
              onChange={(event) => update({ examFormat: event.target.value || undefined })}
            />
            <Select
              label="Access"
              placeholder="All"
              options={[
                { value: 'free', label: 'Free' },
                { value: 'paid', label: 'Paid (active)' },
                { value: 'expired', label: 'Expired' },
                { value: 'frozen', label: 'Frozen' },
                { value: 'ever_paid', label: 'Ever purchased' },
                { value: 'never_paid', label: 'Never purchased' },
              ]}
              value={filter.access ?? ''}
              onChange={(event) => update({ access: event.target.value || undefined })}
            />
            <div className="flex gap-2">
              <Button variant="outline" onClick={() => setMoreFilters((value) => !value)}>{moreFilters ? 'Fewer filters' : 'More filters'}</Button>
              <Button variant="outline" onClick={clearFilters}>Clear</Button>
            </div>
          </div>

          {moreFilters ? (
            <div className="grid gap-3 rounded-md border border-admin-border p-3 sm:grid-cols-2 lg:grid-cols-4">
              <Input label="Registered from" type="date" value={filter.registeredFrom ?? ''} onChange={(e) => update({ registeredFrom: e.target.value || undefined })} />
              <Input label="Registered to" type="date" value={filter.registeredTo ?? ''} onChange={(e) => update({ registeredTo: e.target.value || undefined })} />
              <Input label="Candidate ID" value={filter.candidateId ?? ''} onChange={(e) => update({ candidateId: e.target.value || undefined })} />
              <Select label="Registration method" placeholder="Any" options={[{ value: 'email', label: 'Email' }, { value: 'google', label: 'Google' }, { value: 'apple', label: 'Apple' }]} value={filter.registrationMethod ?? ''} onChange={(e) => update({ registrationMethod: e.target.value || undefined })} />
              <Select label="Email verified" placeholder="Any" options={yesNoOptions} value={filter.emailVerified === undefined ? '' : String(filter.emailVerified)} onChange={(e) => update({ emailVerified: toBool(e.target.value) })} />
              <Select label="Exam booking" placeholder="Any" options={[{ value: 'booked', label: 'Booked' }, { value: 'not_booked', label: 'Not booked' }, { value: 'not_sure', label: 'Not sure' }]} value={filter.bookingStatus ?? ''} onChange={(e) => update({ bookingStatus: e.target.value || undefined })} />
              <Input label="Exam within (days)" type="number" min={1} value={filter.examWithinDays ?? ''} onChange={(e) => update({ examWithinDays: toInt(e.target.value) })} />
              <Select label="Phone country" placeholder="Any" options={(values?.phoneCountries ?? []).map((code) => ({ value: code, label: code }))} value={filter.phoneCountry ?? ''} onChange={(e) => update({ phoneCountry: e.target.value || undefined })} />
              <Select label="Target work country" placeholder="Any" options={(values?.targetCountries ?? []).map((name) => ({ value: name, label: name }))} value={filter.targetCountry ?? ''} onChange={(e) => update({ targetCountry: e.target.value || undefined })} />
              <Select label="Package" placeholder="Any" options={(values?.packages ?? []).map((name) => ({ value: name, label: name }))} value={filter.plan ?? ''} onChange={(e) => update({ plan: e.target.value || undefined })} />
              <Input label="Purchased from" type="date" value={filter.purchasedFrom ?? ''} onChange={(e) => update({ purchasedFrom: e.target.value || undefined })} />
              <Input label="Purchased to" type="date" value={filter.purchasedTo ?? ''} onChange={(e) => update({ purchasedTo: e.target.value || undefined })} />
              <Select label="Expiring within" placeholder="Any" options={[{ value: '7', label: '7 days' }, { value: '30', label: '30 days' }]} value={filter.expiringWithinDays ? String(filter.expiringWithinDays) : ''} onChange={(e) => update({ expiringWithinDays: toInt(e.target.value) })} />
              <Input label="Writing credits at least" type="number" min={0} value={filter.minWritingCredits ?? ''} onChange={(e) => update({ minWritingCredits: toInt(e.target.value) })} />
              <Input label="Speaking credits at least" type="number" min={0} value={filter.minSpeakingCredits ?? ''} onChange={(e) => update({ minSpeakingCredits: toInt(e.target.value) })} />
              <Select label="Original source" placeholder="Any" options={[{ value: 'google', label: 'Google' }, { value: 'meta', label: 'Meta' }, { value: 'direct', label: 'Direct' }, { value: 'other', label: 'Other' }, { value: 'unknown', label: 'Unknown' }]} value={filter.source ?? ''} onChange={(e) => update({ source: e.target.value || undefined })} />
              <Select label="Campaign" placeholder="Any" options={(values?.campaigns ?? []).map((name) => ({ value: name, label: name }))} value={filter.campaign ?? ''} onChange={(e) => update({ campaign: e.target.value || undefined })} />
              <Select label="Email consent" placeholder="Any" options={yesNoOptions} value={filter.emailConsent === undefined ? '' : String(filter.emailConsent)} onChange={(e) => update({ emailConsent: toBool(e.target.value) })} />
              <Select label="WhatsApp consent" placeholder="Any" options={yesNoOptions} value={filter.whatsAppConsent === undefined ? '' : String(filter.whatsAppConsent)} onChange={(e) => update({ whatsAppConsent: toBool(e.target.value) })} />
              <Select label="Last active within" placeholder="Any" options={[{ value: '1', label: '24 hours' }, { value: '7', label: '7 days' }, { value: '30', label: '30 days' }]} value={filter.activeWithinDays ? String(filter.activeWithinDays) : ''} onChange={(e) => update({ activeWithinDays: toInt(e.target.value) })} />
              <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={filter.excludeSuppressed === true} onChange={(e) => update({ excludeSuppressed: e.target.checked || undefined })} />Exclude suppressed contacts</label>
              <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={filter.onlineNow === true} onChange={(e) => update({ onlineNow: e.target.checked || undefined })} />Currently online</label>
              <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={filter.neverPractised === true} onChange={(e) => update({ neverPractised: e.target.checked || undefined })} />Never started practice</label>
              <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={filter.hasAssessment === true} onChange={(e) => update({ hasAssessment: e.target.checked || undefined })} />Has assessment submissions</label>
              <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={filter.missingPhone === true} onChange={(e) => update({ missingPhone: e.target.checked || undefined })} />Missing phone</label>
              <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={filter.missingExamDate === true} onChange={(e) => update({ missingExamDate: e.target.checked || undefined })} />No exam date</label>
              <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={filter.possibleDuplicate === true} onChange={(e) => update({ possibleDuplicate: e.target.checked || undefined })} />Possible duplicates</label>
              <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={filter.includeTestAccounts === true} onChange={(e) => update({ includeTestAccounts: e.target.checked || undefined })} />Include test accounts</label>
            </div>
          ) : null}

          <div className="flex flex-wrap items-center gap-2 text-sm">
            <span className="text-admin-fg-muted">Saved views:</span>
            {views.slice(0, 11).map((view) => (
              <Button key={view.id} variant={activeView?.id === view.id ? 'primary' : 'outline'} size="sm" onClick={() => applyView(view)}>{view.name}</Button>
            ))}
          </div>

          <div className="flex flex-wrap items-center justify-between gap-2">
            <p className="text-sm text-admin-fg-muted">
              {total.toLocaleString()} matching{selected.size > 0 ? ` · ${selected.size} selected` : ''}{loading ? ' · loading…' : ''}
            </p>
            <div className="w-48">
              <Select
                aria-label="Sort by"
                options={[
                  { value: 'registered', label: 'Newest first' },
                  { value: 'last_active', label: 'Last active' },
                  { value: 'name', label: 'Name' },
                  { value: 'exam_date', label: 'Soonest exam' },
                ]}
                value={sort}
                onChange={(event) => setSort(event.target.value)}
              />
            </div>
          </div>

          {listError ? <InlineAlert variant="error">{listError}</InlineAlert> : null}

          <DataTable
            columns={columns}
            data={items}
            keyExtractor={(row) => row.id}
            selectable
            selectedKeys={selected}
            onSelectionChange={setSelected}
            emptyMessage="No candidates match these filters."
            aria-label="Candidates"
          />
          <Pagination page={page} pageSize={pageSize} total={total} onPageChange={setPage} onPageSizeChange={setPageSize} pageSizeOptions={[25, 50, 100, 200]} />
        </div>
      ) : null}

      {subTab === 'overview' ? (
        <div className="space-y-4">
          <div className="flex flex-wrap items-end gap-3">
            <Input label="From" type="date" value={overviewFrom} onChange={(event) => setOverviewFrom(event.target.value)} />
            <Input label="To" type="date" value={overviewTo} onChange={(event) => setOverviewTo(event.target.value)} />
            {overview ? <p className="pb-2 text-sm text-admin-fg-muted">{overview.from} to {overview.to} (last 30 days unless changed)</p> : null}
          </div>
          {overview ? (
            <>
              <h3 className="text-sm font-semibold text-admin-fg-strong">Acquisition</h3>
              <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
                <KpiTile label="Registrations completed" value={overview.acquisition.registrations} />
                <KpiTile label="Mobile captured" value={overview.acquisition.mobileCaptured} />
                <KpiTile label="Valid E.164 mobile" value={overview.acquisition.mobileValid} />
                <KpiTile label="Signup starts (see Marketing analytics)" value="N/A" />
              </div>
              <div className="grid gap-3 md:grid-cols-2 lg:grid-cols-4">
                <Breakdown title="Registration method" rows={overview.acquisition.byMethod} />
                <Breakdown title="Original source" rows={overview.acquisition.bySource} />
                <Breakdown title="Phone country" rows={overview.acquisition.byPhoneCountry} />
                <Breakdown title="Profession" rows={overview.acquisition.byProfession} />
              </div>
              <h3 className="text-sm font-semibold text-admin-fg-strong">Engagement</h3>
              <div className="grid grid-cols-2 gap-3 lg:grid-cols-3">
                <KpiTile label="Active 24 hours" value={overview.engagement.active24Hours} />
                <KpiTile label="Active 7 days" value={overview.engagement.active7Days} />
                <KpiTile label="Active 30 days" value={overview.engagement.active30Days} />
                <KpiTile label="First practice attempted" value={overview.engagement.firstPracticeAttempted} />
                <KpiTile label="Mocks attempted" value={overview.engagement.mocksAttempted} />
                <KpiTile label="Sami free messages used" value={overview.engagement.samiIntroUsed} />
              </div>
              <h3 className="text-sm font-semibold text-admin-fg-strong">Commercial</h3>
              <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
                <KpiTile label="Never purchased" value={overview.commercial.free} />
                <KpiTile label="Ever purchased" value={overview.commercial.everPaid} />
                <KpiTile label="Active paid" value={overview.commercial.activePaid} />
                <KpiTile label="Purchases in period" value={overview.commercial.purchasesInRange} />
                <KpiTile label="Purchases last 7 days" value={overview.commercial.purchasesLast7Days} />
                <KpiTile label="Expiring in 7 days" value={overview.commercial.expiringIn7Days} />
                <KpiTile label="Expiring in 30 days" value={overview.commercial.expiringIn30Days} />
              </div>
              <div className="grid gap-3 md:grid-cols-2">
                <Breakdown title="Package mix (active)" rows={overview.commercial.packageMix} />
                <Breakdown title="Source to paid" rows={overview.commercial.sourceToPaid.map((row) => ({ label: `${row.source}: ${row.paid} paid of ${row.registrations}`, count: row.paid }))} />
              </div>
            </>
          ) : <p className="text-sm text-admin-fg-muted">Loading…</p>}
        </div>
      ) : null}

      {subTab === 'live' ? (
        <div className="space-y-4">
          <div className="grid grid-cols-2 gap-3 lg:grid-cols-3">
            <KpiTile label="Online Now" value={presenceValue(live?.live?.onlineNow)} />
            <KpiTile label={`Active last ${live?.live?.activeWindowMinutes ?? 5} min`} value={presenceValue(live?.live?.activeRecently)} />
            <KpiTile label="Currently practising" value={presenceValue(live?.live?.practising)} />
            <KpiTile label="Active today" value={liveValue(live?.activeToday)} />
            <KpiTile label="Active 7 days" value={liveValue(live?.active7Days)} />
            <KpiTile label="Active 30 days" value={liveValue(live?.active30Days)} />
          </div>
          <p className="text-sm text-admin-fg-muted">
            Approximate live count{live?.live ? `, updated ${secondsAgo(live.live.updatedAt, now)}` : ''}. Online Now is unique signed-in candidates with a visible Web App tab and a signal within about {Math.round((live?.live?.onlineWindowSeconds ?? 150) / 60 * 10) / 10} minutes, so two tabs are one member. Active today is unique signed-in candidates active today (Cairo time), which is not the same as active subscriptions. Staff and test accounts are left out.
          </p>
          {live?.live?.history?.length ? (
            <div>
              <h3 className="mb-2 text-sm font-semibold text-admin-fg-strong">Online over the last 24 hours</h3>
              <div className="flex h-24 items-end gap-px" role="img" aria-label="Online candidates over the last 24 hours">
                {live.live.history.map((point) => {
                  const peak = Math.max(1, ...live.live!.history.map((item) => item.online));
                  return <div key={point.at} className="min-w-[2px] flex-1 bg-primary/70" style={{ height: `${(point.online / peak) * 100}%` }} title={`${new Date(point.at).toLocaleTimeString()}: ${point.online}`} />;
                })}
              </div>
              <p className="mt-1 text-xs text-admin-fg-muted">Restarts with each release. Public website visitors are in Marketing analytics, labelled separately.</p>
            </div>
          ) : null}
        </div>
      ) : null}

      {subTab === 'views' ? (
        <div className="space-y-3">
          <div className="flex flex-wrap items-end gap-2">
            <div className="min-w-[14rem] flex-1">
              <Input label="Save the current filters as a view" placeholder="Name this view" value={newViewName} onChange={(event) => setNewViewName(event.target.value)} />
            </div>
            <Button
              variant="outline"
              disabled={!newViewName.trim()}
              onClick={async () => {
                await saveCandidateView(newViewName.trim(), effectiveFilter, activeView?.columns ?? []);
                setNewViewName('');
                loadViews();
              }}
            >
              Save view
            </Button>
          </div>
          <ul className="divide-y divide-admin-border rounded-md border border-admin-border">
            {views.map((view) => (
              <li key={view.id} className="flex flex-wrap items-center justify-between gap-2 p-3 text-sm">
                <span>
                  {view.name}
                  <span className="block text-xs text-admin-fg-muted">{view.builtIn ? 'Built in' : 'Saved'} · {view.columns.length} columns</span>
                </span>
                <span className="flex gap-2">
                  <Button variant="outline" size="sm" onClick={() => applyView(view)}>Apply</Button>
                  {!view.builtIn ? (
                    <Button variant="outline" size="sm" onClick={async () => { await deleteCandidateView(view.id); loadViews(); }}>Delete</Button>
                  ) : null}
                </span>
              </li>
            ))}
          </ul>
        </div>
      ) : null}

      {subTab === 'history' ? (
        <div className="space-y-2">
          <p className="text-sm text-admin-fg-muted">Who exported what and when. No export file is kept.</p>
          {history === null ? <p className="text-sm text-admin-fg-muted">Loading…</p> : null}
          {history?.length === 0 ? <p className="text-sm text-admin-fg-muted">No exports yet.</p> : null}
          <ul className="divide-y divide-admin-border rounded-md border border-admin-border">
            {(history ?? []).map((row) => (
              <li key={row.id} className="p-3 text-sm">
                <strong>{new Date(row.at).toLocaleString()}</strong> by {row.by}
                <span className="block text-xs text-admin-fg-muted">
                  {row.details?.scope} · {row.details?.purpose} · {row.details?.format} · {row.details?.rows ?? 0} rows · {row.details?.columns?.length ?? 0} columns · {row.details?.fileName}
                </span>
              </li>
            ))}
          </ul>
        </div>
      ) : null}

      {subTab === 'providers' ? (
        <div className="max-w-2xl space-y-4">
          {providers ? (
            <>
              <div className="rounded-md border border-admin-border p-3 text-sm">
                <p className="font-semibold text-admin-fg-strong">Google: {providers.google.configured ? 'live' : 'not set up, button hidden'}</p>
                <p className="text-admin-fg-muted">Client ID and secret live in Admin &gt; Settings. Authorised redirect URI:</p>
                <code className="break-all text-xs">{providers.google.callbackUrl}</code>
              </div>
              <div className="space-y-3 rounded-md border border-admin-border p-3 text-sm">
                <p className="font-semibold text-admin-fg-strong">Apple: {providers.apple.configured ? 'live' : 'not set up, button hidden'}</p>
                <p className="text-admin-fg-muted">From the Apple Developer account: a Services ID, your Team ID, and a Sign in with Apple key. Return URL to register with Apple:</p>
                <code className="break-all text-xs">{providers.apple.callbackUrl}</code>
                <label className="flex items-center gap-2"><input type="checkbox" checked={apple.enabled} onChange={(e) => setApple((c) => ({ ...c, enabled: e.target.checked }))} />Show Continue with Apple</label>
                <Input label="Services ID" value={apple.clientId} onChange={(e) => setApple((c) => ({ ...c, clientId: e.target.value }))} />
                <Input label="Team ID" value={apple.teamId} onChange={(e) => setApple((c) => ({ ...c, teamId: e.target.value }))} />
                <Input label="Key ID" value={apple.keyId} onChange={(e) => setApple((c) => ({ ...c, keyId: e.target.value }))} />
                <div className="flex flex-col gap-1.5">
                  <label htmlFor="applePrivateKey" className="font-semibold">Private key (.p8 file contents)</label>
                  <textarea
                    id="applePrivateKey"
                    rows={5}
                    className="w-full rounded-md border border-admin-border bg-transparent p-2 font-mono text-xs"
                    placeholder={providers.apple.keyStored ? 'A key is stored. Leave blank to keep it.' : '-----BEGIN PRIVATE KEY-----'}
                    autoComplete="off"
                    spellCheck={false}
                    value={apple.privateKey}
                    onChange={(e) => setApple((c) => ({ ...c, privateKey: e.target.value }))}
                  />
                </div>
                {appleMessage ? <p className="text-sm text-admin-fg-muted" role="status">{appleMessage}</p> : null}
                <Button onClick={saveApple}>Save Apple sign-in</Button>
              </div>
            </>
          ) : <p className="text-sm text-admin-fg-muted">Loading…</p>}
        </div>
      ) : null}

      {options?.canExport ? (
        <CandidateExportWizard
          open={wizardOpen}
          onClose={() => setWizardOpen(false)}
          columns={options.columns}
          filter={effectiveFilter}
          filteredCount={total}
          totalCount={live?.totalRegistered ?? null}
          selectedIds={[...selected]}
          viewName={activeView?.name ?? null}
          initialColumns={activeView?.columns ?? null}
          canExportOperational={options.canExportOperational}
          views={views}
          onViewsChanged={loadViews}
          onDone={setToast}
        />
      ) : null}
    </div>
  );
}
