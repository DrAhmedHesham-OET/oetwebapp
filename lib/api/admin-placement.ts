import { apiRequest, toNullableString, type ApiRecord } from './client';

/**
 * Admin surface for the placement test: the pending-review queue, the item-bank
 * inventory, the engine health and the on-demand engine self-check. The
 * placement engine runs inside the OET API (native since 2026-10-20), so
 * reviewers act here and never log into anything else.
 */

export interface PlacementReviewEntry {
  sessionId: string;
  flagType: string;
  module: string;
  details: string;
  timestamp: string;
  /** The task the flag is about; null on an engine that predates the field. */
  taskId: string | null;
}

/** One submitted Speaking/Writing task of a review session. */
export interface PlacementReviewTask {
  taskId: string;
  module: string;
  taskType: string;
  /** 'pending_review' | 'rated' | 'human_scored' | 'unusable' (kept as sent). */
  status: string;
  hasRecording: boolean;
}

export interface PlacementReviewSession {
  sessionId: string;
  taskId: string;
  /** 'SPK' | 'WRT'; '' on an engine that predates the field. */
  module: string;
  taskType: string;
  taskPrompt: string | null;
  candidateAudioUrl: string | null;
  candidateDraft: string | null;
  transcript: string | null;
  atLower: Record<string, number>;
  atUpper: Record<string, number>;
  aiRationale: string | null;
  ratingId: string;
  rater: string;
  flags: string[];
  /** The exact rubric trait keys for this task's module - the only valid keys
   *  of a human score. Empty when the engine predates the field. */
  traits: string[];
  /** Every submitted task of the session; empty when the engine predates the field. */
  tasks: PlacementReviewTask[];
}

export interface PlacementEngineHealth {
  ready: boolean;
  checks?: Record<string, unknown>;
  /** Whether an automated rater is configured for Speaking and Writing. */
  rating?: {
    speaking: boolean;
    writing: boolean;
    speaking_provider?: string | null;
    writing_provider?: string | null;
  };
}

export async function fetchPlacementReviewQueue(): Promise<PlacementReviewEntry[]> {
  const rows = await apiRequest<ApiRecord[]>('/v1/admin/placement/review/queue');
  return (Array.isArray(rows) ? rows : []).map((row) => ({
    sessionId: String(row.session_id ?? ''),
    flagType: String(row.flag_type ?? ''),
    module: String(row.module ?? ''),
    details: String(row.details ?? ''),
    timestamp: String(row.timestamp ?? ''),
    taskId: toNullableString(row.task_id),
  }));
}

/** One review session. `taskId` picks the task to open; without it the engine
 *  opens the first task needing human attention. */
export async function fetchPlacementReviewSession(
  sessionId: string,
  taskId?: string,
): Promise<PlacementReviewSession> {
  const query = taskId ? `?taskId=${encodeURIComponent(taskId)}` : '';
  const row = await apiRequest<ApiRecord>(`/v1/admin/placement/review/${encodeURIComponent(sessionId)}${query}`);
  return {
    sessionId,
    taskId: String(row.task_id ?? taskId ?? ''),
    module: String(row.module ?? ''),
    taskType: String(row.task_type ?? ''),
    taskPrompt: typeof row.task_prompt === 'string' ? row.task_prompt : null,
    candidateAudioUrl: typeof row.candidate_audio_url === 'string' ? row.candidate_audio_url : null,
    candidateDraft: typeof row.candidate_draft === 'string' ? row.candidate_draft : null,
    transcript: typeof row.transcript === 'string' ? row.transcript : null,
    atLower: (row.at_lower ?? {}) as Record<string, number>,
    atUpper: (row.at_upper ?? {}) as Record<string, number>,
    aiRationale: typeof row.ai_rationale === 'string' ? row.ai_rationale : null,
    ratingId: String(row.rating_id ?? ''),
    rater: String(row.rater ?? ''),
    flags: Array.isArray(row.flags) ? row.flags.map(String) : [],
    traits: Array.isArray(row.traits) ? row.traits.map(String) : [],
    tasks: (Array.isArray(row.tasks) ? (row.tasks as ApiRecord[]) : []).map((task) => ({
      taskId: String(task.task_id ?? ''),
      module: String(task.module ?? ''),
      taskType: String(task.task_type ?? ''),
      status: String(task.status ?? ''),
      hasRecording: task.has_recording === true,
    })),
  };
}

/** Staff-only streaming of the candidate's recording through the OET proxy. */
/**
 * API path of a candidate recording for the review console. The route is
 * Bearer-authorised (AdminOnly), which a bare `<audio src>` cannot satisfy —
 * fetch it with `fetchAuthorizedObjectUrl` and play the object URL.
 */
export function resolvePlacementReviewAudioUrl(sessionId: string, taskId: string): string {
  return `/v1/admin/placement/review/${encodeURIComponent(sessionId)}/audio/${encodeURIComponent(taskId)}`;
}

/**
 * Re-run the automated rating for one task. The server ignores any rubric version
 * the client names: the new rating carries the rubric it really used, so none is sent.
 */
export async function rescorePlacementSession(
  sessionId: string,
  options: { taskId?: string; reason?: string } = {},
): Promise<ApiRecord> {
  return apiRequest(`/v1/admin/placement/review/${encodeURIComponent(sessionId)}/rescore`, {
    method: 'POST',
    body: JSON.stringify({
      task_id: options.taskId ?? null,
      reason: options.reason ?? 'Reviewer requested rescore',
    }),
  });
}

export async function humanScorePlacementSession(
  sessionId: string,
  taskId: string,
  atLower: Record<string, number>,
  atUpper: Record<string, number>,
  rationale: string,
): Promise<ApiRecord> {
  return apiRequest(`/v1/admin/placement/review/${encodeURIComponent(sessionId)}/human-score`, {
    method: 'POST',
    body: JSON.stringify({
      task_id: taskId,
      at_lower: atLower,
      at_upper: atUpper,
      rationale,
    }),
  });
}

export async function fetchPlacementEngineHealth(): Promise<PlacementEngineHealth> {
  return apiRequest<PlacementEngineHealth>('/v1/admin/placement/health');
}

export interface PlacementInventoryCell {
  module: string;
  band: string;
  total: number;
  active: number;
  inactive: number;
}

export interface PlacementInventoryTask {
  route: string;
  taskType: string;
  total: number;
  active: number;
}

/** A cell of the item bank that is too thin to rely on (module x band, optionally x sub-skill). */
export interface PlacementThinCell {
  module: string;
  band: string;
  subskill: string | null;
  count: number;
  reason: string;
}

/**
 * A cell with no operational item at all. For Speaking and Writing the `band`
 * field holds the ROUTE (for example "A2-B1"), not a CEFR band.
 */
export interface PlacementEmptyCell {
  module: string;
  band: string;
  subskill: string | null;
  taskType: string | null;
}

/** The same construct (Language Systems) or evidence focus (Reading / Listening) tested over and over. */
export interface PlacementDuplicatedConstruct {
  module: string;
  /** 'construct' | 'evidence_focus' (kept as sent). */
  kind: string;
  value: string;
  count: number;
  /** Band -> how many items test it at that band. */
  bands: Record<string, number>;
}

/** A topic family that recurs often enough to skew the topic mix. */
export interface PlacementRepeatedTopic {
  module: string;
  /** What `count` and `total` count: items, stimuli or tasks. */
  unit: string;
  topicFamily: string;
  count: number;
  total: number;
  /** 0..1 */
  share: number;
}

/** A cell without the alternate forms a retest needs. For Speaking / Writing `route` is set, else `band`. */
export interface PlacementParallelFormGap {
  module: string;
  band: string | null;
  route: string | null;
  taskType: string | null;
  /** Operational items or tasks in the cell. */
  count: number;
  /** Non-overlapping forms the cell can serve today. */
  forms: number;
  required: number;
  reason: string;
}

/** A single domain carrying a large share of one module's content. */
export interface PlacementOverRepresented {
  module: string;
  domain: string;
  unit: string;
  count: number;
  total: number;
  /** 0..1 */
  share: number;
}

export interface PlacementListeningVoices {
  /** False until at least one accent-varied clip is approved. */
  accentTracked: boolean;
  stimuli: number;
  /** Listening recordings with at least one approved accent clip (0 on a server that predates variants). */
  stimuliWithVariant: number;
  /** For example "2 speakers" -> number of stimuli. */
  speakerConfigurations: Record<string, number>;
  /** Accent label -> Listening recordings that have an approved clip in it. */
  accents: Record<string, number>;
  /** Clips made and not yet approved or rejected. */
  pendingVariants: number;
  note: string;
}

/** The author's review record of a content pack. The words are the author's ("author_checked", "pending", ...). */
export interface PlacementPackReview {
  keyRationale: string;
  biasCultural: string;
  audioQc: string;
  expertSignoff: string;
  notes: string | null;
}

/**
 * A content pack (blueprint coverage, parallel forms): new content kept apart from the approved pilot
 * bank, validated as a whole and skipped whole when anything is wrong.
 */
export interface PlacementPack {
  packId: string;
  title: string;
  purpose: string | null;
  authored: string | null;
  author: string | null;
  /** 'loaded' | 'skipped'. */
  status: string;
  /** Loaded and not switched off: new attempts may be served its content. */
  enabled: boolean;
  /** Why a skipped pack was skipped. */
  problems: string[];
  /** LS / RD / RD_stimuli / LSN / LSN_stimuli / WRT / SPK counts. */
  counts: Record<string, number>;
  review: PlacementPackReview;
}

/** One complete set ("A" is the pilot bank) of the scored Writing tasks of a route. */
export interface PlacementWritingFormSet {
  form: string;
  tasks: number;
  packId: string | null;
}

export interface PlacementWritingForms {
  route: string;
  sets: PlacementWritingFormSet[];
}

/** One complete set ("A" is the pilot bank) of the eight Speaking tasks of a route. */
export interface PlacementSpeakingFormSet {
  form: string;
  tasks: number;
  packId: string | null;
  /** Heard prompts of the set with no recording yet; a set with any is not offered to candidates. */
  waitingForAudio: number;
}

export interface PlacementSpeakingForms {
  route: string;
  sets: PlacementSpeakingFormSet[];
}

export interface PlacementExposureItem {
  itemId: string;
  module: string;
  band: string;
  packId: string | null;
  /** Attempts in the window that met the item. */
  count: number;
  /** 0..1 of the attempts in the window. */
  share: number;
}

/** How often items are served, rebuilt from the persisted attempts of the last 60 days. */
export interface PlacementExposure {
  /** Attempts the figures rest on (0 until the first refresh). */
  sessions: number;
  refreshedAt: string | null;
  items: number;
  neverServed: number;
  top: PlacementExposureItem[];
  /** The top items whose share is at or above `hotShare`, once `hotMinSessions` attempts back the figure. */
  hot: PlacementExposureItem[];
  hotShare: number;
  hotMinSessions: number;
}

// ── Question bank audit (specification Q-01 / Q-02) ─────────────────

/** Where the correct answers sit among the stored option positions. Delivery shuffles the options per candidate. */
export interface PlacementKeyAuditSlots {
  /** Option position ("1", "2", ...) -> how many keys sit there. */
  counts: Record<string, number>;
  keyed: number;
  maxSlot: number;
  /** 0..1 */
  maxShare: number;
  /** 0..1 - what a fair spread would give that slot. */
  expectedShare: number;
  /** True once enough items back the figure and one position holds more than the limit. */
  flagged: boolean;
}

export interface PlacementKeyAuditLength {
  measured: number;
  longest: number;
  /** 0..1 - how often the key is the strictly longest option. */
  longestRate: number;
  /** 0..1 - how often a fair spread would make it so. */
  longestExpectedRate: number;
  muchLonger: number;
  muchLongerRate: number;
  nearMean: number;
  nearMeanRate: number;
}

/** How often the key and the wrong options contain a word of a fixed list (cautious words, or extreme words). */
export interface PlacementKeyAuditWords {
  keysConsidered: number;
  keysWithWord: number;
  keyRate: number;
  distractorsConsidered: number;
  distractorsWithWord: number;
  distractorRate: number;
}

/** One module (band null) or one band of a module. */
export interface PlacementKeyAuditSummary {
  module: string;
  band: string | null;
  items: number;
  itemsWithKey: number;
  /** Number of options -> items. */
  optionCounts: Record<string, number>;
  keySlots: PlacementKeyAuditSlots;
  keyLength: PlacementKeyAuditLength;
  hedge: PlacementKeyAuditWords;
  absolute: PlacementKeyAuditWords;
  formInconsistent: number;
  /** Items with no recorded key, a key that is not an option, a duplicated option, or fewer than 3 / more than 5 options. */
  structuralProblems: number;
  missingRationale: number;
  missingTag: number;
}

export interface PlacementKeyAuditModule {
  module: string;
  summary: PlacementKeyAuditSummary;
  bands: PlacementKeyAuditSummary[];
}

export interface PlacementKeyAuditFlag {
  itemId: string;
  module: string;
  band: string;
  packId: string | null;
  /** Reason codes, for example 'key_much_longer' (kept as sent). */
  reasons: string[];
}

export interface PlacementKeyAuditThresholds {
  /** 0..1 */
  slotShare: number;
  slotMinItems: number;
  /** 0..1 */
  lengthTolerance: number;
  /** 1.3 = the key is at least 30 percent longer than the other options. */
  muchLongerRatio: number;
  minOptionWords: number;
  minOptions: number;
  maxOptions: number;
  hedgeWords: string[];
  absoluteWords: string[];
}

/**
 * A screen of the question text for answer cues and structural problems, computed on the server from the
 * loaded bank each time the inventory is read. It is not an expert review and not a calibration.
 */
export interface PlacementKeyAudit {
  scope: { items: number; pilotItems: number; packItems: number; packs: string[] };
  modules: PlacementKeyAuditModule[];
  /** The most flagged items, capped by the server; `flaggedTotal` counts all of them. */
  flaggedItems: PlacementKeyAuditFlag[];
  flaggedTotal: number;
  /** Reason code -> flagged items. */
  byReason: Record<string, number>;
  thresholds: PlacementKeyAuditThresholds;
  limitations: string[];
}

/** The rules the server applied when it flagged cells; the UI quotes them rather than keeping its own copy. */
export interface PlacementInventoryThresholds {
  /** A module x band with fewer operational items than this is thin. */
  thinBandItems: number;
  /** A sub-skill x band with fewer (but not zero) items than this is thin. */
  thinSubskillItems: number;
  parallelBlockItems: number;
  requiredParallelForms: number;
  repeatedConstructTotal: number;
  repeatedConstructPerBand: number;
  repeatedTopicMin: number;
  repeatedTopicShare: number;
  overRepresentedShare: number;
}

export interface PlacementInventory {
  generatedAt: string;
  rulesetVersion: string;
  objective: PlacementInventoryCell[];
  speaking: PlacementInventoryTask[];
  writing: PlacementInventoryTask[];
  totals: Record<string, number>;
  /** Reading / Listening: module -> band -> sub-skill -> operational item count (every canonical sub-skill, zero included). */
  subskillMatrix: Record<string, Record<string, Record<string, number>>>;
  /** Canonical sub-skill keys per module ('RD' | 'LSN'), in display order. Empty on a server that predates the field. */
  subskillKeys: Record<string, string[]>;
  /** Language Systems: band -> grammar / vocabulary operational item counts. */
  lsConstructs: Record<string, Record<string, number>>;
  thinCells: PlacementThinCell[];
  /** Domains carrying a large share of a module's content. */
  overRepresented: PlacementOverRepresented[];
  /** Objective modules: module -> band -> task type -> operational item count. */
  taskTypeMatrix: Record<string, Record<string, Record<string, number>>>;
  emptyCells: PlacementEmptyCell[];
  duplicatedConstructs: PlacementDuplicatedConstruct[];
  repeatedTopics: PlacementRepeatedTopic[];
  parallelForms: PlacementParallelFormGap[];
  /** Null on a server that predates the field. */
  listeningVoices: PlacementListeningVoices | null;
  /** Content packs; empty on a server that predates them. */
  packs: PlacementPack[];
  /** Alternate Writing task sets per route. */
  writingForms: PlacementWritingForms[];
  /** Alternate Speaking task sets per route; empty on a server that predates them. */
  speakingForms: PlacementSpeakingForms[];
  /** Null on a server that predates the field. */
  exposure: PlacementExposure | null;
  /** Question bank audit; null on a server that predates it or when the server could not compute it. */
  keyAudit: PlacementKeyAudit | null;
  thresholds: PlacementInventoryThresholds;
}

/** Used for any threshold a server does not send, so a report and its KPIs still agree with each other. */
const DEFAULT_INVENTORY_THRESHOLDS: PlacementInventoryThresholds = {
  thinBandItems: 9,
  thinSubskillItems: 2,
  parallelBlockItems: 5,
  requiredParallelForms: 2,
  repeatedConstructTotal: 3,
  repeatedConstructPerBand: 2,
  repeatedTopicMin: 4,
  repeatedTopicShare: 0.2,
  overRepresentedShare: 0.45,
};

function toCount(value: unknown): number {
  return typeof value === 'number' && Number.isFinite(value) ? value : 0;
}

function toNumberOrNull(value: unknown): number | null {
  return typeof value === 'number' && Number.isFinite(value) ? value : null;
}

function toBooleanOrNull(value: unknown): boolean | null {
  return typeof value === 'boolean' ? value : null;
}

function toText(value: unknown): string {
  return typeof value === 'string' ? value : '';
}

/** The value as a plain object, or null when it is absent, an array or a scalar. */
function toSectionRecord(value: unknown): ApiRecord | null {
  return value && typeof value === 'object' && !Array.isArray(value) ? (value as ApiRecord) : null;
}

/** Every row that is an object; anything else in the array is dropped. */
function toRecordRows(value: unknown): ApiRecord[] {
  if (!Array.isArray(value)) return [];
  const rows: ApiRecord[] = [];
  for (const entry of value) {
    const row = toSectionRecord(entry);
    if (row) rows.push(row);
  }
  return rows;
}

function toCountMap(value: unknown): Record<string, number> {
  const out: Record<string, number> = {};
  const record = toSectionRecord(value);
  if (!record) return out;
  for (const [key, count] of Object.entries(record)) out[key] = toCount(count);
  return out;
}

function toKeyLists(value: unknown): Record<string, string[]> {
  const out: Record<string, string[]> = {};
  const record = toSectionRecord(value);
  if (!record) return out;
  for (const [module, keys] of Object.entries(record)) {
    out[module] = Array.isArray(keys) ? keys.filter((key): key is string => typeof key === 'string') : [];
  }
  return out;
}

function toTasks(rows: unknown): PlacementInventoryTask[] {
  return (Array.isArray(rows) ? (rows as ApiRecord[]) : []).map((row) => ({
    route: String(row.route ?? ''),
    taskType: String(row.task_type ?? ''),
    total: toCount(row.total),
    active: toCount(row.active),
  }));
}

function toBandCounts(value: unknown): Record<string, Record<string, number>> {
  const out: Record<string, Record<string, number>> = {};
  if (!value || typeof value !== 'object') return out;
  for (const [band, cell] of Object.entries(value as ApiRecord)) {
    const counts: Record<string, number> = {};
    if (cell && typeof cell === 'object') {
      for (const [key, count] of Object.entries(cell as ApiRecord)) counts[key] = toCount(count);
    }
    out[band] = counts;
  }
  return out;
}

function toNestedCounts(value: unknown): Record<string, Record<string, Record<string, number>>> {
  const out: Record<string, Record<string, Record<string, number>>> = {};
  if (!value || typeof value !== 'object') return out;
  for (const [module, bands] of Object.entries(value as ApiRecord)) out[module] = toBandCounts(bands);
  return out;
}

function toPackReview(value: unknown): PlacementPackReview {
  const review: ApiRecord = toSectionRecord(value) ?? {};
  return {
    keyRationale: toText(review.key_rationale) || 'pending',
    biasCultural: toText(review.bias_cultural) || 'pending',
    audioQc: toText(review.audio_qc) || 'not_applicable',
    expertSignoff: toText(review.expert_signoff) || 'pending',
    notes: toNullableString(review.notes),
  };
}

function toExposureItem(row: ApiRecord): PlacementExposureItem {
  return {
    itemId: String(row.item_id ?? ''),
    module: String(row.module ?? ''),
    band: String(row.band ?? ''),
    packId: toNullableString(row.pack_id),
    count: toCount(row.count),
    share: toCount(row.share),
  };
}

function toKeyAuditWords(value: unknown): PlacementKeyAuditWords {
  const row: ApiRecord = toSectionRecord(value) ?? {};
  return {
    keysConsidered: toCount(row.keys_considered),
    keysWithWord: toCount(row.keys_with_word),
    keyRate: toCount(row.key_rate),
    distractorsConsidered: toCount(row.distractors_considered),
    distractorsWithWord: toCount(row.distractors_with_word),
    distractorRate: toCount(row.distractor_rate),
  };
}

function toKeyAuditSummary(row: ApiRecord): PlacementKeyAuditSummary {
  const slots: ApiRecord = toSectionRecord(row.key_slots) ?? {};
  const length: ApiRecord = toSectionRecord(row.key_length) ?? {};
  return {
    module: String(row.module ?? ''),
    band: toNullableString(row.band),
    items: toCount(row.items),
    itemsWithKey: toCount(row.items_with_key),
    optionCounts: toCountMap(row.option_counts),
    keySlots: {
      counts: toCountMap(slots.counts),
      keyed: toCount(slots.keyed),
      maxSlot: toCount(slots.max_slot),
      maxShare: toCount(slots.max_share),
      expectedShare: toCount(slots.expected_share),
      flagged: slots.flagged === true,
    },
    keyLength: {
      measured: toCount(length.measured),
      longest: toCount(length.longest),
      longestRate: toCount(length.longest_rate),
      longestExpectedRate: toCount(length.longest_expected_rate),
      muchLonger: toCount(length.much_longer),
      muchLongerRate: toCount(length.much_longer_rate),
      nearMean: toCount(length.near_mean),
      nearMeanRate: toCount(length.near_mean_rate),
    },
    hedge: toKeyAuditWords(row.hedge),
    absolute: toKeyAuditWords(row.absolute),
    formInconsistent: toCount(row.form_inconsistent),
    structuralProblems: toCount(row.structural_problems),
    missingRationale: toCount(row.missing_rationale),
    missingTag: toCount(row.missing_tag),
  };
}

function toStringList(value: unknown): string[] {
  return (Array.isArray(value) ? value : []).filter((entry): entry is string => typeof entry === 'string');
}

/** Null when the server sent no audit, or sent `unavailable` because it could not compute one. */
function toKeyAudit(value: unknown): PlacementKeyAudit | null {
  const audit = toSectionRecord(value);
  if (!audit || audit.unavailable === true) return null;
  const scope: ApiRecord = toSectionRecord(audit.scope) ?? {};
  const thresholds: ApiRecord = toSectionRecord(audit.thresholds) ?? {};
  return {
    scope: {
      items: toCount(scope.items),
      pilotItems: toCount(scope.pilot_items),
      packItems: toCount(scope.pack_items),
      packs: toStringList(scope.packs),
    },
    modules: toRecordRows(audit.modules).map((row) => ({
      module: String(row.module ?? ''),
      summary: toKeyAuditSummary(toSectionRecord(row.summary) ?? {}),
      bands: toRecordRows(row.bands).map(toKeyAuditSummary),
    })),
    flaggedItems: toRecordRows(audit.flagged_items).map((row) => ({
      itemId: String(row.item_id ?? ''),
      module: String(row.module ?? ''),
      band: String(row.band ?? ''),
      packId: toNullableString(row.pack_id),
      reasons: toStringList(row.reasons),
    })),
    flaggedTotal: toCount(audit.flagged_total),
    byReason: toCountMap(audit.by_reason),
    thresholds: {
      slotShare: toCount(thresholds.slot_share),
      slotMinItems: toCount(thresholds.slot_min_items),
      lengthTolerance: toCount(thresholds.length_tolerance),
      muchLongerRatio: toCount(thresholds.much_longer_ratio),
      minOptionWords: toCount(thresholds.min_option_words),
      minOptions: toCount(thresholds.min_options),
      maxOptions: toCount(thresholds.max_options),
      hedgeWords: toStringList(thresholds.hedge_words),
      absoluteWords: toStringList(thresholds.absolute_words),
    },
    limitations: toStringList(audit.limitations),
  };
}

/** Active item counts by skill × CEFR band (objective) and route (speaking /
 *  writing) — owner spec §8.1 content-completeness check. */
export async function fetchPlacementInventory(): Promise<PlacementInventory> {
  const payload = await apiRequest<ApiRecord>('/v1/admin/placement/inventory');
  const totals = (payload.totals ?? {}) as ApiRecord;
  const voices = toSectionRecord(payload.listening_voices);
  const exposure = toSectionRecord(payload.exposure);
  const thresholds: ApiRecord = toSectionRecord(payload.thresholds) ?? {};
  return {
    generatedAt: String(payload.generated_at ?? ''),
    rulesetVersion: String(payload.ruleset_version ?? 'unknown'),
    objective: toRecordRows(payload.objective).map((row) => ({
      module: String(row.module ?? ''),
      band: String(row.band ?? ''),
      total: toCount(row.total),
      active: toCount(row.active),
      inactive: toCount(row.inactive),
    })),
    speaking: toTasks(payload.speaking),
    writing: toTasks(payload.writing),
    totals: Object.fromEntries(Object.entries(totals).map(([key, value]) => [key, toCount(value)])),
    subskillMatrix: toNestedCounts(payload.subskill_matrix) as PlacementInventory['subskillMatrix'],
    subskillKeys: toKeyLists(payload.subskill_keys),
    lsConstructs: toBandCounts(payload.ls_constructs),
    thinCells: toRecordRows(payload.thin_cells).map((row) => ({
      module: String(row.module ?? ''),
      band: String(row.band ?? ''),
      subskill: toNullableString(row.subskill),
      count: toCount(row.count),
      reason: String(row.reason ?? ''),
    })),
    overRepresented: toRecordRows(payload.over_represented).map((row) => ({
      module: String(row.module ?? ''),
      domain: String(row.domain ?? ''),
      unit: String(row.unit ?? ''),
      count: toCount(row.count),
      total: toCount(row.total),
      share: toCount(row.share),
    })),
    taskTypeMatrix: toNestedCounts(payload.task_type_matrix),
    emptyCells: toRecordRows(payload.empty_cells).map((row) => ({
      module: String(row.module ?? ''),
      band: String(row.band ?? ''),
      subskill: toNullableString(row.subskill),
      taskType: toNullableString(row.task_type),
    })),
    duplicatedConstructs: toRecordRows(payload.duplicated_constructs).map((row) => ({
      module: String(row.module ?? ''),
      kind: String(row.kind ?? ''),
      value: String(row.value ?? ''),
      count: toCount(row.count),
      bands: toCountMap(row.bands),
    })),
    repeatedTopics: toRecordRows(payload.repeated_topics).map((row) => ({
      module: String(row.module ?? ''),
      unit: String(row.unit ?? ''),
      topicFamily: String(row.topic_family ?? ''),
      count: toCount(row.count),
      total: toCount(row.total),
      share: toCount(row.share),
    })),
    parallelForms: toRecordRows(payload.parallel_forms).map((row) => ({
      module: String(row.module ?? ''),
      band: toNullableString(row.band),
      route: toNullableString(row.route),
      taskType: toNullableString(row.task_type),
      count: toCount(row.count),
      // A count today; tolerate a list of form ids too.
      forms: Array.isArray(row.forms) ? row.forms.length : toCount(row.forms),
      required: toCount(row.required),
      reason: String(row.reason ?? ''),
    })),
    listeningVoices: voices
      ? {
          accentTracked: voices.accent_tracked === true,
          stimuli: toCount(voices.stimuli),
          stimuliWithVariant: toCount(voices.stimuli_with_variant),
          speakerConfigurations: toCountMap(voices.speaker_configurations),
          accents: toCountMap(voices.accents),
          pendingVariants: toCount(voices.pending_variants),
          note: toText(voices.note),
        }
      : null,
    packs: toRecordRows(payload.packs).map((row) => ({
      packId: String(row.pack_id ?? ''),
      title: String(row.title ?? ''),
      purpose: toNullableString(row.purpose),
      authored: toNullableString(row.authored),
      author: toNullableString(row.author),
      status: String(row.status ?? ''),
      enabled: row.enabled === true,
      problems: (Array.isArray(row.problems) ? row.problems : []).filter((p): p is string => typeof p === 'string'),
      counts: toCountMap(row.counts),
      review: toPackReview(row.review),
    })),
    writingForms: toRecordRows(payload.writing_forms).map((row) => ({
      route: String(row.route ?? ''),
      sets: toRecordRows(row.sets).map((set) => ({
        form: String(set.form ?? ''),
        tasks: toCount(set.tasks),
        packId: toNullableString(set.pack_id),
      })),
    })),
    speakingForms: toRecordRows(payload.speaking_forms).map((row) => ({
      route: String(row.route ?? ''),
      sets: toRecordRows(row.sets).map((set) => ({
        form: String(set.form ?? ''),
        tasks: toCount(set.tasks),
        packId: toNullableString(set.pack_id),
        waitingForAudio: toCount(set.waiting_for_audio),
      })),
    })),
    exposure: exposure
      ? {
          sessions: toCount(exposure.sessions),
          refreshedAt: toNullableString(exposure.refreshed_at),
          items: toCount(exposure.items),
          neverServed: toCount(exposure.never_served),
          top: toRecordRows(exposure.top).map(toExposureItem),
          hot: toRecordRows(exposure.hot).map(toExposureItem),
          hotShare: toNumberOrNull(exposure.hot_share) ?? 0.35,
          hotMinSessions: toNumberOrNull(exposure.hot_min_sessions) ?? 20,
        }
      : null,
    keyAudit: toKeyAudit(payload.key_audit),
    thresholds: {
      thinBandItems: toNumberOrNull(thresholds.thin_band_items) ?? DEFAULT_INVENTORY_THRESHOLDS.thinBandItems,
      thinSubskillItems: toNumberOrNull(thresholds.thin_subskill_items) ?? DEFAULT_INVENTORY_THRESHOLDS.thinSubskillItems,
      parallelBlockItems: toNumberOrNull(thresholds.parallel_block_items) ?? DEFAULT_INVENTORY_THRESHOLDS.parallelBlockItems,
      requiredParallelForms:
        toNumberOrNull(thresholds.required_parallel_forms) ?? DEFAULT_INVENTORY_THRESHOLDS.requiredParallelForms,
      repeatedConstructTotal:
        toNumberOrNull(thresholds.repeated_construct_total) ?? DEFAULT_INVENTORY_THRESHOLDS.repeatedConstructTotal,
      repeatedConstructPerBand:
        toNumberOrNull(thresholds.repeated_construct_per_band) ?? DEFAULT_INVENTORY_THRESHOLDS.repeatedConstructPerBand,
      repeatedTopicMin: toNumberOrNull(thresholds.repeated_topic_min) ?? DEFAULT_INVENTORY_THRESHOLDS.repeatedTopicMin,
      repeatedTopicShare: toNumberOrNull(thresholds.repeated_topic_share) ?? DEFAULT_INVENTORY_THRESHOLDS.repeatedTopicShare,
      overRepresentedShare:
        toNumberOrNull(thresholds.over_represented_share) ?? DEFAULT_INVENTORY_THRESHOLDS.overRepresentedShare,
    },
  };
}

/**
 * Switch a loaded content pack on or off for NEW attempts (an attempt keeps the packs it started with, so
 * a running test never changes). Audited on the server; a pack with no switch row is on.
 */
export async function setPlacementPackEnabled(
  packId: string,
  enabled: boolean,
  reason?: string,
): Promise<{ packId: string; enabled: boolean }> {
  const trimmed = reason?.trim();
  const result = await apiRequest<ApiRecord>(`/v1/admin/placement/packs/${encodeURIComponent(packId)}/state`, {
    method: 'POST',
    body: JSON.stringify(trimmed ? { enabled, reason: trimmed } : { enabled }),
  });
  return { packId: String(result?.pack_id ?? packId), enabled: result?.enabled === true };
}

// ── Listening audio and accents ──────────────────────────────────────

/**
 * Another recording of the SAME script in a different, legitimate accent. A variant is made here, listened to
 * by a person and approved here; only approved variants are ever served to a candidate.
 */
export interface PlacementAudioVariant {
  variantId: string;
  assetId: string;
  accent: string;
  label: string | null;
  voices: string[];
  contentType: string;
  durationSec: number;
  sizeBytes: number;
  /** 'pending' | 'approved' | 'rejected'. */
  status: string;
  /** True only when a person listened to the whole clip and approved it. An approval made without
   *  listening never serves a candidate. */
  listened: boolean;
  createdAt: string;
  createdBy: string | null;
  reviewedAt: string | null;
  reviewedBy: string | null;
  /** How the clip was made (null on a clip made before the studio recorded it). */
  modelId: string | null;
  outputFormat: string | null;
  sampleRateHz: number | null;
  /** SHA-256 of the stored file. */
  sha256: string | null;
  /** Automatic checks measured when the clip was made; null on an older clip. */
  quality: PlacementAudioQuality | null;
}

/** One automatic warning about a clip. The reviewer must read it; it never approves or rejects. */
export interface PlacementAudioQualityFlag {
  code: string;
  /** 'warn' | 'fail'. */
  severity: string;
  message: string;
}

/** Objective checks measured on a clip. Warnings only: a person still listens to the whole clip before approving. */
export interface PlacementAudioQuality {
  durationSec: number;
  words: number;
  wordsPerMinute: number | null;
  leadingSilenceMs: number;
  trailingSilenceMs: number;
  longestPauseMs: number;
  peakDbfs: number | null;
  speechLevelDbfs: number | null;
  /** Gap in dB between the loudest and the quietest line; null for a one-line clip. */
  levelSpreadDb: number | null;
  flags: PlacementAudioQualityFlag[];
}

/** A recording that can have variants: a Listening stimulus or a Speaking prompt that is heard. */
export interface PlacementAudioAsset {
  assetId: string;
  /** 'listening' | 'speaking_prompt'. */
  kind: string;
  /** The CEFR band (Listening) or the route (Speaking prompt). */
  band: string;
  speakers: number;
  script: string;
  originalDurationSec: number | null;
  /** The content pack the recording belongs to; null for the pilot bank. */
  packId: string | null;
  /** True when a healthy shipped recording exists. A pack recording has none until a clip is approved. */
  shippedAudio: boolean;
  /** Served to candidates: a healthy shipped recording, or a clip a person listened to and approved. */
  playable: boolean;
  variants: PlacementAudioVariant[];
}

export interface PlacementAudioAccent {
  accent: string;
  variants: number;
  assets: number;
}

export interface PlacementAudioOverview {
  generatedAt: string;
  /** True once the voice provider (ElevenLabs) has its key. */
  configured: boolean;
  /** Recordings the bulk "make every clip" run would work on now. */
  bulkTargets: number;
  /** True when the admin switched on "bulk run replaces shipped recordings too" (the replace-all-audio run). */
  bulkIncludesShipped: boolean;
  assets: PlacementAudioAsset[];
  /** Accents with at least one clip a person listened to and approved. */
  accents: PlacementAudioAccent[];
}

export interface PlacementVoice {
  voiceId: string;
  name: string;
  category: string | null;
  accent: string | null;
  gender: string | null;
  labels: Record<string, string>;
}

function toAudioQuality(value: unknown): PlacementAudioQuality | null {
  const row = toSectionRecord(value);
  if (!row) return null;
  return {
    durationSec: toCount(row.duration_sec),
    words: toCount(row.words),
    wordsPerMinute: toNumberOrNull(row.words_per_minute),
    leadingSilenceMs: toCount(row.leading_silence_ms),
    trailingSilenceMs: toCount(row.trailing_silence_ms),
    longestPauseMs: toCount(row.longest_pause_ms),
    peakDbfs: toNumberOrNull(row.peak_dbfs),
    speechLevelDbfs: toNumberOrNull(row.speech_level_dbfs),
    levelSpreadDb: toNumberOrNull(row.level_spread_db),
    flags: toRecordRows(row.flags).map((flag) => ({
      code: String(flag.code ?? ''),
      severity: String(flag.severity ?? 'warn'),
      message: String(flag.message ?? ''),
    })),
  };
}

function toAudioVariant(row: ApiRecord): PlacementAudioVariant {
  return {
    variantId: String(row.variant_id ?? ''),
    assetId: String(row.asset_id ?? ''),
    accent: String(row.accent ?? ''),
    label: toNullableString(row.label),
    voices: (Array.isArray(row.voices) ? row.voices : []).filter((v): v is string => typeof v === 'string'),
    contentType: String(row.content_type ?? 'audio/wav'),
    durationSec: toCount(row.duration_sec),
    sizeBytes: toCount(row.size_bytes),
    status: String(row.status ?? 'pending'),
    listened: row.listened === true,
    createdAt: String(row.created_at ?? ''),
    createdBy: toNullableString(row.created_by),
    reviewedAt: toNullableString(row.reviewed_at),
    reviewedBy: toNullableString(row.reviewed_by),
    modelId: toNullableString(row.model_id),
    outputFormat: toNullableString(row.output_format),
    sampleRateHz: toNumberOrNull(row.sample_rate_hz),
    sha256: toNullableString(row.sha256),
    quality: toAudioQuality(row.quality),
  };
}

export async function fetchPlacementAudio(): Promise<PlacementAudioOverview> {
  const payload = await apiRequest<ApiRecord>('/v1/admin/placement/audio');
  return {
    generatedAt: String(payload.generated_at ?? ''),
    configured: payload.configured === true,
    bulkTargets: toCount(payload.bulk_targets),
    bulkIncludesShipped: payload.bulk_includes_shipped === true,
    assets: toRecordRows(payload.assets).map((row) => ({
      assetId: String(row.asset_id ?? ''),
      kind: String(row.kind ?? ''),
      band: String(row.band ?? ''),
      speakers: Math.max(1, toCount(row.speakers)),
      script: String(row.script ?? ''),
      originalDurationSec: toNumberOrNull(row.original_duration_sec),
      packId: toNullableString(row.pack_id),
      shippedAudio: row.shipped_audio !== false,
      playable: row.playable !== false,
      variants: toRecordRows(row.variants).map(toAudioVariant),
    })),
    accents: toRecordRows(payload.accents).map((row) => ({
      accent: String(row.accent ?? ''),
      variants: toCount(row.variants),
      assets: toCount(row.assets),
    })),
  };
}

/** The voices the provider offers, with the accent and gender labels it records. */
export async function fetchPlacementVoices(): Promise<PlacementVoice[]> {
  const payload = await apiRequest<ApiRecord>('/v1/admin/placement/audio/voices');
  return toRecordRows(payload.voices).map((row) => {
    const labels = toSectionRecord(row.labels) ?? {};
    const text: Record<string, string> = {};
    for (const [key, value] of Object.entries(labels)) {
      if (typeof value === 'string') text[key] = value;
    }
    return {
      voiceId: String(row.voice_id ?? ''),
      name: String(row.name ?? row.voice_id ?? ''),
      category: toNullableString(row.category),
      accent: text.accent ?? null,
      gender: text.gender ?? null,
      labels: text,
    };
  });
}

export interface GeneratePlacementAudioInput {
  accent: string;
  /** One voice per speaker (a conversation has two). */
  voiceIds: string[];
  label?: string;
}

/** Make a new PENDING variant of one recording's script. It can take up to a minute. */
export async function generatePlacementAudioVariant(
  assetId: string,
  input: GeneratePlacementAudioInput,
): Promise<PlacementAudioVariant> {
  const row = await apiRequest<ApiRecord>(
    `/v1/admin/placement/audio/${encodeURIComponent(assetId)}/variants`,
    {
      method: 'POST',
      body: JSON.stringify({ accent: input.accent, voiceIds: input.voiceIds, label: input.label }),
    },
    { timeoutMs: 180_000, maxRetries: 0 },
  );
  return toAudioVariant(row ?? {});
}

/** Approve (after listening), reject or return a variant to pending. */
export async function setPlacementAudioVariantStatus(
  variantId: string,
  status: 'pending' | 'approved' | 'rejected',
  listened: boolean,
): Promise<PlacementAudioVariant> {
  const row = await apiRequest<ApiRecord>(`/v1/admin/placement/audio/variants/${encodeURIComponent(variantId)}/state`, {
    method: 'POST',
    body: JSON.stringify({ status, listened }),
  });
  return toAudioVariant(row ?? {});
}

/** One voice set of a bulk run: an accent and one voice per speaker. */
export interface BulkPlacementAudioSet {
  accent: string;
  voiceIds: string[];
}

export interface BulkPlacementAudioStep {
  /** Recordings handled by this request. */
  processed: string[];
  /** Recordings still to do after this request. */
  remaining: number;
  /** Recordings without playable audio when the run began this step. */
  total: number;
}

/**
 * One step of "make every missing clip": makes a clip for the next few recordings that have no playable audio.
 * It never approves - each clip waits for a person to listen to it and approve it below. Call repeatedly until
 * `remaining` is 0.
 */
export async function bulkPlacementAudioStep(input: {
  sets: BulkPlacementAudioSet[];
}): Promise<BulkPlacementAudioStep> {
  const row = await apiRequest<ApiRecord>(
    '/v1/admin/placement/audio/bulk',
    {
      method: 'POST',
      body: JSON.stringify({
        sets: input.sets,
        batchSize: 2,
      }),
    },
    { timeoutMs: 240_000, maxRetries: 0 },
  );
  const record = row ?? {};
  return {
    processed: (Array.isArray(record.processed) ? record.processed : []).filter((id): id is string => typeof id === 'string'),
    remaining: toCount(record.remaining),
    total: toCount(record.total),
  };
}

/**
 * API path of a variant's audio for the admin player. The route is Bearer-authorised, so fetch it with
 * `fetchAuthorizedObjectUrl` and play the object URL (a bare `<audio src>` cannot send the token).
 */
export function resolvePlacementAudioVariantUrl(variantId: string): string {
  return `/v1/admin/placement/audio/variants/${encodeURIComponent(variantId)}/content`;
}

/** The audio manifest as a file the admin saves, plus the counts for a confirmation line. */
export interface PlacementAudioManifestDownload {
  /** The manifest as formatted JSON text (what the server sent, indented). */
  json: string;
  units: number;
  unitsServed: number;
  clips: number;
}

/**
 * `GET /v1/admin/placement/audio/manifest`: the inventory of every heard recording with its stable asset id, version in
 * use, review state, generation record (model, format, voices, hash) and automatic checks (Free Placement Test
 * specification of 1 Dec 2026, L-01 evidence). Read-only; calls no voice provider. By default the server re-reads each
 * stored file to prove its size and SHA-256, which can take a while with many clips, so the request waits up to five
 * minutes.
 */
export async function fetchPlacementAudioManifest(options: { verify?: boolean } = {}): Promise<PlacementAudioManifestDownload> {
  const query = options.verify === false ? '?verify=false' : '';
  const payload = await apiRequest<ApiRecord>(
    `/v1/admin/placement/audio/manifest${query}`,
    undefined,
    { timeoutMs: 300_000, maxRetries: 0 },
  );
  const totals = toSectionRecord(payload?.totals);
  return {
    json: JSON.stringify(payload ?? {}, null, 2),
    units: toCount(totals?.units),
    unitsServed: toCount(totals?.units_served),
    clips: toCount(totals?.clips_total),
  };
}

// ── Operations report ────────────────────────────────────────────────

/**
 * `GET /v1/admin/placement/ops` (camelCase JSON): the production truth, how long a
 * response takes to assess and what is waiting, media / upload / error rates, the cost
 * of one completed attempt and the launch alert rules. Read-only; calls no AI provider.
 *
 * Every field is optional on the wire. A number or flag the server did not send is
 * `null` (shown as a dash, never as zero or "off"), and a whole section the server did
 * not send is `null`.
 *
 * The 10- and 15-minute request / error / media / upload counters are IN-PROCESS: they
 * restart on a deploy and cover one server slot. Everything else is durable.
 */

export type PlacementAlertSeverity = 'critical' | 'warning' | 'info';

export interface PlacementOpsAlert {
  code: string;
  severity: PlacementAlertSeverity;
  title: string;
  detail: string;
}

export interface PlacementOpsTruth {
  enabled: boolean | null;
  betaOnly: boolean | null;
  /** Size of the beta allowlist. */
  betaEmailCount: number | null;
  retentionDays: number | null;
  rulesetVersion: string;
  methodVersion: string;
  speakingPromptVersion: string;
  writingPromptVersion: string;
  engineReady: boolean | null;
  manifestChecksumsOk: boolean | null;
  bankProblemCount: number | null;
  /** True when the readiness gate has been switched off by environment. */
  readinessGateDisabled: boolean | null;
  speakingRaterConfigured: boolean | null;
  writingRaterConfigured: boolean | null;
}

export interface PlacementOpsRetryAttempt {
  at: string;
  reason: string;
  detail: string | null;
}

export interface PlacementOpsRetryTask {
  sessionRef: string;
  module: string;
  taskRef: string;
  /** waiting | pending | rated | sent_to_person */
  status: string;
  failedAttempts: number;
  firstFailedAt: string | null;
  lastError: string | null;
  lastErrorAt: string | null;
  nextAttemptAt: string | null;
  log: PlacementOpsRetryAttempt[];
  /** The full session id (admin only): the "Retry now" action needs it. Empty on a server that predates the field. */
  sessionId: string;
}

export interface PlacementOpsProcessing {
  pendingTasks: number | null;
  oldestPendingSeconds: number | null;
  openReviewSessions: number | null;
  openReviewEntries: number | null;
  assessedTasks30d: number | null;
  medianSeconds: number | null;
  p95Seconds: number | null;
  timedOutToReview30d: number | null;
  /** Responses held for the automatic 30-minute retry after a temporary provider error (a subset of pendingTasks). */
  waitingForRetry: number | null;
  /** When the earliest held response is next retried (ISO), if any. */
  nextRetryAt: string | null;
  /** Last error code of each held response, counted (for example opencode_overloaded). */
  retryReasons: Record<string, number>;
  /** Responses still unrated after a whole day of automatic retries, queued for a person (30 days). */
  retriesExhausted30d: number | null;
  /** Responses rated in the last 30 days, and how many ended with a person (unusable, pending review or queued). */
  ratedTasks30d: number | null;
  humanReviewTasks30d: number | null;
  humanReviewRate30dPercent: number | null;
  /** Every task with at least one failed automatic attempt (newest first): the 15-minute retry loop, traceable. */
  retryTasks: PlacementOpsRetryTask[];
}

export interface PlacementOpsRequestFailure {
  at: string;
  feature: string;
  code: string;
  message: string | null;
  /** Policy trace of the call: carries the provider call id (job=...) and the attempt number (try=N). */
  trace: string | null;
}

/** Tracking of every placement AI call (listening step, Speaking rating, Writing rating). */
export interface PlacementOpsTracking {
  calls24h: number | null;
  failed24h: number | null;
  calls30d: number | null;
  failed30d: number | null;
  failuresByReason30d: Record<string, number>;
  lastSuccessAt: string | null;
  recentFailures: PlacementOpsRequestFailure[];
  /** Per provider route: calls, success rate, latency, tokens and cost. */
  routes: PlacementOpsRouteStat[];
  summary: PlacementOpsRouteSummary | null;
  /** The last few attempts, one row per submitted Speaking/Writing task, with every provider call made for it. */
  recentAttempts: PlacementOpsAttemptTrace[];
}

/** One provider call of a scored task. */
export interface PlacementOpsAttemptCall {
  at: string;
  /** 'Listener', 'Listener (backup model)', 'Rater', 'Second rater', each optionally ', quick retry'. */
  step: string;
  model: string | null;
  succeeded: boolean;
  errorCode: string | null;
  latencyMs: number | null;
}

export interface PlacementOpsAttemptTrace {
  sessionRef: string;
  startedAt: string;
  module: string;
  taskRef: string;
  submittedAt: string | null;
  /** 'rated' | 'sent_to_person' | 'waiting' | 'pending'. */
  outcome: string;
  /** The listener model that heard this Speaking recording (null for Writing, or before the call). */
  listenerModel: string | null;
  /** The model that made the stored rating, or 'human' / 'pending_review'. */
  ratedBy: string | null;
  assessmentSeconds: number | null;
  failedCalls: number;
  fallbackUsed: boolean;
  /** Status of the saved final result of the session ('completed' | 'partial'); null when none is saved yet. */
  resultSaved: string | null;
  calls: PlacementOpsAttemptCall[];
}

export interface PlacementOpsRouteStat {
  route: string;
  label: string;
  provider: string;
  calls30d: number | null;
  succeeded30d: number | null;
  successRate30dPercent: number | null;
  calls24h: number | null;
  succeeded24h: number | null;
  successRate24hPercent: number | null;
  medianMs: number | null;
  p95Ms: number | null;
  tokens30d: number | null;
  costUsd30d: number | null;
}

/** The headline monitoring figures: success rates, second-rater shares and OpenCode usage. */
export interface PlacementOpsRouteSummary {
  speakingSuccessRate30dPercent: number | null;
  writingSuccessRate30dPercent: number | null;
  writingFallbackRate30dPercent: number | null;
  speakingFallbackRate30dPercent: number | null;
  openCodeCalls30d: number | null;
  openCodeTokens30d: number | null;
  openCodeCostUsd30d: number | null;
  openCodeCalls24h: number | null;
}

export interface PlacementOpsTraffic {
  // In-process counters (restart on deploy, one server slot).
  requests10m: number | null;
  errors5xx10m: number | null;
  errorRate10mPercent: number | null;
  unitsDelivered15m: number | null;
  mediaTechnical15m: number | null;
  mediaTechnicalRate15mPercent: number | null;
  uploadsStored15m: number | null;
  uploadsRejectedFormat15m: number | null;
  notReady10m: number | null;
  // Durable, from stored sessions.
  sessionsStarted7d: number | null;
  sessionsCompleted7d: number | null;
  technicalExclusions7d: number | null;
  unitsAnswered7d: number | null;
  uploadFailuresReported7d: number | null;
  autosaveErrorsReported7d: number | null;
  writingAutoSubmits7d: number | null;
  writingLateSubmits7d: number | null;
  deviceClasses7d: Record<string, number>;
  clientEvents7d: Record<string, number>;
}

export interface PlacementOpsCostWindow {
  completedAttempts: number | null;
  speakingCostUsd: number | null;
  writingCostUsd: number | null;
  totalCostUsd: number | null;
  /** Null when the window holds no completed attempt. */
  costPerAttemptUsd: number | null;
}

export interface PlacementOpsCost {
  speakingCalls30d: number | null;
  writingCalls30d: number | null;
  failedCalls30d: number | null;
  promptTokens30d: number | null;
  completionTokens30d: number | null;
  last24h: PlacementOpsCostWindow | null;
  /** The window before the last 24 hours that the cost alert compares against. */
  baseline14d: PlacementOpsCostWindow | null;
  last30d: PlacementOpsCostWindow | null;
  /** True when Speaking calls recorded tokens but no cost (the provider row has no price), so Speaking spend is a lower bound. */
  speakingPriceMissing: boolean | null;
  /** Seconds of Speaking audio submitted for assessment in the last 30 days (from upload durations). */
  speakingAudioSeconds30d: number | null;
  /** Recorded placement AI spend so far today / this month (UTC): what the admin-set spend alerts compare with. */
  spendTodayUsd: number | null;
  spendMonthUsd: number | null;
}

// ── Measured cost report (owner specification C-02, 1 Dec 2026) ──────
// Every figure is derived from recorded provider calls and the stored sessions. `null` means "not measured"
// (never zero); a call that recorded tokens but no cost is counted in `unpricedCalls`, so the cost beside it is a lower bound.

/** A setting that changes what the test costs, with the value in force now. */
export interface PlacementOpsCostLever {
  key: string;
  label: string;
  value: string;
  effect: string;
}

export interface PlacementOpsSkillCost {
  skill: string;
  /** False for Listening and Reading: marked deterministically, so their AI cost is zero by construction. */
  aiMarked: boolean;
  marking: string;
  aiCalls: number | null;
  failedCalls: number | null;
  unpricedCalls: number | null;
  promptTokens: number | null;
  completionTokens: number | null;
  audioSeconds: number | null;
  spendUsd: number | null;
  successfulAssessments: number | null;
  costPerSuccessfulAssessmentUsd: number | null;
  meanPerAttemptUsd: number | null;
  p95PerAttemptUsd: number | null;
  meanDeliveredBytesPerAttempt: number | null;
  meanStoredBytesPerAttempt: number | null;
}

export interface PlacementOpsAttemptCost {
  meanUsd: number | null;
  p95Usd: number | null;
  maxUsd: number | null;
  /** Every placement call of the window (finished or abandoned attempts) divided by the completed attempts. */
  fullyLoadedMeanUsd: number | null;
  spendUsd30d: number | null;
  meanStoredBytes: number | null;
  meanDeliveredBytes: number | null;
}

export interface PlacementOpsFailureCost {
  totalCalls: number | null;
  failedCalls: number | null;
  failedSharePercent: number | null;
  failedCostUsd: number | null;
  costPerFailedCallUsd: number | null;
  /** Calls made only because an earlier call failed (backup listener, second rater, quick retry). */
  followUpCalls: number | null;
  followUpCostUsd: number | null;
  costPerFollowUpCallUsd: number | null;
  tasksRated: number | null;
  tasksRetried: number | null;
  retriedTaskSharePercent: number | null;
  /** Calls that cannot be tied to a session task (their cost is in the totals but not in a per-attempt figure). */
  unattributedCalls: number | null;
}

export interface PlacementOpsProjection {
  completedTests: number;
  atMeanUsd: number | null;
  atP95Usd: number | null;
  atFullyLoadedUsd: number | null;
  storedBytes: number | null;
  deliveredBytes: number | null;
}

export interface PlacementOpsAudioStorage {
  shippedAssets: number | null;
  shippedBytes: number | null;
  variantsApproved: number | null;
  variantsPending: number | null;
  variantsRejected: number | null;
  variantBytes: number | null;
}

export interface PlacementOpsBudget {
  spendTodayUsd: number | null;
  spendMonthUsd: number | null;
  /** 0 = off. Alert only: never stops a rating. */
  spendAlertDayUsd: number | null;
  spendAlertMonthUsd: number | null;
  /** 0 = unlimited. */
  maxStartsPer24h: number | null;
  startsLast24h: number | null;
  learnersStarting24h: number | null;
  maxStartsPerLearner24h: number | null;
}

export interface PlacementOpsCostReport {
  windowDays: number;
  completedAttempts: number;
  /** False while fewer than `minAttempts` attempts back the figures: shown, but flagged indicative only. */
  enoughData: boolean;
  minAttempts: number;
  note: string;
  /** True when some call recorded tokens but no cost: every cost below is then a lower bound ("price missing"). */
  priceMissing: boolean;
  skills: PlacementOpsSkillCost[];
  attempt: PlacementOpsAttemptCost | null;
  failures: PlacementOpsFailureCost | null;
  projections: PlacementOpsProjection[];
  audio: PlacementOpsAudioStorage | null;
  budget: PlacementOpsBudget | null;
  levers: PlacementOpsCostLever[];
}

export interface PlacementOpsSnapshot {
  generatedAt: string;
  truth: PlacementOpsTruth | null;
  processing: PlacementOpsProcessing | null;
  traffic: PlacementOpsTraffic | null;
  cost: PlacementOpsCost | null;
  tracking: PlacementOpsTracking | null;
  alerts: PlacementOpsAlert[];
  /** Null when the server could not build it (or predates it); the rest of the report still stands. */
  costReport: PlacementOpsCostReport | null;
}

function toSeverity(value: unknown): PlacementAlertSeverity {
  const text = typeof value === 'string' ? value.toLowerCase() : '';
  return text === 'critical' || text === 'warning' ? text : 'info';
}

function toOpsTruth(row: ApiRecord): PlacementOpsTruth {
  return {
    enabled: toBooleanOrNull(row.enabled),
    betaOnly: toBooleanOrNull(row.betaOnly),
    betaEmailCount: toNumberOrNull(row.betaEmailCount),
    retentionDays: toNumberOrNull(row.retentionDays),
    rulesetVersion: toText(row.rulesetVersion),
    methodVersion: toText(row.methodVersion),
    speakingPromptVersion: toText(row.speakingPromptVersion),
    writingPromptVersion: toText(row.writingPromptVersion),
    engineReady: toBooleanOrNull(row.engineReady),
    manifestChecksumsOk: toBooleanOrNull(row.manifestChecksumsOk),
    bankProblemCount: toNumberOrNull(row.bankProblemCount),
    readinessGateDisabled: toBooleanOrNull(row.readinessGateDisabled),
    speakingRaterConfigured: toBooleanOrNull(row.speakingRaterConfigured),
    writingRaterConfigured: toBooleanOrNull(row.writingRaterConfigured),
  };
}

function toOpsProcessing(row: ApiRecord): PlacementOpsProcessing {
  return {
    pendingTasks: toNumberOrNull(row.pendingTasks),
    oldestPendingSeconds: toNumberOrNull(row.oldestPendingSeconds),
    openReviewSessions: toNumberOrNull(row.openReviewSessions),
    openReviewEntries: toNumberOrNull(row.openReviewEntries),
    assessedTasks30d: toNumberOrNull(row.assessedTasks30d),
    medianSeconds: toNumberOrNull(row.medianSeconds),
    p95Seconds: toNumberOrNull(row.p95Seconds),
    timedOutToReview30d: toNumberOrNull(row.timedOutToReview30d),
    waitingForRetry: toNumberOrNull(row.waitingForRetry),
    nextRetryAt: toNullableString(row.nextRetryAt),
    retryReasons: toCountMap(row.retryReasons),
    retriesExhausted30d: toNumberOrNull(row.retriesExhausted30d),
    ratedTasks30d: toNumberOrNull(row.ratedTasks30d),
    humanReviewTasks30d: toNumberOrNull(row.humanReviewTasks30d),
    humanReviewRate30dPercent: toNumberOrNull(row.humanReviewRate30dPercent),
    retryTasks: toRecordRows(row.retryTasks).map((task) => ({
      sessionRef: toText(task.sessionRef),
      module: toText(task.module),
      taskRef: toText(task.taskRef),
      status: toText(task.status),
      failedAttempts: toNumberOrNull(task.failedAttempts) ?? 0,
      firstFailedAt: toNullableString(task.firstFailedAt),
      lastError: toNullableString(task.lastError),
      lastErrorAt: toNullableString(task.lastErrorAt),
      nextAttemptAt: toNullableString(task.nextAttemptAt),
      log: toRecordRows(task.log).map((entry) => ({
        at: toText(entry.at),
        reason: toText(entry.reason),
        detail: toNullableString(entry.detail),
      })),
      sessionId: toText(task.sessionId),
    })),
  };
}

function toOpsTracking(row: ApiRecord): PlacementOpsTracking {
  return {
    calls24h: toNumberOrNull(row.calls24h),
    failed24h: toNumberOrNull(row.failed24h),
    calls30d: toNumberOrNull(row.calls30d),
    failed30d: toNumberOrNull(row.failed30d),
    failuresByReason30d: toCountMap(row.failuresByReason30d),
    lastSuccessAt: toNullableString(row.lastSuccessAt),
    recentFailures: toRecordRows(row.recentFailures).map((failure) => ({
      at: toText(failure.at),
      feature: toText(failure.feature),
      code: toText(failure.code),
      message: toNullableString(failure.message),
      trace: toNullableString(failure.trace),
    })),
    routes: toRecordRows(row.routes).map((route) => ({
      route: toText(route.route),
      label: toText(route.label),
      provider: toText(route.provider),
      calls30d: toNumberOrNull(route.calls30d),
      succeeded30d: toNumberOrNull(route.succeeded30d),
      successRate30dPercent: toNumberOrNull(route.successRate30dPercent),
      calls24h: toNumberOrNull(route.calls24h),
      succeeded24h: toNumberOrNull(route.succeeded24h),
      successRate24hPercent: toNumberOrNull(route.successRate24hPercent),
      medianMs: toNumberOrNull(route.medianMs),
      p95Ms: toNumberOrNull(route.p95Ms),
      tokens30d: toNumberOrNull(route.tokens30d),
      costUsd30d: toNumberOrNull(route.costUsd30d),
    })),
    summary: ((summary) => summary ? {
      speakingSuccessRate30dPercent: toNumberOrNull(summary.speakingSuccessRate30dPercent),
      writingSuccessRate30dPercent: toNumberOrNull(summary.writingSuccessRate30dPercent),
      writingFallbackRate30dPercent: toNumberOrNull(summary.writingFallbackRate30dPercent),
      speakingFallbackRate30dPercent: toNumberOrNull(summary.speakingFallbackRate30dPercent),
      openCodeCalls30d: toNumberOrNull(summary.openCodeCalls30d),
      openCodeTokens30d: toNumberOrNull(summary.openCodeTokens30d),
      openCodeCostUsd30d: toNumberOrNull(summary.openCodeCostUsd30d),
      openCodeCalls24h: toNumberOrNull(summary.openCodeCalls24h),
    } : null)(toSectionRecord(row.summary)),
    recentAttempts: toRecordRows(row.recentAttempts).map((trace) => ({
      sessionRef: toText(trace.sessionRef),
      startedAt: toText(trace.startedAt),
      module: toText(trace.module),
      taskRef: toText(trace.taskRef),
      submittedAt: toNullableString(trace.submittedAt),
      outcome: toText(trace.outcome),
      listenerModel: toNullableString(trace.listenerModel),
      ratedBy: toNullableString(trace.ratedBy),
      assessmentSeconds: toNumberOrNull(trace.assessmentSeconds),
      failedCalls: toNumberOrNull(trace.failedCalls) ?? 0,
      fallbackUsed: toBooleanOrNull(trace.fallbackUsed) ?? false,
      resultSaved: toNullableString(trace.resultSaved),
      calls: toRecordRows(trace.calls).map((call) => ({
        at: toText(call.at),
        step: toText(call.step),
        model: toNullableString(call.model),
        succeeded: toBooleanOrNull(call.succeeded) ?? false,
        errorCode: toNullableString(call.errorCode),
        latencyMs: toNumberOrNull(call.latencyMs),
      })),
    })),
  };
}

function toOpsTraffic(row: ApiRecord): PlacementOpsTraffic {
  return {
    requests10m: toNumberOrNull(row.requests10m),
    errors5xx10m: toNumberOrNull(row.errors5xx10m),
    errorRate10mPercent: toNumberOrNull(row.errorRate10mPercent),
    unitsDelivered15m: toNumberOrNull(row.unitsDelivered15m),
    mediaTechnical15m: toNumberOrNull(row.mediaTechnical15m),
    mediaTechnicalRate15mPercent: toNumberOrNull(row.mediaTechnicalRate15mPercent),
    uploadsStored15m: toNumberOrNull(row.uploadsStored15m),
    uploadsRejectedFormat15m: toNumberOrNull(row.uploadsRejectedFormat15m),
    notReady10m: toNumberOrNull(row.notReady10m),
    sessionsStarted7d: toNumberOrNull(row.sessionsStarted7d),
    sessionsCompleted7d: toNumberOrNull(row.sessionsCompleted7d),
    technicalExclusions7d: toNumberOrNull(row.technicalExclusions7d),
    unitsAnswered7d: toNumberOrNull(row.unitsAnswered7d),
    uploadFailuresReported7d: toNumberOrNull(row.uploadFailuresReported7d),
    autosaveErrorsReported7d: toNumberOrNull(row.autosaveErrorsReported7d),
    writingAutoSubmits7d: toNumberOrNull(row.writingAutoSubmits7d),
    writingLateSubmits7d: toNumberOrNull(row.writingLateSubmits7d),
    deviceClasses7d: toCountMap(row.deviceClasses7d),
    clientEvents7d: toCountMap(row.clientEvents7d),
  };
}

function toOpsCostWindow(value: unknown): PlacementOpsCostWindow | null {
  const row = toSectionRecord(value);
  if (!row) return null;
  return {
    completedAttempts: toNumberOrNull(row.completedAttempts),
    speakingCostUsd: toNumberOrNull(row.speakingCostUsd),
    writingCostUsd: toNumberOrNull(row.writingCostUsd),
    totalCostUsd: toNumberOrNull(row.totalCostUsd),
    costPerAttemptUsd: toNumberOrNull(row.costPerAttemptUsd),
  };
}

function toOpsCost(row: ApiRecord): PlacementOpsCost {
  return {
    speakingCalls30d: toNumberOrNull(row.speakingCalls30d),
    writingCalls30d: toNumberOrNull(row.writingCalls30d),
    failedCalls30d: toNumberOrNull(row.failedCalls30d),
    promptTokens30d: toNumberOrNull(row.promptTokens30d),
    completionTokens30d: toNumberOrNull(row.completionTokens30d),
    last24h: toOpsCostWindow(row.last24h),
    baseline14d: toOpsCostWindow(row.baseline14d),
    last30d: toOpsCostWindow(row.last30d),
    speakingPriceMissing: toBooleanOrNull(row.speakingPriceMissing),
    speakingAudioSeconds30d: toNumberOrNull(row.speakingAudioSeconds30d),
    spendTodayUsd: toNumberOrNull(row.spendTodayUsd),
    spendMonthUsd: toNumberOrNull(row.spendMonthUsd),
  };
}

function toOpsCostReport(row: ApiRecord): PlacementOpsCostReport {
  const attempt = toSectionRecord(row.attempt);
  const failures = toSectionRecord(row.failures);
  const audio = toSectionRecord(row.audio);
  const budget = toSectionRecord(row.budget);
  return {
    windowDays: toNumberOrNull(row.windowDays) ?? 30,
    completedAttempts: toNumberOrNull(row.completedAttempts) ?? 0,
    enoughData: toBooleanOrNull(row.enoughData) === true,
    minAttempts: toNumberOrNull(row.minAttempts) ?? 0,
    note: toText(row.note),
    priceMissing: toBooleanOrNull(row.priceMissing) === true,
    skills: toRecordRows(row.skills).map((skill) => ({
      skill: toText(skill.skill),
      aiMarked: toBooleanOrNull(skill.aiMarked) === true,
      marking: toText(skill.marking),
      aiCalls: toNumberOrNull(skill.aiCalls),
      failedCalls: toNumberOrNull(skill.failedCalls),
      unpricedCalls: toNumberOrNull(skill.unpricedCalls),
      promptTokens: toNumberOrNull(skill.promptTokens),
      completionTokens: toNumberOrNull(skill.completionTokens),
      audioSeconds: toNumberOrNull(skill.audioSeconds),
      spendUsd: toNumberOrNull(skill.spendUsd),
      successfulAssessments: toNumberOrNull(skill.successfulAssessments),
      costPerSuccessfulAssessmentUsd: toNumberOrNull(skill.costPerSuccessfulAssessmentUsd),
      meanPerAttemptUsd: toNumberOrNull(skill.meanPerAttemptUsd),
      p95PerAttemptUsd: toNumberOrNull(skill.p95PerAttemptUsd),
      meanDeliveredBytesPerAttempt: toNumberOrNull(skill.meanDeliveredBytesPerAttempt),
      meanStoredBytesPerAttempt: toNumberOrNull(skill.meanStoredBytesPerAttempt),
    })),
    attempt: attempt
      ? {
          meanUsd: toNumberOrNull(attempt.meanUsd),
          p95Usd: toNumberOrNull(attempt.p95Usd),
          maxUsd: toNumberOrNull(attempt.maxUsd),
          fullyLoadedMeanUsd: toNumberOrNull(attempt.fullyLoadedMeanUsd),
          spendUsd30d: toNumberOrNull(attempt.spendUsd30d),
          meanStoredBytes: toNumberOrNull(attempt.meanStoredBytes),
          meanDeliveredBytes: toNumberOrNull(attempt.meanDeliveredBytes),
        }
      : null,
    failures: failures
      ? {
          totalCalls: toNumberOrNull(failures.totalCalls),
          failedCalls: toNumberOrNull(failures.failedCalls),
          failedSharePercent: toNumberOrNull(failures.failedSharePercent),
          failedCostUsd: toNumberOrNull(failures.failedCostUsd),
          costPerFailedCallUsd: toNumberOrNull(failures.costPerFailedCallUsd),
          followUpCalls: toNumberOrNull(failures.followUpCalls),
          followUpCostUsd: toNumberOrNull(failures.followUpCostUsd),
          costPerFollowUpCallUsd: toNumberOrNull(failures.costPerFollowUpCallUsd),
          tasksRated: toNumberOrNull(failures.tasksRated),
          tasksRetried: toNumberOrNull(failures.tasksRetried),
          retriedTaskSharePercent: toNumberOrNull(failures.retriedTaskSharePercent),
          unattributedCalls: toNumberOrNull(failures.unattributedCalls),
        }
      : null,
    projections: toRecordRows(row.projections).map((projection) => ({
      completedTests: toNumberOrNull(projection.completedTests) ?? 0,
      atMeanUsd: toNumberOrNull(projection.atMeanUsd),
      atP95Usd: toNumberOrNull(projection.atP95Usd),
      atFullyLoadedUsd: toNumberOrNull(projection.atFullyLoadedUsd),
      storedBytes: toNumberOrNull(projection.storedBytes),
      deliveredBytes: toNumberOrNull(projection.deliveredBytes),
    })),
    audio: audio
      ? {
          shippedAssets: toNumberOrNull(audio.shippedAssets),
          shippedBytes: toNumberOrNull(audio.shippedBytes),
          variantsApproved: toNumberOrNull(audio.variantsApproved),
          variantsPending: toNumberOrNull(audio.variantsPending),
          variantsRejected: toNumberOrNull(audio.variantsRejected),
          variantBytes: toNumberOrNull(audio.variantBytes),
        }
      : null,
    budget: budget
      ? {
          spendTodayUsd: toNumberOrNull(budget.spendTodayUsd),
          spendMonthUsd: toNumberOrNull(budget.spendMonthUsd),
          spendAlertDayUsd: toNumberOrNull(budget.spendAlertDayUsd),
          spendAlertMonthUsd: toNumberOrNull(budget.spendAlertMonthUsd),
          maxStartsPer24h: toNumberOrNull(budget.maxStartsPer24h),
          startsLast24h: toNumberOrNull(budget.startsLast24h),
          learnersStarting24h: toNumberOrNull(budget.learnersStarting24h),
          maxStartsPerLearner24h: toNumberOrNull(budget.maxStartsPerLearner24h),
        }
      : null,
    levers: toRecordRows(row.levers).map((lever) => ({
      key: toText(lever.key),
      label: toText(lever.label),
      value: toText(lever.value),
      effect: toText(lever.effect),
    })),
  };
}

export async function fetchPlacementOps(): Promise<PlacementOpsSnapshot> {
  const payload = await apiRequest<ApiRecord>('/v1/admin/placement/ops');
  const root: ApiRecord = toSectionRecord(payload) ?? {};
  const truth = toSectionRecord(root.truth);
  const processing = toSectionRecord(root.processing);
  const traffic = toSectionRecord(root.traffic);
  const cost = toSectionRecord(root.cost);
  const tracking = toSectionRecord(root.tracking);
  const costReport = toSectionRecord(root.costReport);
  return {
    generatedAt: toText(root.generatedAt),
    truth: truth ? toOpsTruth(truth) : null,
    processing: processing ? toOpsProcessing(processing) : null,
    traffic: traffic ? toOpsTraffic(traffic) : null,
    cost: cost ? toOpsCost(cost) : null,
    tracking: tracking ? toOpsTracking(tracking) : null,
    alerts: toRecordRows(root.alerts).map((row) => ({
      code: toText(row.code),
      severity: toSeverity(row.severity),
      title: toText(row.title),
      detail: toText(row.detail),
    })),
    costReport: costReport ? toOpsCostReport(costReport) : null,
  };
}

export interface PlacementRetryNowResult {
  accepted: boolean;
  message: string;
}

/**
 * "Retry now" for a rating that is held for the automatic retry (admin click only). It brings the next automatic
 * attempt forward; the rating sweep starts it within about two minutes through the same claim every attempt takes.
 */
export async function retryPlacementRatingNow(sessionId: string, taskId: string): Promise<PlacementRetryNowResult> {
  const payload = await apiRequest<ApiRecord>('/v1/admin/placement/ops/retry-now', {
    method: 'POST',
    body: JSON.stringify({ sessionId, taskId }),
  });
  const root: ApiRecord = toSectionRecord(payload) ?? {};
  return {
    accepted: toBooleanOrNull(root.accepted) === true,
    message: toText(root.message),
  };
}

// ── Rating live check (owner order 2026-10-21) ───────────────────────

export type PlacementLiveCheckStage = 'models' | 'writing' | 'speaking' | 'second-rater' | 'audio' | 'opencode-audio' | 'opencode-audio-formats' | 'compare-writing' | 'compare-speaking' | 'compare-listening';

export interface PlacementLiveCheckStep {
  /** facade_models | writing_rating | writing_second_rater_rating | speaking_rating. */
  name: string;
  passed: boolean;
  skipped: boolean;
  seconds: number | null;
  detail: string;
}

export interface PlacementLiveCheck {
  ok: boolean;
  checkedAt: string;
  raterModel: string;
  listenerModel: string;
  steps: PlacementLiveCheckStep[];
}

/**
 * Runs one stage of the on-demand rating check through the real provider. A stage can take up to a
 * minute, so each stage is its own request. Admin click only; never automatic.
 */
export async function runPlacementRatingLiveCheck(stage: PlacementLiveCheckStage): Promise<PlacementLiveCheck> {
  // A Speaking stage is a real model call chain (listen, then rate; up to a few minutes with max reasoning), so the default 30 s timeout
  // would abort it and a retry would start a SECOND call. One request, no retry, and a ceiling just under the proxy's 300 s.
  const payload = await apiRequest<ApiRecord>(
    `/v1/admin/placement/rating/live-check?stage=${stage}`,
    { method: 'POST' },
    { timeoutMs: 290_000, maxRetries: 0 },
  );
  const root: ApiRecord = toSectionRecord(payload) ?? {};
  return {
    ok: toBooleanOrNull(root.ok) === true,
    checkedAt: toText(root.checkedAt),
    raterModel: toText(root.raterModel),
    listenerModel: toText(root.listenerModel),
    steps: toRecordRows(root.steps).map((step) => ({
      name: toText(step.name),
      passed: toBooleanOrNull(step.passed) === true,
      skipped: toBooleanOrNull(step.skipped) === true,
      seconds: toNumberOrNull(step.seconds),
      detail: toText(step.detail),
    })),
  };
}

// ── Extra-time accommodations ────────────────────────────────────────

/**
 * Extra time on the placement test is granted by an administrator and never
 * self-selected by a candidate. Each grant records who approved it, when, the
 * percentage, and which attempts used it. Served by the OET API itself
 * (camelCase JSON), not proxied from the engine.
 */

export interface PlacementAccommodationUse {
  sessionId: string;
  appliedAt: string;
  extraTimePercent: number;
}

export interface PlacementAccommodation {
  id: string;
  learnerUserId: string;
  learnerEmail: string;
  learnerName: string | null;
  extraTimePercent: number;
  reference: string | null;
  status: 'active' | 'revoked';
  approvedByUserId: string;
  approvedByName: string;
  approvedAt: string;
  revokedByUserId: string | null;
  revokedByName: string | null;
  revokedAt: string | null;
  revokedReason: string | null;
  uses: PlacementAccommodationUse[];
}

export interface GrantPlacementAccommodationInput {
  /** Exactly one of the two learner identifiers is expected. */
  learnerEmail?: string;
  learnerUserId?: string;
  /** 1..100. */
  extraTimePercent: number;
  /** Administrative reference only (<= 200 chars) — never health details. */
  reference?: string;
}

function toAccommodation(row: ApiRecord): PlacementAccommodation {
  return {
    id: String(row.id ?? ''),
    learnerUserId: String(row.learnerUserId ?? ''),
    learnerEmail: String(row.learnerEmail ?? ''),
    learnerName: toNullableString(row.learnerName),
    extraTimePercent: toCount(row.extraTimePercent),
    reference: toNullableString(row.reference),
    status: String(row.status ?? '').toLowerCase() === 'revoked' ? 'revoked' : 'active',
    approvedByUserId: String(row.approvedByUserId ?? ''),
    approvedByName: String(row.approvedByName ?? ''),
    approvedAt: String(row.approvedAt ?? ''),
    revokedByUserId: toNullableString(row.revokedByUserId),
    revokedByName: toNullableString(row.revokedByName),
    revokedAt: toNullableString(row.revokedAt),
    revokedReason: toNullableString(row.revokedReason),
    uses: (Array.isArray(row.uses) ? (row.uses as ApiRecord[]) : []).map((use) => ({
      sessionId: String(use.sessionId ?? ''),
      appliedAt: String(use.appliedAt ?? ''),
      extraTimePercent: toCount(use.extraTimePercent),
    })),
  };
}

/** Grants, newest first. `learner` is an email or user id; revoked grants are
 *  omitted unless `includeRevoked` is set. */
export async function fetchPlacementAccommodations(
  opts: { learner?: string; includeRevoked?: boolean } = {},
): Promise<PlacementAccommodation[]> {
  const params = new URLSearchParams();
  const learner = opts.learner?.trim();
  if (learner) params.set('learner', learner);
  params.set('includeRevoked', String(Boolean(opts.includeRevoked)));
  const rows = await apiRequest<ApiRecord[]>(`/v1/admin/placement/accommodations?${params.toString()}`);
  return (Array.isArray(rows) ? rows : []).map(toAccommodation);
}

export async function grantPlacementAccommodation(
  input: GrantPlacementAccommodationInput,
): Promise<PlacementAccommodation> {
  const row = await apiRequest<ApiRecord>('/v1/admin/placement/accommodations', {
    method: 'POST',
    body: JSON.stringify(input),
  });
  return toAccommodation(row ?? {});
}

export async function revokePlacementAccommodation(id: string, reason?: string): Promise<PlacementAccommodation> {
  const row = await apiRequest<ApiRecord>(`/v1/admin/placement/accommodations/${encodeURIComponent(id)}/revoke`, {
    method: 'POST',
    body: JSON.stringify(reason ? { reason } : {}),
  });
  return toAccommodation(row ?? {});
}

// ── Engine self-check ────────────────────────────────────────────────

export interface PlacementSelfCheckItem {
  name: string;
  passed: boolean;
  detail: string;
}

export interface PlacementSelfCheckReport {
  ok: boolean;
  passed: number;
  failed: number;
  engineVersion: string;
  rulesetVersion: string;
  checks: PlacementSelfCheckItem[];
}

/**
 * On-demand self-check of the native placement engine: golden routing, scoring,
 * claims-policy and audio-probe cases plus item-bank and audio integrity. Runs
 * on the server on this click only; writes nothing and calls no AI provider.
 */
export async function runPlacementSelfCheck(): Promise<PlacementSelfCheckReport> {
  const payload = await apiRequest<ApiRecord>('/v1/admin/placement/self-check', { method: 'POST' });
  return {
    ok: payload.ok === true,
    passed: toCount(payload.passed),
    failed: toCount(payload.failed),
    engineVersion: String(payload.engine_version ?? ''),
    rulesetVersion: String(payload.ruleset_version ?? 'unknown'),
    checks: (Array.isArray(payload.checks) ? (payload.checks as ApiRecord[]) : []).map((row) => ({
      name: String(row.name ?? ''),
      passed: row.passed === true,
      detail: String(row.detail ?? ''),
    })),
  };
}
