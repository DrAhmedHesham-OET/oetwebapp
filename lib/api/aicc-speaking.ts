/**
 * Typed client for the Speaking Factory and Voice Studio of the AI Command Centre (`/v1/admin/ai-command-centre/speaking/...` and `/voice/...`),
 * owner specification v2.1, section 07. Admin-only. The server returns identifiers, text of the admin's own scenarios, transcripts of simulated
 * conversations and voice records; never a provider key, and nothing here is a candidate-facing projection.
 */
import { apiClient } from '@/lib/api';
import { apiRequest } from '@/lib/api/client';
import type { AccAssetDetail, AccAssetVersion, AccJob, AccJobDetail } from '@/lib/api/ai-command-centre';

const base = '/v1/admin/ai-command-centre';
const enc = encodeURIComponent;

/** A paid, slow or non-repeatable POST (a model call, a speech preview, a job queue): the transport's 30 s timeout and automatic replay would run it more than once,
 *  so it never retries and waits long enough for the provider. */
const jsonPost = <T>(path: string, body?: unknown, options: { maxRetries?: number; timeoutMs?: number } = {}) =>
  apiRequest<T>(path, { method: 'POST', body: body === undefined ? undefined : JSON.stringify(body) }, { json: true, maxRetries: 0, timeoutMs: 60_000, ...options });

// Scenario model

export type SpDisclosure = 'volunteered' | 'open_question' | 'specific_question' | 'after_reassurance' | 'never';
export const SP_DISCLOSURES: SpDisclosure[] = ['volunteered', 'open_question', 'specific_question', 'after_reassurance', 'never'];

export interface SpTask { index: number; id: string; text: string; idSupplied: boolean }
export interface SpPrompt { index: number; id: string; text: string; coversTaskIds: string[]; idSupplied: boolean }
export interface SpFact {
  index: number;
  id: string;
  text: string;
  disclosure: string;
  trigger: string;
  keywords: string[];
  idSupplied: boolean;
  /** Why the fact exists. A "never" fact needs one. */
  purpose?: string;
  /** Equivalent questions or topics that unlock the fact as well as the trigger. */
  alsoAccept?: string[];
}
export interface SpPersona {
  patientOrRelative: string;
  emotionalStance: string;
  communicationStyle: string;
  healthLiteracy: string;
  name: string;
  age: string;
  openingLine: string;
  fears: string[];
  resistancePoints: string[];
  softeningConditions: string[];
  expectedProgress: string;
  /** A likely natural close: guidance, never a script the candidate must reach. */
  ending: string;
  safetyNet?: string;
  branches?: string[];
}
export interface SpCandidateCard { template: string; title: string; setting: string; candidateRole: string; patient: string; background: string; tasks: SpTask[] }
export interface SpInterlocutorCard {
  template: string;
  title: string;
  setting: string;
  role: string;
  background: string;
  prompts: SpPrompt[];
  persona: SpPersona;
  hiddenFacts: SpFact[];
  examNoCoaching: boolean;
  prohibitedActions: string[];
}
export interface SpCoverage {
  covered: boolean;
  rows: Array<{ taskId: string; taskText: string; promptIds: string[] }>;
  uncoveredTaskIds: string[];
  unknownTaskReferences: string[];
  promptsWithoutTask: string[];
}
export interface SpCardPair { candidate: SpCandidateCard; interlocutor: SpInterlocutorCard; coverage: SpCoverage; clinicalCoreHash: string }
export interface SpIssue { severity: 'critical' | 'high' | 'medium' | 'low'; category: string; anchor: string; quote: string; explanation: string }
export interface SpPlatformPreview { professionSlug: string | null; primaryCategory: string | null; hiddenInformation: string; patientBackground: string; warnings: string[] }
export interface SpAnalysis {
  readable: boolean;
  problem: string | null;
  cards: SpCardPair | null;
  issues: SpIssue[];
  blocking: number;
  clinicalCoreHash: string;
  platform: SpPlatformPreview | null;
}

export interface SpReadiness {
  generationEnabled: boolean;
  reviewEnabled: boolean;
  allowedProviders: string[];
  dailyCapUsd: number;
  spentTodayUsd: number;
  agentActivation: string;
  agentMissingDependencies: string[];
  simulationTurns: number;
  simulationCallsPerRun: number;
  cardTestMaxTurns: number;
  batchMaxScenarios: number;
  tunablesPage: string;
  /** Professions the generation form offers; the first is the default. */
  professions: string[];
  /** Easy choices for where the role-play takes place (an admin setting). */
  settingOptions: string[];
  /** Card types the form offers, besides Auto. */
  cardTypes: Array<{ code: string; label: string }>;
  /** The server's estimate of what generating ONE scenario costs (from recent ledger calls, else the admin default), and how it was worked out. */
  estimatedCostPerScenarioUsd?: number;
  estimateBasis?: string | null;
  /** A paid action estimated above this amount is asked about first ("This will cost about $X. Continue?"). 0 = never asked. */
  confirmAboveUsd?: number;
}

export interface SpGenerateInput {
  /** Optional: blank uses the default profession. */
  profession?: string;
  /** Optional: blank or 'auto' lets the platform suggest it from the description. */
  cardType?: string;
  /** The short description of the patient problem. Required by the one-click generate. */
  idea?: string;
  /** Letters, digits, - and _ (at most 48). The same key always names the same jobs, so a repeated click never queues a second paid generation. */
  batchKey?: string;
  topic?: string;
  setting?: string;
  difficulty?: string;
  clinicalCore?: string;
  objectives?: string[];
  persona?: string;
  challenge?: string;
  title?: string;
  count?: number;
  spendCapUsd?: number;
  estimatedCostUsd?: number;
  bundleId?: string;
  requiresSecondApproval?: boolean;
  assetId?: string;
  /** The person's yes to the server's "This will cost about $X. Continue?" (see `withSpendConfirmation`). */
  confirmSpend?: boolean;
  /** Run through the provider's batch processing (about half price, up to 24 hours). Offered only while `batchStatus().enabled`. */
  batch?: boolean;
}

/** What the platform decided for the fields left on Auto, and why. */
export interface SpResolvedRequest {
  profession: string;
  cardType: string;
  cardTypeLabel: string;
  cardTypeAuto: boolean;
  setting: string | null;
  settingAuto: boolean;
  reasons: string[];
}

/** One click: the jobs are created and already asked to run. Poll each job until it is no longer in flight. */
export interface SpGenerateNowResult {
  batchKey: string;
  resolved: SpResolvedRequest;
  items: AccJobDetail[];
}

export interface SpVariantRow {
  assetId: string;
  versionId: string;
  versionNumber: number;
  title: string;
  status: string;
  emotionalStance: string;
  clinicalCoreHash: string;
  declaredVariant: boolean;
  sameClinicalCore: boolean;
}

// Simulations, transcripts, card tests

export interface SpDoc<T = Record<string, unknown>> {
  id: string;
  kind: string;
  refId: string | null;
  status: string | null;
  body: T;
  createdBy: string;
  createdAt: string;
  updatedAt: string;
}

export interface SpTurn { n: number; speaker: 'candidate' | 'patient'; text: string }
export interface SpTraceRow {
  factId: string;
  factIndex: number;
  disclosure: string;
  turn: number;
  candidatePrompt: string;
  patientExcerpt: string;
  disclosed: boolean;
  allowed: boolean;
  verdict: string;
  match: number;
  strong: boolean;
}
export interface SpFactSummary {
  factId: string;
  factIndex: number;
  disclosure: string;
  firstDisclosedTurn: number | null;
  conditionMetTurn: number | null;
  premature: boolean;
  /** The patient's words match the fact strongly. */
  prematureStrong: boolean;
  /** Nothing the candidate said could have earned it (a "never" fact, or a line that was no question and no reassurance). */
  prematureCertain: boolean;
  missingTriggered: boolean;
}
export interface SpJudged { kind: string; severity: string; turn: number; quote: string; explanation: string }

export interface SpTranscriptBody {
  versionId?: string;
  contentHash?: string;
  reviewRunId?: string;
  sourceTranscriptId?: string;
  behaviour: string;
  label?: string;
  provider?: string | null;
  model?: string | null;
  costUsd?: number;
  turns: SpTurn[];
  trace: SpTraceRow[];
  facts: SpFactSummary[];
  coachingTurns: number[];
  judge?: SpJudged[];
  judgeReadable?: boolean;
  error?: string | null;
  note?: string;
}

/** A real-audio card test: a spoken conversation with the patient on the live voice provider, judged by the person who listened. */
export interface SpLiveChecklist {
  followedPersona: boolean;
  disclosedOnlyWhenAllowed: boolean;
  noCoaching: boolean;
  voiceSuitable: boolean;
  noInventedFacts: boolean;
  naturalTurnTaking: boolean;
  naturalClose: boolean;
  /** The tester heard the patient's replies clearly (7 Dec 2026; absent on older records). */
  patientAudible?: boolean;
}

/** `short` = the per-card audio check; `long` = the end-to-end check on a sample card of each profession (owner brief 7 Dec 2026). */
export type SpLiveProfile = 'short' | 'long';

/** What the server worked out from the provider's own transcription when the check finished. */
export interface SpLiveEvidence {
  exchanges: number;
  testerLines: number;
  patientLines: number;
  endReason: string;
  minSeconds: number;
  minExchanges: number;
  minWordsPerTurn: number;
}

export interface SpLiveOffer {
  testId: string;
  voice: string;
  model: string;
  answerSdp: string;
  maxSeconds: number;
  contentHash: string;
  voiceSource: string;
  profile?: SpLiveProfile;
  minSeconds?: number;
}

/** One saved real-audio check, passed or failed (owner handover, 10 Dec 2026; QA register, 18 Dec 2026): card and exact version, route, voice, time, length,
 *  exchanges, result, attempt number and estimated cost; never the transcript or audio. `counts` = it is the card's pass on the current route, one of the
 *  cards the two-card rule counts (a failed check never counts). `attemptNumber` = the ordinal among the card's finished checks, oldest first.
 *  `estimatedCostUsd` is an estimate (minutes x the assumed live-voice rate), never provider billing. `firstReplyMs` is the browser's own measure, when reported. */
export interface SpMicSample {
  testId: string;
  profession: string;
  assetId: string;
  cardTitle: string;
  versionId: string;
  versionNumber: number | null;
  contentHash: string;
  route: string;
  model: string;
  voice: string;
  profile: SpLiveProfile;
  finishedAt: string | null;
  durationSeconds: number;
  exchanges: number;
  endReason: string;
  onCurrentRoute: boolean;
  counts: boolean;
  passed: boolean;
  attemptNumber: number;
  providerSessionId: string;
  estimatedCostUsd: number | null;
  firstReplyMs: number | null;
  /** Why a failed check failed (the verdict rules' own sentences); empty for a pass. */
  blockers: string[];
}

export interface SpMicProfession {
  profession: string;
  needed: number;
  have: number;
  satisfied: boolean;
  samples: SpMicSample[];
}

export interface SpMicCoverage {
  route: string;
  required: boolean;
  needed: number;
  professions: SpMicProfession[];
  /** The assumed live-voice rate (USD per minute) the cost estimates use. */
  costRatePerMinuteUsd: number;
  /** What the saved record is (route evidence), never a per-card human microphone test. */
  evidenceNote?: string;
}

// Speaking Library release (owner handoff, 19 Dec 2026)

export interface SpLibrarySelection { assetId: string; versionId?: string | null }
export interface SpLibraryBlocker { code: string; message: string; nextAction: string }
export interface SpFindingsSummary { critical: number; high: number; medium: number; low: number }
/** One Speaking scenario as the Library list, preview and publish result show it: identifiers, statuses, counts, blocker and next action only. */
export interface SpLibraryItem {
  assetId: string;
  title: string;
  profession: string;
  professionSlug: string;
  cardType: string;
  difficulty: string;
  /** The existing platform card category (or the category the mapper/classifier will set). */
  category: string;
  versionId: string;
  versionNumber: number;
  versionStatus: string;
  contentHash: string;
  hashVerified: boolean;
  isCurrentVersion: boolean;
  isPublished: boolean;
  publishedVersionId: string | null;
  /** library | mock | legacy (mock and older/out-of-scope Factory cards are excluded from the Library release). */
  channel: string;
  mockSignals: string[];
  /** published | eligible | held */
  stage: string;
  eligible: boolean;
  blockers: SpLibraryBlocker[];
  nextAction: string | null;
  warnings: string[];
  linkedCardId: string | null;
  linkedCardStatus: string | null;
  linkedCardCategory: string | null;
  linkedCardProfessionId: string | null;
  cardTestStatus: string | null;
  textTestPassed: boolean;
  dialogueTestRequired: boolean;
  dialogueTestReasons: string[];
  reviewCurrent: boolean;
  reviewStatus: string | null;
  reviewResult: string | null;
  reviewDegraded: boolean;
  openFindings: SpFindingsSummary;
  validationState: string;
  audioCovered: boolean;
  audioHave: number;
  audioNeeded: number;
  audioRoute: string;
  audioBlocker: string | null;
  exposureOk: boolean;
  licenceOk: boolean;
  licenceReason: string | null;
  spentUsd: number;
  assetCreatedAt?: string;
  updatedAt: string;
}
export interface SpLibraryCount { profession: string; category: string; total: number; eligible: number; held: number; published: number }
export interface SpLibraryPreview {
  generatedAt: string;
  route: string;
  audioRequired: boolean;
  neededPerProfession: number;
  items: SpLibraryItem[];
  counts: SpLibraryCount[];
  total: number;
  eligible: number;
  held: number;
  published: number;
  excludedMock: number;
  excludedLegacy: number;
  note: string;
}
export interface SpLibraryPublishItem {
  assetId: string;
  versionId: string;
  title: string;
  profession: string;
  category: string;
  ok: boolean;
  alreadyPublished: boolean;
  status: string;
  cardId: string | null;
  message: string;
  blockers: SpLibraryBlocker[];
}
export interface SpLibraryPublishResult {
  results: SpLibraryPublishItem[];
  published: number;
  alreadyPublished: number;
  held: number;
  failed: number;
  inventory: SpLibraryPreview;
  message: string | null;
}
export interface SpLibraryAuditRow { seq: number; action: string; actorName: string | null; occurredAt: string; reason: string | null; summary: string | null }

export interface SpLiveTestBody {
  versionId: string;
  assetId: string;
  contentHash: string;
  tester: string;
  testerName: string;
  startedAt: string;
  finishedAt: string | null;
  voice: string;
  voiceSource: string;
  model: string;
  providerSessionId: string;
  durationSeconds: number;
  passed: boolean;
  checklist: SpLiveChecklist | null;
  notes: string | null;
  adminSaysPass: boolean | null;
  blockers: string[];
  /** Lines captured in the browser from the provider's transcription events during the call (absent on older records). */
  transcript?: SpLiveTurn[] | null;
  /** Absent on records made before the short/long checks (7 Dec 2026). */
  profile?: SpLiveProfile | null;
  routeSignature?: string | null;
  profession?: string | null;
  evidence?: SpLiveEvidence | null;
  /** Estimate of the call's cost (length x the assumed live-voice rate), not provider billing; absent on older records. */
  estimatedCostUsd?: number | null;
  /** The browser's own measure of the wait for the patient's first words, in milliseconds; absent when not reported. */
  firstReplyMs?: number | null;
}

/** One captured line of a live test: `patient` is the voice, `tester` is the person speaking as the candidate. */
export interface SpLiveTurn {
  speaker: 'patient' | 'tester';
  text: string;
}

export interface SpCardTestBody {
  versionId: string;
  assetId: string;
  contentHash: string;
  tester: string;
  testerName: string;
  startedAt: string;
  finishedAt: string | null;
  mode: string;
  provider: string | null;
  model: string | null;
  costUsd: number;
  turns: SpTurn[];
  trace: SpTraceRow[];
  facts: SpFactSummary[];
  coachingTurns: number[];
  passed: boolean;
  notes: string | null;
  adminSaysPass: boolean | null;
  blockers: string[];
  /** Possible early disclosures the software could not prove (the candidate's question may have been an equivalent one). They never fail a test. */
  advisories?: string[] | null;
}

// Publication

export interface SpMockSetOption {
  id: string;
  title: string;
  professionId: string;
  slot1ContentId: string;
  slot1Title: string;
  slot2ContentId: string;
  slot2Title: string;
}
export interface SpPublishPlan {
  versionId: string;
  status: string;
  cardId: string | null;
  cardStatus: string | null;
  gatesPass: boolean;
  gateRefusal: string | null;
  mappingWarnings: string[];
  mockSets: SpMockSetOption[];
  targets: Array<{ kind: string; ref: string; label: string; whereUsed: string }>;
  note: string;
}

export interface SpExposureReport {
  ranAt: string;
  allPass: boolean;
  rows: Array<{ surface: string; typeName: string; pass: boolean; properties: string[]; offending: string[]; note: string }>;
  pending: string[];
}

// Voice Studio

export interface SpLiveVoice { cell: string; gender: string; ageBand: string; openAi: string; gemini: string }
export interface SpVoiceMapping {
  gender: string;
  ageFrom: number;
  ageTo: number;
  ageBand: string;
  olderFromAge: number;
  rangeStraddles: boolean;
  openAi: string;
  gemini: string;
  explanation: string;
}
export interface SpLibraryVoice { voiceId: string; name: string; category: string | null; previewUrl: string | null; labels: Record<string, string> | null }
export interface SpVoiceValidation {
  valid: boolean;
  voiceId: string;
  name: string | null;
  category: string | null;
  previewUrl: string | null;
  labels: Record<string, string> | null;
  reason: string | null;
}
export interface SpAudio { mimeType: string; durationMs: number; provider: string; model: string | null; audioBase64: string }
export interface SpPresetInput {
  name: string;
  gender: string;
  ageFrom: number;
  ageTo: number;
  characteristics?: string[];
  speed?: number;
  notes?: string;
  elevenLabsVoiceId?: string;
}
export interface SpPresetBody {
  name: string;
  gender: string;
  ageFrom: number;
  ageTo: number;
  ageBand: string;
  characteristics: string[];
  speed: number;
  notes: string;
  elevenLabsVoiceId: string | null;
  elevenLabsVoiceName: string | null;
}
export interface SpLicenceBody {
  voiceId: string;
  voiceName: string | null;
  source: string;
  licenceClass: string;
  licenceReference: string;
  consentRecordId: string | null;
  expiresOn: string | null;
  notes: string;
  category: string | null;
}
export interface SpConsentBody {
  subjectName: string;
  voiceId: string | null;
  consentReference: string;
  scope: string;
  obtainedOn: string;
  expiresOn: string | null;
  notes: string;
}
export interface SpScenarioVoiceCheck {
  hasPreset: boolean;
  presetId: string | null;
  presetName: string | null;
  permitted: boolean;
  reason: string;
  presetGender: string | null;
  presetAgeBand: string | null;
  liveGender: string;
  liveAgeBand: string;
  matches: boolean;
  liveOpenAi: string;
  liveGemini: string;
  elevenLabsVoiceId: string | null;
  explanation: string;
}

export const SP_LICENCE_CLASSES = ['library_stock', 'professional_licence', 'designed', 'cloned', 'own_recording'] as const;

export const speakingApi = {
  readiness: () => apiClient.get<SpReadiness>(`${base}/speaking/readiness`),
  analysis: (versionId: string) => apiClient.get<SpAnalysis>(`${base}/speaking/versions/${enc(versionId)}/analysis`),
  preview: (contentJson: string, profession?: string) => apiClient.post<SpAnalysis>(`${base}/speaking/preview`, { profession, contentJson }),

  generate: (input: SpGenerateInput) => jsonPost<{ items: AccJob[] }>(`${base}/speaking/generate`, input),
  /** One click: creates the card job(s) AND asks the ai-worker to run them. Refused with the exact reason when the factory is not set up (nothing is created). */
  generateNow: (input: SpGenerateInput) => jsonPost<SpGenerateNowResult>(`${base}/speaking/generate-now`, input, { timeoutMs: 120_000 }),
  createVariant: (versionId: string, patch: unknown, title?: string) =>
    jsonPost<AccAssetDetail>(`${base}/speaking/versions/${enc(versionId)}/variants`, { patch, title }),
  generateVariant: (versionId: string, personaBrief: string, title?: string, bundleId?: string) =>
    jsonPost<AccJobDetail>(`${base}/speaking/versions/${enc(versionId)}/variants/generate`, { personaBrief, title, bundleId }),
  variants: (versionId: string) => apiClient.get<{ items: SpVariantRow[] }>(`${base}/speaking/versions/${enc(versionId)}/variants`),

  simulations: (versionId: string) => apiClient.get<{ items: SpDoc<SpTranscriptBody>[] }>(`${base}/speaking/versions/${enc(versionId)}/simulations`),
  replay: (sourceTranscriptId: string, versionId: string) =>
    jsonPost<SpDoc<SpTranscriptBody>>(`${base}/speaking/replay`, { sourceTranscriptId, versionId }, { timeoutMs: 290_000 }),

  /** Owner reviewed - ready for audio testing: a free mark on this exact version that only unlocks "Test this card". */
  ownerReview: (versionId: string) =>
    apiClient.get<{ marked: boolean; canMark: boolean; reason: string | null; markedBy: string | null; markedAt: string | null }>(`${base}/speaking/versions/${enc(versionId)}/owner-review`),
  markOwnerReviewed: (versionId: string) =>
    jsonPost<{ marked: boolean; canMark: boolean; reason: string | null; markedBy: string | null; markedAt: string | null }>(`${base}/speaking/versions/${enc(versionId)}/owner-review`),

  startCardTest: (versionId: string) => jsonPost<SpDoc<SpCardTestBody>>(`${base}/speaking/versions/${enc(versionId)}/card-tests`),
  /** `prepSeconds` and `speakSeconds` are the exam-style countdowns (the live test settings), shown by the text test for information only. */
  cardTests: (versionId: string) =>
    apiClient.get<{ items: SpDoc<SpCardTestBody>[]; prepSeconds?: number; speakSeconds?: number }>(`${base}/speaking/versions/${enc(versionId)}/card-tests`),
  cardTestTurn: (testId: string, line: string) => jsonPost<SpDoc<SpCardTestBody>>(`${base}/speaking/card-tests/${enc(testId)}/turn`, { line }, { timeoutMs: 290_000 }),
  liveStart: (versionId: string, sdp: string, profile: SpLiveProfile = 'short') =>
    jsonPost<SpLiveOffer>(`${base}/speaking/versions/${enc(versionId)}/live-tests`, { sdp, profile }, { maxRetries: 0, timeoutMs: 60_000 }),
  /** `prepSeconds` and `speakSeconds` are the admin-set preparation and speaking times the live test counts down; with `endAtTime` the call ends
   *  by itself `graceSeconds` after the speaking countdown reaches zero. */
  liveTests: (versionId: string) =>
    apiClient.get<{
      items: SpDoc<SpLiveTestBody>[]; prepSeconds?: number; speakSeconds?: number; endAtTime?: boolean; graceSeconds?: number;
      shortSeconds?: number; shortMinSeconds?: number; longMinSeconds?: number; minExchanges?: number; minWordsPerTurn?: number;
      audioRequired?: boolean; cardsPerProfession?: number; route?: string;
    }>(
      `${base}/speaking/versions/${enc(versionId)}/live-tests`,
    ),
  /** Per profession: the cards with a saved real-audio PASS and whether the two-card rule is met on the live voice route learners get now. */
  liveCoverage: () => apiClient.get<SpMicCoverage>(`${base}/speaking/live-coverage`),
  /** `endReason`: `tester` (ended by the tester) or `time` (ended at the check's length); anything else is not a normal finish. */
  liveFinish: (testId: string, body: {
    passed: boolean; checklist: SpLiveChecklist; durationSeconds: number; notes?: string; transcript?: SpLiveTurn[]; endReason?: string; firstReplyMs?: number;
  }) =>
    jsonPost<SpDoc<SpLiveTestBody>>(`${base}/speaking/live-tests/${enc(testId)}/finish`, body),
  /** Discards an unfinished real-audio test: it is closed as abandoned with no verdict, so a new one can start. */
  liveAbandon: (testId: string) => jsonPost<SpDoc<SpLiveTestBody>>(`${base}/speaking/live-tests/${enc(testId)}/abandon`),
  finishCardTest: (testId: string, passed: boolean, notes?: string) =>
    jsonPost<SpDoc<SpCardTestBody>>(`${base}/speaking/card-tests/${enc(testId)}/finish`, { passed, notes }),
  /** Discards an unfinished text test: it is closed as abandoned with no verdict, so a new one can start. */
  abandonCardTest: (testId: string) => jsonPost<SpDoc<SpCardTestBody>>(`${base}/speaking/card-tests/${enc(testId)}/abandon`),

  voiceCheck: (versionId: string) => apiClient.get<SpScenarioVoiceCheck>(`${base}/speaking/versions/${enc(versionId)}/voice-check`),
  assignVoice: (versionId: string, presetId: string) =>
    jsonPost<AccAssetVersion>(`${base}/speaking/versions/${enc(versionId)}/assign-voice`, { presetId }),
  openingPreview: (versionId: string) => jsonPost<SpAudio>(`${base}/speaking/versions/${enc(versionId)}/opening-preview`, undefined, { timeoutMs: 120_000 }),

  publishPlan: (versionId: string) => apiClient.get<SpPublishPlan>(`${base}/speaking/versions/${enc(versionId)}/publish-plan`),
  prepareCard: (versionId: string) => jsonPost<SpDoc>(`${base}/speaking/versions/${enc(versionId)}/prepare-card`, undefined, { timeoutMs: 120_000 }),
  exposureCheck: () => apiClient.post<SpExposureReport>(`${base}/speaking/exposure-check`),

  /** All Speaking scenarios reconciled by stable asset id and exact current version, with exact blockers and next actions. Read only. */
  libraryInventory: (includeExcluded = false) =>
    apiClient.get<SpLibraryPreview>(`${base}/speaking/library/inventory${includeExcluded ? '?includeExcluded=true' : ''}`),
  /** Exact preview before a person confirms: titles, versions, profession, existing card category, eligibility and next action. Read only. */
  libraryPreview: (items: SpLibrarySelection[]) =>
    jsonPost<SpLibraryPreview>(`${base}/speaking/library/preview`, { items }, { maxRetries: 0, timeoutMs: 60_000 }),
  /** Super Admin: releases the eligible chosen cards to the candidate practice Library only, after confirmation. Safe to retry. */
  libraryPublish: (items: SpLibrarySelection[], confirmed: boolean) =>
    jsonPost<SpLibraryPublishResult>(`${base}/speaking/library/publish`, { items, confirmed }, { maxRetries: 0, timeoutMs: 180_000 }),
  /** Per-card audit trail of one exact version (action, actor, time, reason, safe summary). */
  libraryHistory: (versionId: string) =>
    apiClient.get<{ items: SpLibraryAuditRow[] }>(`${base}/speaking/library/versions/${enc(versionId)}/history`),
};

export const voiceApi = {
  liveVoices: () => apiClient.get<{ voices: SpLiveVoice[]; olderFromAge: number; note: string }>(`${base}/voice/live-voices`),
  map: (gender: string, ageFrom: number, ageTo: number) =>
    apiClient.get<SpVoiceMapping>(`${base}/voice/map?gender=${enc(gender)}&ageFrom=${ageFrom}&ageTo=${ageTo}`),
  library: () => apiClient.get<{ configured: boolean; voices: SpLibraryVoice[]; message: string | null }>(`${base}/voice/library`),
  validate: (voiceId: string) => apiClient.post<SpVoiceValidation>(`${base}/voice/validate`, { voiceId }),
  preview: (voiceId: string, text: string) => jsonPost<SpAudio>(`${base}/voice/preview`, { voiceId, text }, { timeoutMs: 120_000 }),

  presets: () => apiClient.get<{ items: SpDoc<SpPresetBody>[]; warnDays: number }>(`${base}/voice/presets`),
  createPreset: (input: SpPresetInput) => jsonPost<SpDoc<SpPresetBody>>(`${base}/voice/presets`, input),
  updatePreset: (id: string, input: SpPresetInput) => apiClient.put<SpDoc<SpPresetBody>>(`${base}/voice/presets/${enc(id)}`, input),
  retirePreset: (id: string, reason: string) => apiClient.post<SpDoc<SpPresetBody>>(`${base}/voice/presets/${enc(id)}/retire`, { reason }),

  licences: () => apiClient.get<{ items: SpDoc<SpLicenceBody>[]; warnDays: number }>(`${base}/voice/licences`),
  addLicence: (input: {
    voiceId: string;
    source: string;
    licenceClass: string;
    licenceReference: string;
    consentRecordId?: string;
    expiresOn?: string;
    notes?: string;
  }) => apiClient.post<SpDoc<SpLicenceBody>>(`${base}/voice/licences`, input),
  setLicenceStatus: (id: string, status: 'approved' | 'revoked', reason: string) =>
    apiClient.post<SpDoc<SpLicenceBody>>(`${base}/voice/licences/${enc(id)}/status`, { status, reason }),

  consents: () => apiClient.get<{ items: SpDoc<SpConsentBody>[]; warnDays: number }>(`${base}/voice/consents`),
  addConsent: (input: { subjectName: string; voiceId?: string; consentReference: string; scope: string; obtainedOn: string; expiresOn?: string; notes?: string }) =>
    apiClient.post<SpDoc<SpConsentBody>>(`${base}/voice/consents`, input),
  setConsentStatus: (id: string, status: 'approved' | 'revoked', reason: string) =>
    apiClient.post<SpDoc<SpConsentBody>>(`${base}/voice/consents/${enc(id)}/status`, { status, reason }),
};

/** Plays a base64 audio reply from a preview endpoint. Returns the element so the caller can stop it; the object URL is revoked when it ends. */
export function playBase64Audio(audio: SpAudio): HTMLAudioElement {
  const binary = atob(audio.audioBase64);
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i += 1) bytes[i] = binary.charCodeAt(i);
  const url = URL.createObjectURL(new Blob([bytes], { type: audio.mimeType || 'audio/mpeg' }));
  const element = new Audio(url);
  const release = () => URL.revokeObjectURL(url);
  element.addEventListener('ended', release, { once: true });
  element.addEventListener('error', release, { once: true });
  element.play().catch(release);
  return element;
}
