/**
 * Listening Pathway API client.
 *
 * Covers the Listening Module Phase 1 foundation:
 *   audio-check -> diagnostic -> pathway-generation -> results.
 *
 * Backend base route: /v1/listening-pathway/
 * (NOT /v1/listening/* — that namespace is reserved for the legacy V2
 * listening surface.)
 *
 * Pattern mirrors lib/reading-pathway-api.ts. Field names are normalised to
 * camelCase regardless of whether the backend returns PascalCase
 * (System.Text.Json default for ASP.NET Core records) or camelCase. Date
 * strings flow through as ISO strings — call sites parse them as needed.
 */

import { apiClient } from './api';

// Public type exports

/**
 * Flattened projection of the learner's listening profile.
 *
 * Mirrors backend `LearnerListeningProfileResponse`. Stage values:
 *   onboarding | audio_check | diagnostic | foundation | practice | mastery.
 */
export interface ListeningProfile {
  userId: string;
  targetBand: string;
  examDate: string | null;
  hoursPerWeek: number;
  profession: string;
  englishExposureSource: string;
  comfortBritish: number;
  comfortAustralian: number;
  comfortVarious: number;
  hasTakenBefore: boolean;
  previousScore: number | null;
  selfRatedSpeed: number;
  selfRatedNoteTaking: number;
  selfRatedSpelling: number;
  currentStage: string;
  currentReadinessScore: number | null;
  predictedScore: number | null;
  onboardingCompletedAt: string;
  audioCheckPassedAt: string | null;
  pathwayGeneratedAt: string | null;
  updatedAt: string;
}

/**
 * Self-reported playback check outcome (§5.4).
 */
export interface AudioCheckPayload {
  outcome: 'clear' | 'quiet' | 'failed';
  volumeLevel?: number;
}

/**
 * Single MCQ option projection for a learner-facing question.
 * Either tuple form `{ key, text }` or a raw record on the wire — the
 * normaliser collapses both into this shape.
 */
export interface DiagnosticQuestionOption {
  key: string;
  text: string;
}

/**
 * LEARNER-SAFE diagnostic question projection.
 * Never carries the correct answer, accepted synonyms, transcript evidence,
 * or explanation markdown.
 */
export interface DiagnosticQuestion {
  id: string;
  questionNumber: number;
  /** "A" | "B" | "C" | "accent_test" */
  part: 'A' | 'B' | 'C' | 'accent_test';
  /** gap_fill | mcq3 | mcq4 | ... */
  questionType: string;
  stem: string;
  /** Null for Part-A gap-fill items where the learner types a phrase. */
  options: DiagnosticQuestionOption[] | null;
  audioAssetId: string | null;
  /** Short-lived signed playback URL — never a raw S3 key. */
  audioPlaybackUrl: string | null;
  /** One or more of L1..L8. */
  subSkillTags: string[];
  /** "en-GB" | "en-AU" | "en-US" | "en-XX". */
  accent: string;
  /** 0 in diagnostic mode (no replays); >0 in practice modes. */
  maxReplays: number;
  /** False during diagnostic, true in review mode after submission. */
  transcriptAvailable: boolean;
}

/**
 * Single per-question answer payload inside a diagnostic submission.
 */
export interface DiagnosticAnswerInput {
  questionId: string;
  selectedOption?: string;
  learnerAnswer?: string;
  isUnknown: boolean;
  timeSpentSeconds: number;
  replaysUsed: number;
  markedForReview: boolean;
}

/**
 * Bulk submission of all 23 diagnostic answers plus optional notes (§6.3).
 */
export interface SubmitDiagnosticPayload {
  sessionId: string;
  answers: DiagnosticAnswerInput[];
  totalDurationSeconds: number;
  notesByQuestionId?: Record<string, string>;
}

/**
 * Rolling per-sub-skill mastery score (L1..L8).
 */
export interface SkillScore {
  skillCode: string;
  label: string;
  currentScore: number;
  diagnosticScore: number;
  questionsAttempted: number;
  questionsCorrect: number;
}

/**
 * Per-accent learner competence breakdown.
 */
export interface AccentProgress {
  /** british | australian | us | non_native */
  accent: string;
  label: string;
  accuracyPercentage: number;
  questionsAttempted: number;
  minutesListened: number;
  selfConfidenceRating: number;
}

/**
 * Spelling-vs-meaning example pair for the spelling-tolerance widget.
 */
export interface SpellingExample {
  wrong: string;
  right: string;
}

/**
 * Hero band of the diagnostic results page (§6.4).
 */
export interface DiagnosticHero {
  rawScore: number;
  totalQuestions: number;
  scaledScore: number;
  gradeLabel: string;
  confidenceLowerBound: number;
  confidenceUpperBound: number;
  targetBandLabel: string;
}

/**
 * Note-taking volume + dropped-detail analytics block (§6.4).
 */
export interface NoteTakingStats {
  charactersTyped: number;
  typicalRangeLow: number;
  typicalRangeHigh: number;
  droppedDetails: string[];
}

/**
 * Spelling-tolerance analytics block (§6.4).
 */
export interface SpellingStats {
  meaningCorrectSpellingWrong: number;
  examples: SpellingExample[];
}

/**
 * Time-on-task breakdown by part + hesitation flags (§6.4).
 */
export interface TimeAnalysis {
  partABreakdown: number;
  partBBreakdown: number;
  partCBreakdown: number;
  hesitationFlags: string[];
}

/**
 * One week of the generated 12-week roadmap (§6.4, §27).
 */
export interface RoadmapWeek {
  weekNumber: number;
  /** foundation | practice | mastery */
  phase: string;
  /** L1..L8 sub-skill codes targeted this week. */
  focusSkills: string[];
  /** Accent codes targeted this week. */
  focusAccents: string[];
  dailyMinutes: number;
  mockAtEndOfWeek: boolean;
  notes: string;
}

/**
 * Multi-section diagnostic results envelope rendered on §6.4.
 */
export interface DiagnosticResult {
  sessionId: string;
  submittedAt: string;
  hero: DiagnosticHero;
  skillRadar: SkillScore[];
  accentChart: AccentProgress[];
  noteTakingStats: NoteTakingStats;
  spellingStats: SpellingStats;
  timeAnalysis: TimeAnalysis;
  roadmap: RoadmapWeek[];
}

/**
 * Full deserialised pathway response for the roadmap screen.
 */
export interface Pathway {
  totalWeeks: number;
  generatedAt: string;
  weeks: RoadmapWeek[];
}

/**
 * Lightweight pathway-status probe used by the listening landing page.
 */
export interface StageInfo {
  hasProfile: boolean;
  currentStage: string;
  diagnosticCompletedAt?: string;
  pathwayGeneratedAt?: string;
  currentReadinessScore?: number;
  daysUntilExam?: number;
}

/**
 * One row of the Listening daily plan (§8.1 / §10). The backend caps the
 * plan at 4 items per learner per day to keep cognitive load manageable.
 */
export interface DailyPlanItem {
  id: string;
  /** Backend `PlanDate` — emitted as `yyyy-MM-dd`. */
  planDate: string;
  ordinal: number;
  /**
   * One of: drill | accent_drill | dictation | pronunciation_review |
   * wrong_review | lesson | mock | strategy_read.
   */
  itemType: string;
  /** L1..L8 sub-skill code for drill-style items, else null. */
  focusSkill: string | null;
  /** Canonical accent code (british / australian / us / non_native) for
   * accent-drill items, else null. */
  focusAccent: string | null;
  estimatedMinutes: number;
  /** Item-type-specific payload — e.g. `{ questionIds: string[] }` for
   * drills, `{ cardIds: string[] }` for pronunciation reviews. */
  payload: Record<string, unknown>;
  /** pending | in_progress | completed | skipped. */
  status: string;
  startedAt: string | null;
  completedAt: string | null;
}

// HTTP helper — delegates to the shared API client (lib/api.ts) so every call
// inherits auth (Bearer), CSRF header, credentials, timeout,
// retry-on-5xx/408/429, and a normalized `ApiError` (carries `status` + code +
// retryable, detectable via `isApiError`). The shared `ApiError` exposes the
// same `.status` field the local `ApiError` shape below declares, so the 404 →
// null mapping in `getListeningProfile` keeps working. Call sites keep passing
// `JSON.stringify(...)` string bodies, forwarded verbatim with a JSON
// Content-Type.

interface ApiError extends Error {
  status?: number;
  detail?: unknown;
}

async function api<T>(path: string, init?: RequestInit): Promise<T> {
  return apiClient.request<T>(path, init);
}

// Shape normalisers — backend may emit PascalCase or camelCase depending on
// the System.Text.Json policy applied by the route handler. Pick whichever is
// present.

type RawRecord = Record<string, unknown>;

function asRecord(value: unknown): RawRecord {
  return value && typeof value === 'object' ? (value as RawRecord) : {};
}

/** Read a single field by either casing. */
function pick<T = unknown>(source: RawRecord, ...keys: string[]): T | undefined {
  for (const key of keys) {
    if (key in source) {
      return source[key] as T;
    }
    const alt = key.charAt(0).toUpperCase() + key.slice(1);
    if (alt in source) {
      return source[alt] as T;
    }
    const camel = key.charAt(0).toLowerCase() + key.slice(1);
    if (camel in source) {
      return source[camel] as T;
    }
  }
  return undefined;
}

function pickString(source: RawRecord, ...keys: string[]): string {
  const value = pick<unknown>(source, ...keys);
  return value === null || value === undefined ? '' : String(value);
}

function pickOptionalString(source: RawRecord, ...keys: string[]): string | null {
  const value = pick<unknown>(source, ...keys);
  if (value === null || value === undefined) return null;
  return String(value);
}

function pickNumber(source: RawRecord, fallback = 0, ...keys: string[]): number {
  const value = pick<unknown>(source, ...keys);
  if (typeof value === 'number') return value;
  if (typeof value === 'string' && value.trim() !== '') {
    const parsed = Number(value);
    if (!Number.isNaN(parsed)) return parsed;
  }
  return fallback;
}

function pickOptionalNumber(source: RawRecord, ...keys: string[]): number | null {
  const value = pick<unknown>(source, ...keys);
  if (value === null || value === undefined) return null;
  if (typeof value === 'number') return value;
  if (typeof value === 'string' && value.trim() !== '') {
    const parsed = Number(value);
    if (!Number.isNaN(parsed)) return parsed;
  }
  return null;
}

function pickBoolean(source: RawRecord, ...keys: string[]): boolean {
  const value = pick<unknown>(source, ...keys);
  return Boolean(value);
}

function pickStringArray(source: RawRecord, ...keys: string[]): string[] {
  const value = pick<unknown>(source, ...keys);
  if (Array.isArray(value)) return value.map((entry) => String(entry));
  return [];
}

function pickArray(source: RawRecord, ...keys: string[]): unknown[] {
  const value = pick<unknown>(source, ...keys);
  return Array.isArray(value) ? value : [];
}

/**
 * Parse a date-shaped value into an ISO string, or `null` when absent.
 * Accepts strings, numbers (epoch ms), and `Date` instances.
 */
function parseDateField(source: RawRecord, ...keys: string[]): string | null {
  const value = pick<unknown>(source, ...keys);
  if (value === null || value === undefined) return null;
  if (value instanceof Date) return value.toISOString();
  if (typeof value === 'number') return new Date(value).toISOString();
  if (typeof value === 'string') return value;
  return null;
}

function normalizeProfile(raw: unknown): ListeningProfile {
  const record = asRecord(raw);
  return {
    userId: pickString(record, 'userId'),
    targetBand: pickString(record, 'targetBand'),
    examDate: parseDateField(record, 'examDate'),
    hoursPerWeek: pickNumber(record, 0, 'hoursPerWeek'),
    profession: pickString(record, 'profession'),
    englishExposureSource: pickString(record, 'englishExposureSource'),
    comfortBritish: pickNumber(record, 0, 'comfortBritish'),
    comfortAustralian: pickNumber(record, 0, 'comfortAustralian'),
    comfortVarious: pickNumber(record, 0, 'comfortVarious'),
    hasTakenBefore: pickBoolean(record, 'hasTakenBefore'),
    previousScore: pickOptionalNumber(record, 'previousScore'),
    selfRatedSpeed: pickNumber(record, 0, 'selfRatedSpeed'),
    selfRatedNoteTaking: pickNumber(record, 0, 'selfRatedNoteTaking'),
    selfRatedSpelling: pickNumber(record, 0, 'selfRatedSpelling'),
    currentStage: pickString(record, 'currentStage') || 'onboarding',
    currentReadinessScore: pickOptionalNumber(record, 'currentReadinessScore'),
    predictedScore: pickOptionalNumber(record, 'predictedScore'),
    onboardingCompletedAt: parseDateField(record, 'onboardingCompletedAt') ?? '',
    audioCheckPassedAt: parseDateField(record, 'audioCheckPassedAt'),
    pathwayGeneratedAt: parseDateField(record, 'pathwayGeneratedAt'),
    updatedAt: parseDateField(record, 'updatedAt') ?? '',
  };
}

function normalizeQuestionOption(raw: unknown, fallbackKey: string): DiagnosticQuestionOption {
  if (raw && typeof raw === 'object') {
    const record = raw as RawRecord;
    const key = pick<unknown>(record, 'key', 'optionKey', 'value', 'id');
    const text = pick<unknown>(record, 'text', 'label', 'title');
    return {
      key: key === null || key === undefined ? fallbackKey : String(key),
      text: text === null || text === undefined ? '' : String(text),
    };
  }
  return { key: fallbackKey, text: raw === null || raw === undefined ? '' : String(raw) };
}

function normalizeQuestionOptions(raw: unknown): DiagnosticQuestionOption[] | null {
  if (raw === null || raw === undefined) return null;
  if (Array.isArray(raw)) {
    return raw.map((entry, index) => normalizeQuestionOption(entry, String.fromCharCode(65 + index)));
  }
  if (typeof raw === 'object') {
    return Object.entries(raw as RawRecord).map(([key, value]) => normalizeQuestionOption(value, key));
  }
  return null;
}

function normalizeDiagnosticQuestion(raw: unknown): DiagnosticQuestion {
  const record = asRecord(raw);
  const part = pickString(record, 'part') as DiagnosticQuestion['part'];
  return {
    id: pickString(record, 'id'),
    questionNumber: pickNumber(record, 0, 'questionNumber'),
    part: (['A', 'B', 'C', 'accent_test'] as const).includes(part) ? part : 'A',
    questionType: pickString(record, 'questionType'),
    stem: pickString(record, 'stem'),
    options: normalizeQuestionOptions(pick(record, 'options')),
    audioAssetId: pickOptionalString(record, 'audioAssetId'),
    audioPlaybackUrl: pickOptionalString(record, 'audioPlaybackUrl'),
    subSkillTags: pickStringArray(record, 'subSkillTags'),
    accent: pickString(record, 'accent'),
    maxReplays: pickNumber(record, 0, 'maxReplays'),
    transcriptAvailable: pickBoolean(record, 'transcriptAvailable'),
  };
}

function normalizeSkillScore(raw: unknown): SkillScore {
  const record = asRecord(raw);
  const code = pickString(record, 'skillCode');
  return {
    skillCode: code,
    label: pickString(record, 'label') || skillLabel(code),
    currentScore: pickNumber(record, 0, 'currentScore'),
    diagnosticScore: pickNumber(record, 0, 'diagnosticScore'),
    questionsAttempted: pickNumber(record, 0, 'questionsAttempted'),
    questionsCorrect: pickNumber(record, 0, 'questionsCorrect'),
  };
}

function normalizeAccentProgress(raw: unknown): AccentProgress {
  const record = asRecord(raw);
  const accent = pickString(record, 'accent');
  return {
    accent,
    label: pickString(record, 'label') || accentLabel(accent),
    accuracyPercentage: pickNumber(record, 0, 'accuracyPercentage'),
    questionsAttempted: pickNumber(record, 0, 'questionsAttempted'),
    minutesListened: pickNumber(record, 0, 'minutesListened'),
    selfConfidenceRating: pickNumber(record, 0, 'selfConfidenceRating'),
  };
}

function normalizeRoadmapWeek(raw: unknown): RoadmapWeek {
  const record = asRecord(raw);
  return {
    weekNumber: pickNumber(record, 0, 'weekNumber'),
    phase: pickString(record, 'phase'),
    focusSkills: pickStringArray(record, 'focusSkills'),
    focusAccents: pickStringArray(record, 'focusAccents'),
    dailyMinutes: pickNumber(record, 0, 'dailyMinutes'),
    mockAtEndOfWeek: pickBoolean(record, 'mockAtEndOfWeek'),
    notes: pickString(record, 'notes'),
  };
}

function normalizeHero(raw: unknown): DiagnosticHero {
  const record = asRecord(raw);
  return {
    rawScore: pickNumber(record, 0, 'rawScore'),
    totalQuestions: pickNumber(record, 0, 'totalQuestions'),
    scaledScore: pickNumber(record, 0, 'scaledScore'),
    gradeLabel: pickString(record, 'gradeLabel'),
    confidenceLowerBound: pickNumber(record, 0, 'confidenceLowerBound'),
    confidenceUpperBound: pickNumber(record, 0, 'confidenceUpperBound'),
    targetBandLabel: pickString(record, 'targetBandLabel'),
  };
}

function normalizeNoteTakingStats(raw: unknown): NoteTakingStats {
  const record = asRecord(raw);
  return {
    charactersTyped: pickNumber(record, 0, 'charactersTyped'),
    typicalRangeLow: pickNumber(record, 0, 'typicalRangeLow'),
    typicalRangeHigh: pickNumber(record, 0, 'typicalRangeHigh'),
    droppedDetails: pickStringArray(record, 'droppedDetails'),
  };
}

function normalizeSpellingStats(raw: unknown): SpellingStats {
  const record = asRecord(raw);
  return {
    meaningCorrectSpellingWrong: pickNumber(record, 0, 'meaningCorrectSpellingWrong'),
    examples: pickArray(record, 'examples').map((entry) => {
      const example = asRecord(entry);
      return {
        wrong: pickString(example, 'wrong'),
        right: pickString(example, 'right'),
      };
    }),
  };
}

function normalizeTimeAnalysis(raw: unknown): TimeAnalysis {
  const record = asRecord(raw);
  return {
    partABreakdown: pickNumber(record, 0, 'partABreakdown'),
    partBBreakdown: pickNumber(record, 0, 'partBBreakdown'),
    partCBreakdown: pickNumber(record, 0, 'partCBreakdown'),
    hesitationFlags: pickStringArray(record, 'hesitationFlags'),
  };
}

function normalizeDiagnosticResult(raw: unknown, fallbackSessionId?: string): DiagnosticResult {
  const record = asRecord(raw);
  return {
    sessionId: pickString(record, 'sessionId') || fallbackSessionId || '',
    submittedAt: parseDateField(record, 'submittedAt') ?? '',
    hero: normalizeHero(pick(record, 'hero')),
    skillRadar: pickArray(record, 'skillRadar').map(normalizeSkillScore),
    accentChart: pickArray(record, 'accentChart').map(normalizeAccentProgress),
    noteTakingStats: normalizeNoteTakingStats(pick(record, 'noteTakingStats')),
    spellingStats: normalizeSpellingStats(pick(record, 'spellingStats')),
    timeAnalysis: normalizeTimeAnalysis(pick(record, 'timeAnalysis')),
    roadmap: pickArray(record, 'roadmap').map(normalizeRoadmapWeek),
  };
}

function normalizePathway(raw: unknown): Pathway {
  const record = asRecord(raw);
  return {
    totalWeeks: pickNumber(record, 0, 'totalWeeks'),
    generatedAt: parseDateField(record, 'generatedAt') ?? '',
    weeks: pickArray(record, 'weeks').map(normalizeRoadmapWeek),
  };
}

function normalizeStageInfo(raw: unknown): StageInfo {
  const record = asRecord(raw);
  const diagnosticCompletedAt = parseDateField(record, 'diagnosticCompletedAt');
  const pathwayGeneratedAt = parseDateField(record, 'pathwayGeneratedAt');
  const readiness = pickOptionalNumber(record, 'currentReadinessScore');
  const daysUntilExam = pickOptionalNumber(record, 'daysUntilExam');
  const stage: StageInfo = {
    hasProfile: pickBoolean(record, 'hasProfile'),
    currentStage: pickString(record, 'currentStage') || 'onboarding',
  };
  if (diagnosticCompletedAt !== null) stage.diagnosticCompletedAt = diagnosticCompletedAt;
  if (pathwayGeneratedAt !== null) stage.pathwayGeneratedAt = pathwayGeneratedAt;
  if (readiness !== null) stage.currentReadinessScore = readiness;
  if (daysUntilExam !== null) stage.daysUntilExam = daysUntilExam;
  return stage;
}

// Display label maps

/**
 * Map an L1..L8 sub-skill code to its human display label.
 */
export function skillLabel(code: string): string {
  switch (code) {
    case 'L1': return 'Detail capture';
    case 'L2': return 'Note-taking speed';
    case 'L3': return 'Spelling accuracy';
    case 'L4': return 'Gist comprehension';
    case 'L5': return 'Distractor recognition';
    case 'L6': return 'Inference';
    case 'L7': return 'Speaker stance';
    case 'L8': return 'Accent adaptation';
    default: return code;
  }
}

/**
 * Map an accent code to its human display label.
 * british -> "British", australian -> "Australian", us -> "North American",
 * non_native -> "Non-native".
 */
export function accentLabel(code: string): string {
  switch (code) {
    case 'british': return 'British';
    case 'australian': return 'Australian';
    case 'us': return 'North American';
    case 'non_native': return 'Non-native';
    default: return code;
  }
}

// sessionStorage cache helpers — keep diagnostic results recoverable across
// soft navigations even if the API is briefly unavailable.

function diagnosticCacheKey(sessionId: string): string {
  return `listening_diagnostic_result_${sessionId}`;
}

function cacheDiagnosticResult(sessionId: string, result: DiagnosticResult): void {
  if (typeof window === 'undefined') return;
  try {
    window.sessionStorage.setItem(diagnosticCacheKey(sessionId), JSON.stringify(result));
  } catch {
    /* sessionStorage may be unavailable (private mode, quota); ignore */
  }
}

function readCachedDiagnosticResult(sessionId: string): DiagnosticResult | null {
  if (typeof window === 'undefined') return null;
  try {
    const raw = window.sessionStorage.getItem(diagnosticCacheKey(sessionId));
    if (!raw) return null;
    const parsed = JSON.parse(raw) as unknown;
    return normalizeDiagnosticResult(parsed, sessionId);
  } catch {
    return null;
  }
}

// Profile

/**
 * Fetch the learner's listening profile. Resolves to `null` when the learner
 * has not yet onboarded (HTTP 404).
 */
export async function getListeningProfile(): Promise<ListeningProfile | null> {
  try {
    const raw = await api<unknown>('/v1/listening-pathway/profile');
    return normalizeProfile(raw);
  } catch (error) {
    const status = (error as ApiError).status;
    if (status === 404) return null;
    throw error;
  }
}

/**
 * Record the outcome of the audio-playback self-check (§5.4) and advance the
 * learner to the diagnostic stage.
 */
export async function submitAudioCheck(payload: AudioCheckPayload): Promise<{
  success: boolean;
  currentStage: string;
  audioCheckPassedAt: string | null;
}> {
  const raw = await api<unknown>('/v1/listening-pathway/audio-check', {
    method: 'POST',
    body: JSON.stringify(payload),
  });
  const record = asRecord(raw);
  return {
    success: pickBoolean(record, 'success'),
    currentStage: pickString(record, 'currentStage') || 'diagnostic',
    audioCheckPassedAt: parseDateField(record, 'audioCheckPassedAt'),
  };
}

// Diagnostic

/**
 * Begin a 23-question listening diagnostic (§6.1).
 */
export async function startDiagnostic(): Promise<{
  sessionId: string;
  totalQuestions: number;
  estimatedMinutes: number;
}> {
  const raw = await api<unknown>('/v1/listening-pathway/diagnostic/start', { method: 'POST' });
  const record = asRecord(raw);
  return {
    sessionId: pickString(record, 'sessionId'),
    totalQuestions: pickNumber(record, 23, 'totalQuestions'),
    estimatedMinutes: pickNumber(record, 30, 'estimatedMinutes'),
  };
}

/**
 * Load the learner-safe question projection for an in-progress diagnostic
 * session.
 */
export async function getDiagnosticQuestions(sessionId: string): Promise<DiagnosticQuestion[]> {
  const raw = await api<unknown>(
    `/v1/listening-pathway/diagnostic/sessions/${encodeURIComponent(sessionId)}/questions`,
  );
  const list = Array.isArray(raw) ? raw : pickArray(asRecord(raw), 'questions', 'items');
  return list.map(normalizeDiagnosticQuestion);
}

/**
 * Persist a single per-question attempt as the learner moves through the
 * diagnostic. Mirrors the design's auto-save semantics so the learner can
 * resume mid-flight.
 */
export async function submitDiagnosticAnswer(
  sessionId: string,
  answer: DiagnosticAnswerInput,
): Promise<{ accepted: boolean }> {
  const raw = await api<unknown>(
    `/v1/listening-pathway/diagnostic/sessions/${encodeURIComponent(sessionId)}/attempts/${encodeURIComponent(answer.questionId)}`,
    {
      method: 'POST',
      body: JSON.stringify(answer),
    },
  );
  const record = asRecord(raw);
  const accepted = pick<unknown>(record, 'accepted');
  return { accepted: accepted === undefined ? true : Boolean(accepted) };
}

/**
 * Auto-save learner scratch notes captured during practice or diagnostic
 * (§25.7). Pass `questionId` for per-question notes or omit it for session
 * notes.
 */
export async function saveSessionNotes(
  sessionId: string,
  payload: { questionId?: string; noteMarkdown: string },
): Promise<{ savedAt: string }> {
  const raw = await api<unknown>(
    `/v1/listening-pathway/practice/sessions/${encodeURIComponent(sessionId)}/notes`,
    {
      method: 'POST',
      body: JSON.stringify(payload),
    },
  );
  const record = asRecord(raw);
  return { savedAt: parseDateField(record, 'savedAt') ?? new Date().toISOString() };
}

/**
 * Submit all diagnostic answers and receive the full results envelope (§6.3,
 * §6.4). The response is cached in `window.sessionStorage` keyed by
 * `listening_diagnostic_result_{sessionId}` so the results screen can recover
 * even if the API briefly errors on the follow-up GET.
 */
export async function submitDiagnostic(payload: SubmitDiagnosticPayload): Promise<DiagnosticResult> {
  const raw = await api<unknown>('/v1/listening-pathway/diagnostic/submit', {
    method: 'POST',
    body: JSON.stringify(payload),
  });
  const result = normalizeDiagnosticResult(raw, payload.sessionId);
  cacheDiagnosticResult(payload.sessionId, result);
  return result;
}

/**
 * Fetch the persisted diagnostic results for a completed session. Falls back
 * to the `window.sessionStorage` cache populated by {@link submitDiagnostic}
 * when the API call fails.
 */
export async function getDiagnosticResults(sessionId: string): Promise<DiagnosticResult> {
  try {
    const raw = await api<unknown>(
      `/v1/listening-pathway/diagnostic-results/${encodeURIComponent(sessionId)}`,
    );
    const result = normalizeDiagnosticResult(raw, sessionId);
    cacheDiagnosticResult(sessionId, result);
    return result;
  } catch (error) {
    const cached = readCachedDiagnosticResult(sessionId);
    if (cached) return cached;
    throw error;
  }
}

// Pathway, Stage, and Analytics

/**
 * Fetch the learner's full 12-week listening roadmap.
 */
export async function getListeningPathway(): Promise<Pathway> {
  const raw = await api<unknown>('/v1/listening-pathway/pathway');
  return normalizePathway(raw);
}

/**
 * Lightweight stage probe — used by the landing page to decide which screen
 * to route the learner into.
 */
export async function getCurrentStage(): Promise<StageInfo> {
  const raw = await api<unknown>('/v1/listening-pathway/stage');
  return normalizeStageInfo(raw);
}

/**
 * Fetch rolling L1..L8 sub-skill scores for the skill-radar visualisation.
 * Missing labels are filled in from the local {@link skillLabel} map.
 */
export async function getSkillScores(): Promise<SkillScore[]> {
  const raw = await api<unknown>('/v1/listening-pathway/skills/scores');
  const list = Array.isArray(raw) ? raw : pickArray(asRecord(raw), 'skills', 'items');
  return list.map(normalizeSkillScore);
}

/**
 * Fetch per-accent progress for the accent-progress chart. Missing labels are
 * filled in from the local {@link accentLabel} map.
 */
export async function getAccentProgress(): Promise<AccentProgress[]> {
  const raw = await api<unknown>('/v1/listening-pathway/accents/progress');
  const list = Array.isArray(raw) ? raw : pickArray(asRecord(raw), 'accents', 'items');
  return list.map(normalizeAccentProgress);
}

// Daily plan engine (Phase 3 §8 / §10)
//
// Backend service: IListeningDailyPlanService
// (Services/Listening/ListeningDailyPlanService.cs). Endpoints live under
// /v1/listening-pathway/plan. The list endpoint generates today's items on
// first touch — so the dashboard can simply call `getTodayPlan()` and trust
// it to return the canonical plan.

function normalizeDailyPlanItem(raw: unknown): DailyPlanItem {
  const record = asRecord(raw);
  const rawPayload = pick(record, 'payload', 'payloadJson');
  let payload: Record<string, unknown>;
  if (rawPayload && typeof rawPayload === 'object') {
    payload = rawPayload as Record<string, unknown>;
  } else if (typeof rawPayload === 'string') {
    try {
      const parsed = JSON.parse(rawPayload) as unknown;
      payload = parsed && typeof parsed === 'object'
        ? (parsed as Record<string, unknown>)
        : {};
    } catch {
      payload = {};
    }
  } else {
    payload = {};
  }

  return {
    id: pickString(record, 'id'),
    planDate: pickString(record, 'planDate'),
    ordinal: pickNumber(record, 0, 'ordinal'),
    itemType: pickString(record, 'itemType'),
    focusSkill: pickOptionalString(record, 'focusSkill'),
    focusAccent: pickOptionalString(record, 'focusAccent'),
    estimatedMinutes: pickNumber(record, 0, 'estimatedMinutes'),
    payload,
    status: pickString(record, 'status') || 'pending',
    startedAt: parseDateField(record, 'startedAt'),
    completedAt: parseDateField(record, 'completedAt'),
  };
}

/**
 * Fetch today's Listening daily plan. The backend generates items on first
 * touch when today's plan is empty, so the dashboard can call this once on
 * mount without explicitly generating.
 */
export async function getTodayPlan(): Promise<DailyPlanItem[]> {
  const raw = await api<unknown>('/v1/listening-pathway/plan/today');
  const list = Array.isArray(raw) ? raw : pickArray(asRecord(raw), 'items', 'plan');
  return list.map(normalizeDailyPlanItem);
}

/**
 * Transition a plan item to `in_progress` and stamp `startedAt`. The backend
 * returns the updated item.
 */
export async function startPlanItem(id: string): Promise<DailyPlanItem> {
  const raw = await api<unknown>(
    `/v1/listening-pathway/plan/items/${encodeURIComponent(id)}/start`,
    { method: 'POST' },
  );
  return normalizeDailyPlanItem(raw);
}

/**
 * Transition a plan item to `completed`. The backend stamps `completedAt`.
 */
export async function completePlanItem(id: string): Promise<DailyPlanItem> {
  const raw = await api<unknown>(
    `/v1/listening-pathway/plan/items/${encodeURIComponent(id)}/complete`,
    { method: 'POST' },
  );
  return normalizeDailyPlanItem(raw);
}

/**
 * Skip a plan item with an optional reason. The reason is embedded in the
 * item's payload JSON for analytics; pass `undefined` for the default
 * `"user_skip"` marker.
 */
export async function skipPlanItem(
  id: string,
  reason?: string,
): Promise<DailyPlanItem> {
  const raw = await api<unknown>(
    `/v1/listening-pathway/plan/items/${encodeURIComponent(id)}/skip`,
    {
      method: 'POST',
      body: JSON.stringify({ reason: reason ?? null }),
    },
  );
  return normalizeDailyPlanItem(raw);
}

// Pronunciation library (SM-2 spaced repetition) — Phase 4 §15
//
// Backend service: IPronunciationService (Services/Listening/PronunciationService.cs).
// Endpoints live under /v1/listening-pathway/pronunciation.

/**
 * Per-learner pronunciation card joined to its master row. Mirrors backend
 * `PronunciationCardDto`. The `id` is the LearnerPronunciationCard row id —
 * pass this to `submitPronunciationReview` / `removePronunciationCard`.
 */
export interface PronunciationCardDto {
  id: string;
  pronunciationCardId: string;
  word: string;
  pronunciationIpa: string;
  audioBritishUrl: string | null;
  audioAustralianUrl: string | null;
  definitionEn: string;
  easiness: number;
  intervalDays: number;
  repetitions: number;
  retentionScore: number;
  nextReviewAt: string;
  lastReviewedAt: string | null;
  addedAt: string;
}

/** Aggregate retention counters for the learner's deck. */
export interface PronunciationStatsDto {
  total: number;
  mastered: number;
  learning: number;
  struggling: number;
  dueToday: number;
}

/** Result returned by `submitPronunciationReview` after an SM-2 update. */
export interface PronunciationReviewResult {
  cardId: string;
  intervalDays: number;
  nextReviewAt: string;
  retentionScore: number;
}

function normalizePronunciationCard(raw: unknown): PronunciationCardDto {
  const record = asRecord(raw);
  return {
    id: pickString(record, 'id'),
    pronunciationCardId: pickString(record, 'pronunciationCardId'),
    word: pickString(record, 'word'),
    pronunciationIpa: pickString(record, 'pronunciationIpa'),
    audioBritishUrl: pickOptionalString(record, 'audioBritishUrl'),
    audioAustralianUrl: pickOptionalString(record, 'audioAustralianUrl'),
    definitionEn: pickString(record, 'definitionEn'),
    easiness: pickNumber(record, 2.5, 'easiness'),
    intervalDays: pickNumber(record, 1, 'intervalDays'),
    repetitions: pickNumber(record, 0, 'repetitions'),
    retentionScore: pickNumber(record, 0, 'retentionScore'),
    nextReviewAt: parseDateField(record, 'nextReviewAt') ?? '',
    lastReviewedAt: parseDateField(record, 'lastReviewedAt'),
    addedAt: parseDateField(record, 'addedAt') ?? '',
  };
}

function normalizePronunciationStats(raw: unknown): PronunciationStatsDto {
  const record = asRecord(raw);
  return {
    total: pickNumber(record, 0, 'total'),
    mastered: pickNumber(record, 0, 'mastered'),
    learning: pickNumber(record, 0, 'learning'),
    struggling: pickNumber(record, 0, 'struggling'),
    dueToday: pickNumber(record, 0, 'dueToday'),
  };
}

function normalizePronunciationReviewResult(raw: unknown): PronunciationReviewResult {
  const record = asRecord(raw);
  return {
    cardId: pickString(record, 'cardId'),
    intervalDays: pickNumber(record, 1, 'intervalDays'),
    nextReviewAt: parseDateField(record, 'nextReviewAt') ?? '',
    retentionScore: pickNumber(record, 0, 'retentionScore'),
  };
}

/** List every pronunciation card the learner has subscribed to. */
export async function getPronunciationCards(): Promise<PronunciationCardDto[]> {
  const raw = await api<unknown>('/v1/listening-pathway/pronunciation');
  const list = Array.isArray(raw) ? raw : pickArray(asRecord(raw), 'cards', 'items');
  return list.map(normalizePronunciationCard);
}

/**
 * Add a word to the learner's pronunciation deck. Idempotent — re-adding an
 * existing word returns the existing subscription rather than creating a
 * duplicate.
 */
export async function addPronunciationCard(
  word: string,
  source?: string,
): Promise<PronunciationCardDto> {
  const raw = await api<unknown>('/v1/listening-pathway/pronunciation', {
    method: 'POST',
    body: JSON.stringify({ word, source: source ?? 'manual' }),
  });
  return normalizePronunciationCard(raw);
}

/**
 * Fetch up to `max` (default 25) pronunciation cards that are due for review
 * today (NextReviewAt &le; now).
 */
export async function getDueForReview(max?: number): Promise<PronunciationCardDto[]> {
  const params = max && max > 0 ? `?max=${encodeURIComponent(max)}` : '';
  const raw = await api<unknown>(`/v1/listening-pathway/pronunciation/due${params}`);
  const list = Array.isArray(raw) ? raw : pickArray(asRecord(raw), 'cards', 'items');
  return list.map(normalizePronunciationCard);
}

/**
 * Submit an SM-2 quality rating for a card. Quality scale:
 *   0 = didn't catch | 3 = hard | 4 = got it | 5 = easy.
 */
export async function submitPronunciationReview(
  cardId: string,
  quality: number,
): Promise<PronunciationReviewResult> {
  const raw = await api<unknown>(
    `/v1/listening-pathway/pronunciation/${encodeURIComponent(cardId)}/review`,
    {
      method: 'POST',
      body: JSON.stringify({ quality }),
    },
  );
  return normalizePronunciationReviewResult(raw);
}

/** Delete the learner's subscription to a pronunciation card. */
export async function removePronunciationCard(cardId: string): Promise<void> {
  await api<void>(`/v1/listening-pathway/pronunciation/${encodeURIComponent(cardId)}`, {
    method: 'DELETE',
  });
}

/** Fetch aggregate stats for the learner's pronunciation deck. */
export async function getPronunciationStats(): Promise<PronunciationStatsDto> {
  const raw = await api<unknown>('/v1/listening-pathway/pronunciation/stats');
  return normalizePronunciationStats(raw);
}

// Dictation drills (Phase 4 — OET_LISTENING_MODULE_PATHWAY.md §14).
//
// Three RPC-style endpoints:
//   • POST /v1/listening-pathway/dictation/sessions  — start a drill set
//   • POST /v1/listening-pathway/dictation/{id}/submit
//   • GET  /v1/listening-pathway/dictation/stats
//
// All three are LearnerOnly. Backend grades the answer with healthcare-spelling
// tolerance (typo within Levenshtein 1 → IsCorrect=false, OffByOneTypo=true).

/**
 * Lightweight per-drill projection used to render the dictation player.
 * Backend never leaks the transcript from this endpoint — the transcript is
 * only revealed via the {@link DictationResult} after submission.
 */
export interface DictationDrillDto {
  id: string;
  /** single_term | short_phrase | full_sentence | mini_consultation */
  drillType: string;
  /** Short-lived signed playback URL (or null if audio is missing). */
  audioAssetUrl: string | null;
  durationSeconds: number;
  /** "en-GB" | "en-AU" | "en-US" | "en-XX" */
  accent: string;
  /** 1..5 difficulty band. */
  difficulty: number;
}

/**
 * Per-attempt grading envelope returned after submitting a single drill answer.
 * `correctAnswer` is always populated so the UI can render a diff regardless
 * of the outcome.
 */
export interface DictationResult {
  drillId: string;
  isCorrect: boolean;
  /** True when the learner's answer was within Levenshtein 1 of canonical or a variant. */
  offByOneTypo: boolean;
  /** Canonical transcript text — surfaced so the UI can compare side-by-side. */
  correctAnswer: string;
  learnerAnswer: string;
  /** Next scheduled review (ISO). Null when the drill has just been scheduled. */
  nextReviewAt: string | null;
}

/**
 * Aggregate dictation progress for the dashboard header. `accuracyPercentage`
 * is a 0..100 decimal already rounded server-side.
 */
export interface DictationStats {
  totalAttempted: number;
  /** Answered correctly at least twice (rolling-correct streak). */
  mastered: number;
  /** Attempted more than twice without ever getting it right. */
  struggling: number;
  accuracyPercentage: number;
}

function normalizeDictationDrill(raw: unknown): DictationDrillDto {
  const record = asRecord(raw);
  return {
    id: pickString(record, 'id'),
    drillType: pickString(record, 'drillType'),
    audioAssetUrl: pickOptionalString(record, 'audioAssetUrl'),
    durationSeconds: pickNumber(record, 0, 'durationSeconds'),
    accent: pickString(record, 'accent'),
    difficulty: pickNumber(record, 1, 'difficulty'),
  };
}

function normalizeDictationResult(raw: unknown, fallbackId: string): DictationResult {
  const record = asRecord(raw);
  return {
    drillId: pickString(record, 'drillId') || fallbackId,
    isCorrect: pickBoolean(record, 'isCorrect'),
    offByOneTypo: pickBoolean(record, 'offByOneTypo'),
    correctAnswer: pickString(record, 'correctAnswer'),
    learnerAnswer: pickString(record, 'learnerAnswer'),
    nextReviewAt: parseDateField(record, 'nextReviewAt'),
  };
}

function normalizeDictationStats(raw: unknown): DictationStats {
  const record = asRecord(raw);
  return {
    totalAttempted: pickNumber(record, 0, 'totalAttempted'),
    mastered: pickNumber(record, 0, 'mastered'),
    struggling: pickNumber(record, 0, 'struggling'),
    accuracyPercentage: pickNumber(record, 0, 'accuracyPercentage'),
  };
}

/**
 * Start a dictation drill set. Backend mixes due review items with fresh
 * drills the learner has not yet attempted and varies the difficulty
 * distribution. Default target is 8 drills per set.
 */
export async function startDictationSession(targetCount = 8): Promise<DictationDrillDto[]> {
  const raw = await api<unknown>('/v1/listening-pathway/dictation/sessions', {
    method: 'POST',
    body: JSON.stringify({ targetCount }),
  });
  const list = Array.isArray(raw) ? raw : pickArray(asRecord(raw), 'drills', 'items');
  return list.map(normalizeDictationDrill);
}

/**
 * Submit a transcription for a single dictation drill. Backend grades with
 * healthcare-spelling tolerance — a Levenshtein-1 typo returns
 * `isCorrect=false, offByOneTypo=true` so the UI can prompt "Did you mean…?"
 * rather than penalise a minor slip.
 */
export async function submitDictationAnswer(
  drillId: string,
  learnerAnswer: string,
): Promise<DictationResult> {
  const raw = await api<unknown>(
    `/v1/listening-pathway/dictation/${encodeURIComponent(drillId)}/submit`,
    {
      method: 'POST',
      body: JSON.stringify({ learnerAnswer }),
    },
  );
  return normalizeDictationResult(raw, drillId);
}

/**
 * Fetch aggregate dictation stats for the dashboard header (Mastered,
 * Struggling, Accuracy).
 */
export async function getDictationStats(): Promise<DictationStats> {
  const raw = await api<unknown>('/v1/listening-pathway/dictation/stats');
  return normalizeDictationStats(raw);
}

// Consolidated re-export — every function is already exported inline above;
// this block makes the public surface explicit at the bottom of the file for
// callers / tooling that prefer a single import-site for the module.

export {
  getListeningProfile as fetchListeningProfile,
  submitAudioCheck as submitListeningAudioCheck,
  startDiagnostic as startListeningDiagnostic,
  getDiagnosticQuestions as getListeningDiagnosticQuestions,
  submitDiagnosticAnswer as submitListeningDiagnosticAnswer,
  saveSessionNotes as saveListeningSessionNotes,
  submitDiagnostic as submitListeningDiagnostic,
  getDiagnosticResults as getListeningDiagnosticResults,
};
